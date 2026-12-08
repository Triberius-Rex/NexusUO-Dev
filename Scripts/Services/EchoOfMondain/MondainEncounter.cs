using Server.Items;
using Server.Mobiles;
using Server.Network;
using System;
using System.Collections.Generic;

namespace Server.Engines.EchoOfMondain
{
    public enum EchoState
    {
        Waiting,  // in the arena, the horn has not been used
        Counting, // horn used, countdown running
        Fighting,
        Looting,  // Mondain is down, the cache is waiting
        Ended
    }

    //
    // One solo encounter, from stepping through the statue to emptying the
    // cache. Encounters are never persisted: a shard restart ends the fight
    // rather than resuming it, which is why MondainEcho deletes itself on load.
    //
    public sealed class MondainEncounter
    {
        public const int ArenaSize = MondainArenaLayout.ArenaSize;

        // A staging corridor north of the arena itself: you arrive there, blow the
        // horn, and are moved down into the arena when the countdown ends.
        public const int HoldingDepth = MondainArenaLayout.HoldingDepth;
        public const int CountdownSeconds = 10;
        public const int FightTimeoutMinutes = 30;

        // Normal has two phases; the second is the last one, where the fire gate
        // drops and the Gem of Immortality can be destroyed. Avatar's four phases
        // are not built yet.
        public const int LastPhase = 2;

        private static MondainEncounter m_Active;

        public static MondainEncounter Active => m_Active;

        private readonly Mobile m_Player;
        private readonly Map m_Map;
        private readonly Point3D m_Centre;
        private readonly Rectangle2D m_Bounds;
        private readonly EchoArenaRegion m_Region;
        private readonly List<MovingWall> m_Walls = new List<MovingWall>();
        private readonly List<Item> m_OrbPlatform = new List<Item>();
        private readonly List<Item> m_OrbGate = new List<Item>();

        private MondainRitualHorn m_Horn;
        private MondainEcho m_Boss;
        private EchoChampionCache m_Cache;
        private MondainOrb m_Orb;
        private Timer m_SliceTimer;
        private Timer m_CountdownTimer;

        private EchoState m_State;
        private DateTime m_Start;
        private DateTime m_Finish;
        private int m_DamageDealt;
        private int m_DamageTaken;
        private int m_BossHits;
        private int m_PlayerHits;
        private int m_Phase = 1;
        private bool m_Enraged;
        private bool m_FinalStand;
        private DateTime m_NextWallWave;
        private DateTime m_NextWallHit;
        private Timer m_WallTimer;
        private DateTime m_NextBomb;
        private bool m_Ending;

        public Mobile Player => m_Player;
        public EchoState State => m_State;
        public string StateLabel => m_State.ToString();
        public int DamageDealt => m_DamageDealt;
        public int DamageTaken => m_DamageTaken;

        // Mondain can only be killed once the final-phase orb is gone. Until then
        // his death is refused and his health is held above zero.
        public bool CanBossDie => m_Orb != null && m_Orb.Deleted;

        public bool FinalPhase => m_Phase >= LastPhase;

        // The main arena sits south of the staging corridor.
        private int ArenaTop => m_Bounds.Start.Y + HoldingDepth;
        private int ArenaLeft => m_Bounds.Start.X;

        private Point3D HoldingLocation => new Point3D(m_Centre.X, m_Bounds.Start.Y + 2, m_Centre.Z);
        private Point3D ArenaEntryLocation => new Point3D(m_Centre.X, ArenaTop + 2, m_Centre.Z);

        // The Gem stands on a platform at the arena's west edge, five tiles up.
        public Point3D OrbLocation => new Point3D(
            ArenaLeft + 3,
            ArenaTop + (ArenaSize / 2),
            m_Centre.Z + 5);

        public TimeSpan Duration
        {
            get
            {
                DateTime end = m_Finish > m_Start ? m_Finish : DateTime.UtcNow;
                TimeSpan span = end - m_Start;

                return span < TimeSpan.Zero ? TimeSpan.Zero : span;
            }
        }

        public int BossHealthPercent
        {
            get
            {
                if (m_Boss == null || m_Boss.Deleted || m_Boss.HitsMax <= 0)
                {
                    return 0;
                }

                return (int)Math.Round(100.0 * m_Boss.Hits / m_Boss.HitsMax);
            }
        }

