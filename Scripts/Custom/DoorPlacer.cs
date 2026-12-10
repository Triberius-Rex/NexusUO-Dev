using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using Server.Commands;
using Server.Gumps;
using Server.Items;
using Server.Network;
using Server.Targeting;

namespace Server.Custom
{
    //
    // A gump that places doors.
    //
    // Every door and gate in the scripts is a BaseDoor with a public
    // (DoorFacing) constructor, so the list of types is read from the
    // assembly instead of being copied into a table here: a door added
    // later appears in the gump without touching this file, and a door
    // whose constructor needs more than a facing (the house doors take a
    // base item id, the craftable stone door takes a DoorType) is left out
    // rather than listed with parameters nobody can supply from a gump.
    //
    // The flow is three clicks: type, facing, then the ground.
    //
    public static class DoorPlacer
    {
        // The eight facings every stock door is built with.
        private static readonly DoorFacing[] CommonFacings =
        {
            DoorFacing.WestCW,
            DoorFacing.EastCCW,
            DoorFacing.WestCCW,
            DoorFacing.EastCW,
            DoorFacing.SouthCW,
            DoorFacing.NorthCCW,
            DoorFacing.SouthCCW,
            DoorFacing.NorthCW
        };

        // Sliding doors index their art from the four sliding values, so
        // the stock facings would show the wrong frames for them.
        private static readonly DoorFacing[] SlidingFacings =
        {
            DoorFacing.SouthSW,
            DoorFacing.SouthSE,
            DoorFacing.WestSS,
            DoorFacing.WestSN
        };

        //
        // Rebuilt rather than baked in at class load: a door compiled after
        // startup (a script recompile while the shard runs) is in the list
        // the next time the command opens, not after a restart.
        //
        private static List<Type> _types = BuildTypes();

        public static IReadOnlyList<Type> Types => _types;

        public static void Initialize()
        {
            _types = BuildTypes();

            CommandSystem.Register(
                "PlaceDoor",
                AccessLevel.GameMaster,
                PlaceDoor_OnCommand);
        }

        [Usage("PlaceDoor")]
        [Description(
            "Opens a gump that places any door or gate type at a targeted " +
            "location.")]
        private static void PlaceDoor_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            if (from.Map == null || from.Map == Map.Internal)
            {
                from.SendMessage("You cannot place doors from here.");
                return;
            }

            _types = BuildTypes();

            from.SendGump(new DoorTypeGump());
        }

        //
        // Every non-abstract BaseDoor that a gump can actually build: the
        // constructable (DoorFacing) constructor the stock doors use, or a
        // constructable parameterless one (the two portcullises). Sorted by
        // name so the gump does not depend on the order the compiler
        // happened to emit the types in.
        //
        private static List<Type> BuildTypes()
        {
            var types = new List<Type>();

            Type[] facingSignature = { typeof(DoorFacing) };

            foreach (Type type in typeof(BaseDoor).Assembly.GetTypes())
            {
                if (type.IsAbstract || !typeof(BaseDoor).IsAssignableFrom(type))
                {
                    continue;
                }

                ConstructorInfo withFacing = type.GetConstructor(facingSignature);
                ConstructorInfo withoutFacing = type.GetConstructor(Type.EmptyTypes);

                bool takesFacing = withFacing != null &&
                    Add.IsConstructable(withFacing, AccessLevel.GameMaster);

                bool takesNothing = withoutFacing != null &&
                    Add.IsConstructable(withoutFacing, AccessLevel.GameMaster);

                if (!takesFacing && !takesNothing)
                {
                    continue;
                }

                types.Add(type);
            }

            types.Sort(
                (a, b) => string.Compare(
                    a.Name,
                    b.Name,
                    StringComparison.OrdinalIgnoreCase));

            return types;
        }

        internal static bool NeedsFacing(Type type)
        {
            return type.GetConstructor(new[] { typeof(DoorFacing) }) != null;
        }

        internal static DoorFacing[] FacingsFor(Type type)
        {
            return type.Name.IndexOf(
                       "Sliding",
                       StringComparison.OrdinalIgnoreCase) >= 0
                ? SlidingFacings
                : CommonFacings;
        }

