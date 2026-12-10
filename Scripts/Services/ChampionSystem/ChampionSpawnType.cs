using Server.Mobiles;
using System;

namespace Server.Engines.CannedEvil
{
    public enum ChampionSpawnType
    {
        Abyss,
        Arachnid,
        ColdBlood,
        ForestLord,
        VerminHorde,
        UnholyTerror,
        SleepingDragon,
        Glade,
        Corrupt,
        Terror,
        Infuse,
        DragonTurtle,
        Khaldun,

        // Custom champion from the DeathKnight content pack.
        HorrorofKrynn
    }

    public class ChampionSpawnInfo
    {
        public string Name { get; }
        public Type Champion { get; }
        public Type[][] SpawnTypes { get; }
        public string[] LevelNames { get; }

        public ChampionSpawnInfo(string name, Type champion, string[] levelNames, Type[][] spawnTypes)
        {
            Name = name;
            Champion = champion;
            LevelNames = levelNames;
            SpawnTypes = spawnTypes;
        }

        public static ChampionSpawnInfo[] Table => m_Table;

        private static readonly ChampionSpawnInfo[] m_Table =
        {
            new ChampionSpawnInfo("Abyss", typeof(Semidar), new[] { "Foe", "Assassin", "Conqueror" }, new[] // Abyss
            {
                new[] { typeof(GreaterMongbat), typeof(Imp) }, // Level 1
                new[] { typeof(Gargoyle), typeof(Harpy) }, // Level 2
                new[] { typeof(FireGargoyle), typeof(StoneGargoyle) }, // Level 3
                new[] { typeof(Daemon), typeof(Succubus) }// Level 4
            }),
            new ChampionSpawnInfo("Arachnid", typeof(Mephitis), new[] { "Bane", "Killer", "Vanquisher" }, new[] // Arachnid
            {
                new[] { typeof(Scorpion), typeof(GiantSpider) }, // Level 1
                new[] { typeof(TerathanDrone), typeof(TerathanWarrior) }, // Level 2
                new[] { typeof(DreadSpider), typeof(TerathanMatriarch) }, // Level 3
                new[] { typeof(PoisonElemental), typeof(TerathanAvenger) }// Level 4
            }),
            new ChampionSpawnInfo("Cold Blood", typeof(Rikktor), new[] { "Blight", "Slayer", "Destroyer" }, new[] // Cold Blood
            {
                new[] { typeof(Lizardman), typeof(Snake) }, // Level 1
                new[] { typeof(LavaLizard), typeof(OphidianWarrior) }, // Level 2
                new[] { typeof(Drake), typeof(OphidianArchmage) }, // Level 3
                new[] { typeof(Dragon), typeof(OphidianKnight) }// Level 4
            }),
            new ChampionSpawnInfo("Forest Lord", typeof(LordOaks), new[] { "Enemy", "Curse", "Slaughterer" }, new[] // Forest Lord
            {
                new[] { typeof(Pixie), typeof(ShadowWisp) }, // Level 1
                new[] { typeof(Kirin), typeof(Wisp) }, // Level 2
                new[] { typeof(Centaur), typeof(Unicorn) }, // Level 3
                new[] { typeof(EtherealWarrior), typeof(SerpentineDragon) }// Level 4
            }),
            new ChampionSpawnInfo("Vermin Horde", typeof(Barracoon), new[] { "Adversary", "Subjugator", "Eradicator" }, new[] // Vermin Horde
            {
                new[] { typeof(GiantRat), typeof(Slime) }, // Level 1
                new[] { typeof(DireWolf), typeof(Ratman) }, // Level 2
                new[] { typeof(HellHound), typeof(RatmanMage) }, // Level 3
                new[] { typeof(RatmanArcher), typeof(SilverSerpent) }// Level 4
            }),
            new ChampionSpawnInfo("Unholy Terror", typeof(Neira), new[] { "Scourge", "Punisher", "Nemesis" }, new[] // Unholy Terror
            {
                new[] { typeof(Bogle), typeof(Ghoul), typeof(Shade), typeof(Spectre), typeof(Wraith) }, // Level 1
                new[] { typeof(BoneMagi), typeof(Mummy), typeof(SkeletalMage) }, // Level 2
                new[] { typeof(BoneKnight), typeof(Lich), typeof(SkeletalKnight) }, // Level 3
                new[] { typeof(LichLord), typeof(RottingCorpse) }// Level 4
            }),
            new ChampionSpawnInfo("Sleeping Dragon", typeof(Serado), new[] { "Rival", "Challenger", "Antagonist" }, new[] // Sleeping Dragon
            { 
                new[] { typeof(DeathwatchBeetleHatchling), typeof(Lizardman) },
                new[] { typeof(DeathwatchBeetle), typeof(Kappa) },
                new[] { typeof(LesserHiryu), typeof(RevenantLion) },
                new[] { typeof(Hiryu), typeof(Oni) }
            }),
            new ChampionSpawnInfo("Glade", typeof(Twaulo), new[] { "Banisher", "Enforcer", "Eradicator" }, new[] // Glade
            { 
                new[] { typeof(Pixie), typeof(ShadowWisp) },
                new[] { typeof(Centaur), typeof(MLDryad) },
                new[] { typeof(Satyr), typeof(CuSidhe) },
                new[] { typeof(FeralTreefellow), typeof(RagingGrizzlyBear) }
            }),
            new ChampionSpawnInfo("Corrupt", typeof(Ilhenir), new[] { "Cleanser", "Expunger", "Depurator" }, new[] // Corrupt
            {
                new[] { typeof(PlagueSpawn), typeof(Bogling) },
                new[] { typeof(PlagueBeast), typeof(BogThing) },
                new[] { typeof(PlagueBeastLord), typeof(InterredGrizzle) },
                new[] { typeof(FetidEssence), typeof(PestilentBandage) }
            }),

            new ChampionSpawnInfo("Terror", typeof(AbyssalInfernal), new[] { "Banisher", "Enforcer", "Eradicator" }, new[] // Terror
            {
                new[] { typeof(HordeMinion), typeof(ChaosDaemon) }, 
                new[] { typeof(StoneHarpy), typeof(ArcaneDaemon) }, 
                new[] { typeof(PitFiend), typeof(Moloch) }, 
                new[] { typeof(ArchDaemon), typeof(AbyssalAbomination) }
            }),
            new ChampionSpawnInfo("Infuse", typeof(PrimevalLich), new[] { "Cleanser", "Expunger", "Depurator" }, new[] // Infused
            { 
                new[] { typeof(GoreFiend), typeof(VampireBat) },
                new[] { typeof(FleshGolem), typeof(DarkWisp) }, 
                new[] { typeof(UndeadGargoyle), typeof(Wight) },
                new[] { typeof(SkeletalDrake), typeof(DreamWraith) }
            }),

            new ChampionSpawnInfo( "Valley", typeof( DragonTurtle ), new[]{ "Explorer", "Huntsman", "Msafiri" } , new[] // Dragon Turtle
            {																											
				new[]{ typeof( MyrmidexDrone ), typeof( MyrmidexLarvae ) }, 
				new[]{ typeof( SilverbackGorilla ), typeof( WildTiger ) }, 
				new[]{ typeof( GreaterPhoenix  ), typeof( Infernus ) }, 
				new[]{ typeof( Dimetrosaur ), typeof( Allosaurus ) }											   
			} ),

                        new ChampionSpawnInfo( "Khaldun", typeof( KhalAnkur ), new[]{ "Banisher", "Enforcer", "Eradicator" } , new[] // Khal Ankur
            {																																			                        
				new[]{ typeof( SkelementalKnight ), typeof( KhaldunBlood ) },							 
				new[]{ typeof( SkelementalMage ), typeof( Viscera ) },											   
				new[]{ typeof( CultistAmbusher  ), typeof( ShadowFiend ) },										
				new[]{ typeof( KhalAnkurWarriors ) }											                    
			} ),

            new ChampionSpawnInfo( "Horror of Krynn", typeof( LordSoth ), new[]{ "Bane", "Challenger", "Slayer" }, new[] // Horror of Krynn
            {
                new[]{ typeof( Skeleton ), typeof( Wraith ) },
                new[]{ typeof( Spectre ), typeof( BoneMagi ) },
                new[]{ typeof( UndeadKnight ), typeof( Lich ) },
                new[]{ typeof( LichLord ), typeof( SkeletalDragon ) }
            } )
        };