        private MondainEncounter(Mobile player)
        {
            m_Player = player;
            m_Map = MondainArenaLayout.Facet;
            m_Centre = MondainArenaLayout.FirstArenaCenter;

            m_Bounds = MondainArenaLayout.BoundsFor(m_Centre);

            m_Region = new EchoArenaRegion(this, m_Map, m_Bounds);
        }

        public static bool TryBegin(Mobile from, out string error)
        {
            error = null;

            if (from == null || from.Deleted || !from.Alive)
            {
                error = "Only the living may face the echo.";
                return false;
            }

            if (m_Active != null && m_Active.m_State != EchoState.Ended)
            {
                error = "Another echo is already being fought.";
                return false;
            }

            new MondainEncounter(from).Begin();

            return true;
        }

        private void Begin()
        {
            m_Active = this;
            m_State = EchoState.Waiting;
            m_Start = DateTime.UtcNow;

            Point3D arrival = HoldingLocation;

            BaseCreature.TeleportPets(m_Player, arrival, m_Map);
            m_Player.MoveToWorld(arrival, m_Map);

            // The horn sits on the right-hand side of the staging floor, as it does
            // in the real staging area, rather than under the challenger's feet.
            m_Horn = new MondainRitualHorn(this);
            m_Horn.MoveToWorld(new Point3D(arrival.X + 4, arrival.Y, arrival.Z), m_Map);

            m_SliceTimer = Timer.DelayCall(TimeSpan.FromSeconds(1.0), TimeSpan.FromSeconds(1.0), OnSlice);

            m_Player.SendMessage(0x35, "The likeness of Mondain stirs. Double-click the horn when you are ready.");
        }

        public void UseHorn(Mobile from)
        {
            if (m_Ending || m_State != EchoState.Waiting || from != m_Player)
            {
                return;
            }

            m_State = EchoState.Counting;

            if (m_Horn != null && !m_Horn.Deleted)
            {
                m_Horn.Delete();
            }

            m_Player.SendMessage(0x22, $"The echo gathers itself. {CountdownSeconds} seconds to make ready...");
            m_Player.PlaySound(0x64B);

            Timer.DelayCall(TimeSpan.FromSeconds(CountdownSeconds / 2.0), delegate
            {
                if (!m_Ending && m_State == EchoState.Counting)
                {
                    m_Player.SendMessage(0x22, "Five seconds.");
                }
            });

            m_CountdownTimer = Timer.DelayCall(TimeSpan.FromSeconds(CountdownSeconds), StartFight);
        }

        private void StartFight()
        {
            if (m_Ending || m_State == EchoState.Ended)
            {
                return;
            }

            if (m_Player == null || m_Player.Deleted || !m_Player.Alive || !IsInArena(m_Player))
            {
                End("You left before the echo was ready.", false);
                return;
            }

            m_State = EchoState.Fighting;

            // The countdown ends by dropping the challenger into the arena proper.
            Point3D entry = ArenaEntryLocation;

            BaseCreature.TeleportPets(m_Player, entry, m_Map);
            m_Player.MoveToWorld(entry, m_Map);

            Effects.SendLocationParticles(EffectItem.Create(entry, m_Map, EffectItem.DefaultDuration), 0x3728, 10, 10, 2023);
            Effects.PlaySound(entry, m_Map, 0x1FE);

            Point3D spawn = new Point3D(m_Centre.X, ArenaTop + 6, m_Centre.Z);

            m_Boss = new MondainEcho { Encounter = this };
            m_Boss.OnBeforeSpawn(spawn, m_Map);
            m_Boss.MoveToWorld(spawn, m_Map);

            m_BossHits = m_Boss.Hits;
            m_PlayerHits = m_Player.Hits;

            m_NextWallWave = DateTime.UtcNow + TimeSpan.FromSeconds(17.0);
            m_NextWallHit = DateTime.UtcNow;
            m_NextBomb = DateTime.UtcNow + TimeSpan.FromSeconds(35.0);

            m_Boss.Combatant = m_Player;

            m_WallTimer = Timer.DelayCall(TimeSpan.FromMilliseconds(300.0), TimeSpan.FromMilliseconds(300.0), StepWalls);

            Effects.PlaySound(spawn, m_Map, 0x1FE);
            Effects.SendLocationParticles(EffectItem.Create(spawn, m_Map, EffectItem.DefaultDuration), 0x3728, 10, 10, 2023);

            m_Boss.PublicOverheadMessage(MessageType.Regular, 0x21, false, "So the Lycaeum sends another insect to be singed.");

            SpawnOrb();
            SpawnOrbGate();

            m_Player.SendMessage(0x35, "The Gem of Immortality waits on its platform behind a wall of fire. It will part in the last phase.");
        }