        //
        // "IronGateShort" reads as a class name; "Iron Gate Short" reads as
        // a door in a list. Digits are split too ("SecretStoneDoor1").
        //
        internal static string SplitName(string name)
        {
            var builder = new StringBuilder(name.Length + 8);

            for (int i = 0; i < name.Length; i++)
            {
                char current = name[i];

                if (i > 0)
                {
                    char previous = name[i - 1];

                    bool startsWord =
                        (char.IsUpper(current) && !char.IsUpper(previous)) ||
                        (char.IsDigit(current) && !char.IsDigit(previous)) ||
                        (char.IsUpper(current) &&
                         char.IsUpper(previous) &&
                         i + 1 < name.Length &&
                         char.IsLower(name[i + 1]));

                    if (startsWord)
                    {
                        builder.Append(' ');
                    }
                }

                builder.Append(current);
            }

            return builder.ToString();
        }

        internal static void BeginTarget(Mobile from, Type type)
        {
            from.Target = new DoorPlacementTarget(type, null);

            from.SendMessage(
                0x40,
                $"Target the ground for {SplitName(type.Name)}.");
        }

        internal static void BeginTarget(Mobile from, Type type, DoorFacing facing)
        {
            from.Target = new DoorPlacementTarget(type, facing);

            from.SendMessage(
                0x40,
                $"Target the ground for {SplitName(type.Name)} ({facing}).");
        }