        //
        // The enum value is the table index, so a row added to the wrong place
        // answers with the wrong champion and level list and nothing else would
        // notice. This check runs at startup through ScriptCompiler.Invoke.
        //
        public static void Initialize()
        {
            Validate();
        }

        public static void Validate()
        {
            var types = Enum.GetValues(typeof(ChampionSpawnType));

            if (m_Table.Length != types.Length)
            {
                throw new InvalidOperationException(
                    $"ChampionSpawnInfo has {m_Table.Length} rows but " +
                    $"ChampionSpawnType has {types.Length} values. Add the missing row " +
                    "at the end of m_Table, in the same order as the enum.");
            }

            for (var i = 0; i < types.Length; i++)
            {
                var type = (ChampionSpawnType)types.GetValue(i);

                if ((int)type != i)
                {
                    throw new InvalidOperationException(
                        $"ChampionSpawnType.{type} has value {(int)type} but sits at " +
                        $"index {i}. The enum must be sequential because its value is " +
                        "the table index.");
                }

                var info = m_Table[i];

                if (info == null || string.IsNullOrWhiteSpace(info.Name) || info.Champion == null)
                {
                    throw new InvalidOperationException(
                        $"ChampionSpawnInfo row {i} ({type}) is missing its name or champion.");
                }

                if (info.LevelNames == null || info.LevelNames.Length == 0 ||
                    info.SpawnTypes == null || info.SpawnTypes.Length == 0)
                {
                    throw new InvalidOperationException(
                        $"ChampionSpawnInfo row {i} for {type} has no level names or spawn types.");
                }

                foreach (var level in info.SpawnTypes)
                {
                    if (level == null || level.Length == 0)
                    {
                        throw new InvalidOperationException(
                            $"ChampionSpawnInfo row {i} for {type} has an empty spawn level.");
                    }
                }
            }
        }

        public static ChampionSpawnInfo GetInfo(ChampionSpawnType type)
        {
            int v = (int)type;

            if (v < 0 || v >= m_Table.Length)
                v = 0;

            return m_Table[v];
        }
    }
}