        private bool IsInArena(Mobile m)
        {
            return m != null && m.Map == m_Map && !m.Deleted && m_Region.Contains(m.Location);
        }

        private void OnSlice()
        {
            if (m_Ending || m_State == EchoState.Ended)
            {
                return;
            }

            if (m_Player == null || m_Player.Deleted)
            {
                End("The challenger is gone.", false, false);
                return;
            }

            if (m_State == EchoState.Waiting || m_State == EchoState.Counting)
            {
                if (!IsInArena(m_Player))
                {
                    End("You stepped out of the arena.", false);
                }

                return;
            }

            if (m_State == EchoState.Fighting)
            {
                if (!m_Player.Alive)
                {
                    End("The echo has bested you.", false);
                    return;
                }

                if (!IsInArena(m_Player))
                {
                    End("You fled the arena.", false);
                    return;
                }

                if (m_Boss == null || m_Boss.Deleted)
                {
                    End("The echo fades before it can be struck down.", false);
                    return;
                }

                // Death hook fallback: if the creature's own OnDeath never reaches
                // the encounter, the corpse still yields the cache within a second.
                if (!m_Boss.Alive)
                {
                    OnBossDeath();
                    return;
                }

                if (DateTime.UtcNow - m_Start > TimeSpan.FromMinutes(FightTimeoutMinutes))
                {
                    End("The echo loses interest and fades.", false);
                    return;
                }

                TrackDamage();
                TickPhases();
                GuardBoss();
            }
            else if (m_State == EchoState.Looting)
            {
                if (m_Cache == null || m_Cache.Deleted)
                {
                    End("The arena falls quiet.", true, false);
                }
            }
        }

        private void TrackDamage()
        {
            // Sampled once a second from the health bars rather than hooked into
            // AOS.Damage: that keeps the ledger independent of who dealt the blow
            // (melee, spells, pets) at the cost of per-source attribution.
            int bossHits = m_Boss.Hits;

            if (bossHits < m_BossHits)
            {
                m_DamageDealt += m_BossHits - bossHits;
            }

            m_BossHits = bossHits;

            int playerHits = m_Player.Hits;

            if (playerHits < m_PlayerHits)
            {
                m_DamageTaken += m_PlayerHits - playerHits;
            }

            m_PlayerHits = playerHits;
        }

        private void TickPhases()
        {
            if (m_Boss.HitsMax <= 0)
            {
                return;
            }

            double ratio = (double)m_Boss.Hits / m_Boss.HitsMax;

            if (m_Phase == 1 && ratio <= 0.60)
            {
                m_Phase = 2;

                m_Boss.PublicOverheadMessage(MessageType.Regular, 0x21, false, "Very well. Burn.");
                m_Player.SendMessage(0x22, "The echo's flames rise. Fire walls now sweep the arena.");
                m_Player.PlaySound(0x20C);

                m_NextWallWave = DateTime.UtcNow;
                m_NextBomb = DateTime.UtcNow + TimeSpan.FromSeconds(10.0);

                OpenOrbGate();
            }

            if (!m_Enraged && ratio <= 0.10)
            {
                m_Enraged = true;

                m_Boss.SetDamage(34, 46);
                m_Boss.PublicOverheadMessage(MessageType.Regular, 0x21, false, "You will not outlive me!");
                m_Player.SendMessage(0x22, "The echo is enraged.");
            }

            if (!m_FinalStand && ratio <= 0.04)
            {
                m_FinalStand = true;

                SpawnBomb(m_Player.Location);
                SpawnBomb(m_Player.Location);
                SpawnWallWave();

                m_Player.SendMessage(0x22, "Mondain makes his final stand!");
            }

            DateTime now = DateTime.UtcNow;

            if (now >= m_NextWallWave)
            {
                SpawnWallWave();
                m_NextWallWave = now + TimeSpan.FromSeconds(m_Enraged ? 10.0 : (m_Phase >= 2 ? 14.0 : 18.0));
            }

            if (m_Phase >= 2 && now >= m_NextBomb)
            {
                SpawnBomb(m_Player.Location);
                m_NextBomb = now + TimeSpan.FromSeconds(m_Enraged ? 10.0 : 16.0);
            }
        }