        internal static void Place(
            Mobile from,
            Type type,
            DoorFacing? facing,
            Point3D point)
        {
            Map map = from.Map;

            if (map == null || map == Map.Internal)
            {
                from.SendMessage("You cannot place doors from here.");
                return;
            }

            BaseDoor door;

            try
            {
                door = facing.HasValue
                    ? Activator.CreateInstance(type, facing.Value) as BaseDoor
                    : Activator.CreateInstance(type) as BaseDoor;
            }
            catch (Exception ex)
            {
                from.SendMessage(0x22, $"Could not build {type.Name}: {ex.Message}");
                return;
            }

            if (door == null)
            {
                from.SendMessage(0x22, $"{type.Name} did not build a door.");
                return;
            }

            door.MoveToWorld(point, map);

            if (door.Deleted || door.Map != map)
            {
                from.SendMessage(
                    0x22,
                    $"The map refused {SplitName(type.Name)} at {point}.");

                if (!door.Deleted)
                {
                    door.Delete();
                }

                return;
            }

            string label = SplitName(type.Name) +
                (facing.HasValue ? $" ({facing.Value})" : string.Empty);

            CommandLogging.WriteLine(
                from,
                $"{from.AccessLevel} {CommandLogging.Format(from)} placing " +
                $"{type.Name} at {point} in {map} " +
                $"(serial 0x{door.Serial.Value:X})");

            from.SendMessage(0x40, $"Placed {label} at {point}.");
        }
    }

    //
    // The type list: two columns so the whole set fits on one page.
    //
    public sealed class DoorTypeGump : Gump
    {
        //
        // The list this page rendered. The reply is matched against it, not
        // against the live list, so a refresh that lands while the gump is
        // open cannot make a click land on a different door.
        //
        private readonly IReadOnlyList<Type> _types;

        public DoorTypeGump()
            : base(60, 40)
        {
            IReadOnlyList<Type> types = DoorPlacer.Types;

            _types = types;

            int rows = (types.Count + 1) / 2;
            int height = 100 + (rows * 20);

            AddPage(0);
            AddBackground(0, 0, 560, height, 5054);
            AddImageTiled(8, 8, 544, height - 16, 2624);
            AddAlphaRegion(8, 8, 544, height - 16);

            AddHtml(
                20,
                14,
                520,
                20,
                "<BASEFONT COLOR=#FFFFFF><B>Door and gate placer</B>",
                false,
                false);

            AddLabel(
                20,
                42,
                1152,
                "Pick a type, then a facing, then the ground.");

            AddLabel(
                20,
                60,
                1152,
                "Right-click the cursor to cancel. [PlaceDoor reopens this.");

            for (int i = 0; i < types.Count; i++)
            {
                int column = i < rows ? 0 : 1;
                int row = i % rows;

                int x = 20 + (column * 272);
                int y = 86 + (row * 20);

                AddButton(x, y, 4005, 4007, i + 1, GumpButtonType.Reply, 0);
                AddLabel(x + 32, y, 1153, DoorPlacer.SplitName(types[i].Name));
            }
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;

            if (from == null)
            {
                return;
            }

            int index = info.ButtonID - 1;

            if (index < 0 || index >= _types.Count)
            {
                return;
            }

            Type type = _types[index];

            //
            // A door with no constructor parameters (the portcullises) has
            // no facing to pick, so the target is the next step.
            //
            if (!DoorPlacer.NeedsFacing(type))
            {
                DoorPlacer.BeginTarget(from, type);
                return;
            }

            from.SendGump(new DoorFacingGump(type));
        }
    }

    //
    // The facing list for the chosen type. Picking one starts the target,
    // and a successful placement comes back to this page, so a row of
    // doors can be placed without starting over.
    //
    public sealed class DoorFacingGump : Gump
    {
        private readonly Type _type;

        public DoorFacingGump(Type type)
            : base(60, 40)
        {
            _type = type;

            DoorFacing[] facings = DoorPlacer.FacingsFor(type);

            int rows = (facings.Length + 1) / 2;
            int height = 128 + (rows * 26);

            AddPage(0);
            AddBackground(0, 0, 460, height, 5054);
            AddImageTiled(8, 8, 444, height - 16, 2624);
            AddAlphaRegion(8, 8, 444, height - 16);

            AddHtml(
                20,
                12,
                420,
                20,
                "<BASEFONT COLOR=#FFFFFF><B>" +
                DoorPlacer.SplitName(type.Name) +
                "</B>",
                false,
                false);

            AddLabel(20, 42, 1152, "Facing of the closed door:");
            AddLabel(20, 60, 1152, "The door opens toward the side it names.");

            for (int i = 0; i < facings.Length; i++)
            {
                int column = i < rows ? 0 : 1;
                int row = i % rows;

                int x = 20 + (column * 210);
                int y = 86 + (row * 26);

                AddButton(x, y, 4005, 4007, i + 1, GumpButtonType.Reply, 0);
                AddLabel(
                    x + 32,
                    y,
                    1153,
                    DoorPlacer.SplitName(facings[i].ToString()));
            }

            AddButton(
                20,
                height - 32,
                4014,
                4016,
                100,
                GumpButtonType.Reply,
                0);

            AddLabel(52, height - 32, 1153, "Back to the type list");
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;

            if (from == null)
            {
                return;
            }

            if (info.ButtonID == 100)
            {
                from.SendGump(new DoorTypeGump());
                return;
            }

            DoorFacing[] facings = DoorPlacer.FacingsFor(_type);

            int index = info.ButtonID - 1;

            if (index < 0 || index >= facings.Length)
            {
                return;
            }

            DoorPlacer.BeginTarget(from, _type, facings[index]);
        }
    }

    //
    // Ground target. The point the client picks is the surface the cursor
    // is on, which is where the door's own Z belongs; targeting an item
    // uses its top so a door can be dropped on a floor tile.
    //
    public sealed class DoorPlacementTarget : Target
    {
        private readonly Type _type;
        private readonly DoorFacing? _facing;

        public DoorPlacementTarget(Type type, DoorFacing? facing)
            : base(-1, true, TargetFlags.None)
        {
            _type = type;
            _facing = facing;
        }

        protected override void OnTarget(Mobile from, object targeted)
        {
            if (!(targeted is IPoint3D point))
            {
                return;
            }

            if (point is Item item)
            {
                point = item.GetWorldTop();
            }
            else if (point is Mobile mobile)
            {
                point = mobile.Location;
            }

            DoorPlacer.Place(from, _type, _facing, new Point3D(point));

            if (_facing.HasValue)
            {
                from.SendGump(new DoorFacingGump(_type));
            }
            else
            {
                from.SendGump(new DoorTypeGump());
            }
        }
    }
}