        private void SpawnWallWave()
        {
            SpawnWall(true);

            if (FinalPhase)
            {
                SpawnWall(false);
            }

            Effects.PlaySound(m_Player.Location, m_Map, 0x20C);

            m_Player.SendMessage(0x22, FinalPhase
                ? "Fire walls roll in from the north and the west. Find the gap!"
                : "A fire wall rolls across the arena. Find the gap!");
        }

        // One wall spans the arena along one axis and walks a tile at a time across
        // it, always leaving a three-tile gap somewhere along its length.
        private void SpawnWall(bool northToSouth)
        {
            int gapStart = Utility.Random(ArenaSize - 3);
            int floorZ = m_Centre.Z;

            MovingWall wall = new MovingWall(northToSouth)
            {
                Position = northToSouth ? ArenaTop : ArenaLeft
            };

            for (int lane = 0; lane < ArenaSize; lane++)
            {
                if (lane >= gapStart && lane < gapStart + 3)
                {
                    continue;
                }

                Point3D tile = northToSouth
                    ? new Point3D(ArenaLeft + lane, ArenaTop, floorZ)
                    : new Point3D(ArenaLeft, ArenaTop + lane, floorZ);

                MondainFireWallTile fire = new MondainFireWallTile();
                fire.MoveToWorld(tile, m_Map);
                wall.Tiles.Add(fire);
            }

            m_Walls.Add(wall);
        }

        private void StepWalls()
        {
            if (m_Ending || m_State != EchoState.Fighting)
            {
                return;
            }

            for (int i = m_Walls.Count - 1; i >= 0; i--)
            {
                MovingWall wall = m_Walls[i];

                wall.Position++;

                for (int t = 0; t < wall.Tiles.Count; t++)
                {
                    Item tile = wall.Tiles[t];

                    if (tile == null || tile.Deleted)
                    {
                        continue;
                    }

                    Point3D next = wall.NorthToSouth
                        ? new Point3D(tile.X, wall.Position, tile.Z)
                        : new Point3D(wall.Position, tile.Y, tile.Z);

                    tile.MoveToWorld(next, m_Map);
                }

                int limit = wall.NorthToSouth
                    ? ArenaTop + ArenaSize
                    : ArenaLeft + ArenaSize;

                if (wall.Position > limit)
                {
                    DeleteWall(wall);
                    m_Walls.RemoveAt(i);
                }
            }

            ApplyWallDamage();
        }

        private void ApplyWallDamage()
        {
            if (m_Player == null || m_Player.Deleted || !m_Player.Alive)
            {
                return;
            }

            if (DateTime.UtcNow < m_NextWallHit)
            {
                return;
            }

            for (int i = 0; i < m_Walls.Count; i++)
            {
                MovingWall wall = m_Walls[i];

                for (int t = 0; t < wall.Tiles.Count; t++)
                {
                    Item tile = wall.Tiles[t];

                    if (tile == null || tile.Deleted)
                    {
                        continue;
                    }

                    if (tile.X != m_Player.X || tile.Y != m_Player.Y)
                    {
                        continue;
                    }

                    m_Player.FixedParticles(0x3709, 1, 30, 0, EffectLayer.Waist);
                    m_Player.PlaySound(0x208);

                    AOS.Damage(m_Player, m_Boss, Utility.RandomMinMax(30, 42), 0, 100, 0, 0, 0);

                    m_NextWallHit = DateTime.UtcNow + TimeSpan.FromSeconds(1.0);

                    return;
                }
            }
        }

        private void DeleteWall(MovingWall wall)
        {
            for (int t = 0; t < wall.Tiles.Count; t++)
            {
                Item tile = wall.Tiles[t];

                if (tile != null && !tile.Deleted)
                {
                    tile.Delete();
                }
            }

            wall.Tiles.Clear();
        }

        private void ClearWalls()
        {
            for (int i = 0; i < m_Walls.Count; i++)
            {
                DeleteWall(m_Walls[i]);
            }

            m_Walls.Clear();
        }

        private void SpawnBomb(Point3D centre)
        {
            Effects.SendLocationParticles(EffectItem.Create(centre, m_Map, EffectItem.DefaultDuration), 0x36CB, 1, 20, 0x480);
            Effects.PlaySound(centre, m_Map, 0x653);

            Point3D impact = centre;

            Timer.DelayCall(TimeSpan.FromSeconds(1.5), delegate
            {
                if (m_Ending || m_State != EchoState.Fighting)
                {
                    return;
                }

                Effects.SendLocationParticles(EffectItem.Create(impact, m_Map, EffectItem.DefaultDuration), 0x36BD, 1, 30, 0);
                Effects.PlaySound(impact, m_Map, 0x307);

                if (m_Player == null || m_Player.Deleted || !m_Player.Alive || !IsInArena(m_Player))
                {
                    return;
                }

                if (Math.Abs(m_Player.X - impact.X) > 2 || Math.Abs(m_Player.Y - impact.Y) > 2)
                {
                    return;
                }

                AOS.Damage(m_Player, m_Boss, Utility.RandomMinMax(34, 46), 0, 0, 0, 0, 100);
                m_Player.SendMessage(0x22, "The energy bomb bursts.");
            });
        }



        private void SpawnOrbGate()
        {
            for (int x = -2; x <= 2; x++)
            {
                for (int y = -2; y <= 2; y++)
                {
                    if (Math.Abs(x) != 2 && Math.Abs(y) != 2)
                    {
                        continue;
                    }

                    Point3D tile = new Point3D(OrbLocation.X + x, OrbLocation.Y + y, m_Centre.Z);

                    MondainFireGate gate = new MondainFireGate(this);
                    gate.MoveToWorld(tile, m_Map);
                    m_OrbGate.Add(gate);
                }
            }

            Effects.PlaySound(OrbLocation, m_Map, 0x20C);
        }

        private void OpenOrbGate()
        {
            ClearOrbGate();

            Effects.PlaySound(OrbLocation, m_Map, 0x1FE);

            m_Boss?.PublicOverheadMessage(MessageType.Regular, 0x21, false, "The flame falters... the Gem is exposed.");
            m_Player.SendMessage(0x35, "The fire parts. The Gem of Immortality can be destroyed.");
        }

        public void OnFireGateTouched(Mobile m)
        {
            if (m_Ending || m_State != EchoState.Fighting || m != m_Player || FinalPhase)
            {
                return;
            }

            if (m == null || m.Deleted || !m.Alive)
            {
                return;
            }

            m.SendMessage(0x22, "The fire closes over you. The Gem is not yet exposed.");
            m.Kill();
        }

        private void ClearOrbGate()
        {
            for (int i = 0; i < m_OrbGate.Count; i++)
            {
                Item gate = m_OrbGate[i];

                if (gate != null && !gate.Deleted)
                {
                    gate.Delete();
                }
            }

            m_OrbGate.Clear();
        }

        private void ClearOrbPlatform()
        {
            for (int i = 0; i < m_OrbPlatform.Count; i++)
            {
                Item tile = m_OrbPlatform[i];

                if (tile != null && !tile.Deleted)
                {
                    tile.Delete();
                }
            }

            m_OrbPlatform.Clear();
        }

        private void SpawnOrb()
        {
            if (m_Orb != null && !m_Orb.Deleted)
            {
                return;
            }

            Point3D orbLocation = OrbLocation;
            Point3D baseLocation = new Point3D(orbLocation.X, orbLocation.Y, m_Centre.Z);

            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    MondainOrbPlatform tile = new MondainOrbPlatform();
                    tile.MoveToWorld(new Point3D(baseLocation.X + x, baseLocation.Y + y, baseLocation.Z), m_Map);
                    m_OrbPlatform.Add(tile);
                }
            }

            m_Orb = new MondainOrb { Encounter = this };
            m_Orb.MoveToWorld(orbLocation, m_Map);

            Effects.SendLocationParticles(EffectItem.Create(orbLocation, m_Map, EffectItem.DefaultDuration), 0x376A, 9, 30, 0x8A5);
            Effects.PlaySound(orbLocation, m_Map, 0x20C);

            m_Player.SendMessage(0x35, "An orb of Mondain's making rises at the arena's heart. He cannot die while it endures.");
        }

        public void OnOrbDestroyed()
        {
            if (m_State != EchoState.Fighting)
            {
                return;
            }

            Effects.PlaySound(m_Player.Location, m_Map, 0x3B3);

            m_Boss?.PublicOverheadMessage(MessageType.Regular, 0x21, false, "No... not the orb!");
            m_Player.SendMessage(0x35, "The orb shatters. Mondain can be slain.");
        }

        private void GuardBoss()
        {
            if (m_Boss == null || m_Boss.Deleted || CanBossDie)
            {
                return;
            }

            if (m_Boss.Hits < 1)
            {
                m_Boss.Hits = 1;
            }
        }

        public void OnBossDeath()
        {
            if (m_Ending || m_State != EchoState.Fighting)
            {
                return;
            }

            m_State = EchoState.Looting;
            m_Finish = DateTime.UtcNow;

            ClearWalls();

            Point3D cacheLocation = m_Boss != null && !m_Boss.Deleted ? m_Boss.Location : m_Player.Location;

            m_Cache = new EchoChampionCache { Encounter = this };
            m_Cache.MoveToWorld(cacheLocation, m_Map);

            m_Player.AddToBackpack(new SingedScroll(Utility.RandomMinMax(2, 4)));

            m_Player.SendMessage(0x35, "The echo collapses. A champion's cache remains.");
            m_Player.SendGump(new Gumps.EchoResultsGump(this, true, "The echo of Mondain is undone."));

            Timer.DelayCall(TimeSpan.FromMinutes(5.0), delegate
            {
                if (m_State == EchoState.Looting)
                {
                    End("The arena falls quiet.", true, false);
                }
            });
        }

        public void OnCacheUsed()
        {
            if (m_State == EchoState.Looting)
            {
                End("The cache is emptied and the arena fades.", true, false);
            }
        }

        public void OnRegionExit(Mobile m)
        {
            if (m_Ending || m_State == EchoState.Ended || m != m_Player)
            {
                return;
            }

            if (m_State == EchoState.Looting)
            {
                End("You step out of the arena with your spoils.", true, false);
            }
            else
            {
                End("You left the arena.", false);
            }
        }

        public void Forfeit()
        {
            End("The encounter was dismissed.", false);
        }

        private void End(string reason, bool victory, bool showResults = true)
        {
            if (m_Ending || m_State == EchoState.Ended)
            {
                return;
            }

            m_Ending = true;

            if (m_CountdownTimer != null)
            {
                m_CountdownTimer.Stop();
            }

            if (m_SliceTimer != null)
            {
                m_SliceTimer.Stop();
            }

            if (m_WallTimer != null)
            {
                m_WallTimer.Stop();
            }

            ClearWalls();

            if (m_Horn != null && !m_Horn.Deleted)
            {
                m_Horn.Delete();
            }

            if (m_Cache != null && !m_Cache.Deleted)
            {
                m_Cache.Delete();
            }

            if (m_Orb != null && !m_Orb.Deleted)
            {
                m_Orb.Encounter = null;
                m_Orb.Delete();
            }

            ClearOrbPlatform();
            ClearOrbGate();

            if (m_Boss != null && !m_Boss.Deleted)
            {
                m_Boss.Encounter = null;
                m_Boss.Delete();
            }

            m_State = EchoState.Ended;
            m_Finish = DateTime.UtcNow;

            if (showResults && m_Player != null && !m_Player.Deleted && m_Player.NetState != null)
            {
                m_Player.SendMessage(0x22, reason);
                m_Player.SendGump(new Gumps.EchoResultsGump(this, victory, reason));
            }

            m_Region.Unregister();

            if (m_Active == this)
            {
                m_Active = null;
            }

            m_Ending = false;
        }

        private sealed class MovingWall
        {
            public bool NorthToSouth { get; }
            public int Position { get; set; }
            public List<Item> Tiles { get; } = new List<Item>();

            public MovingWall(bool northToSouth)
            {
                NorthToSouth = northToSouth;
            }
        }
    }
}