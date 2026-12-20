// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server;
using Server.Items;
using Server.Mobiles;

using Xunit;

namespace Server.Tests
{
    public class PathingTests
    {
        [Fact]
        public void SameTileOtherFloorIsNotReached()
        {
            var lower = new Point3D(1300, 1560, 30);
            var upper = new Point3D(1300, 1560, 52);

            Assert.False(PathFollower.Reached(lower, upper, 0));
            Assert.False(PathFollower.Reached(lower, upper, 1));
            Assert.True(PathFollower.Reached(lower, upper, 2));

            Assert.True(PathFollower.Reached(lower, new Point3D(1300, 1560, 45), 1));
            Assert.False(PathFollower.Reached(lower, new Point3D(1300, 1560, 46), 1));

            Assert.True(PathFollower.IsSameTileOtherFloor(lower, upper));
            Assert.False(PathFollower.IsSameTileOtherFloor(lower, new Point3D(1300, 1560, 45)));
            Assert.False(PathFollower.IsSameTileOtherFloor(lower, new Point3D(1301, 1560, 52)));
        }

        [Fact]
        public void StairZStepKeepsPathAndFloorJumpDropsIt()
        {
            Assert.True(PathFollower.KeepsPathAcrossZ(30, 34));
            Assert.True(PathFollower.KeepsPathAcrossZ(30, 44));
            Assert.True(PathFollower.KeepsPathAcrossZ(30, 45));
            Assert.False(PathFollower.KeepsPathAcrossZ(30, 46));
            Assert.False(PathFollower.KeepsPathAcrossZ(30, 52));
            Assert.True(PathFollower.KeepsPathAcrossZ(44, 30));
        }

        [Fact]
        public void MovementPathDoesNotTreatOtherFloorTileAsSameSpot()
        {
            var lower = new Point3D(1300, 1560, 30);

            Assert.True(MovementPath.IsSameSpot(lower, new Point3D(1300, 1560, 45)));
            Assert.False(MovementPath.IsSameSpot(lower, new Point3D(1300, 1560, 46)));
            Assert.False(MovementPath.IsSameSpot(lower, new Point3D(1300, 1560, 52)));
            Assert.True(MovementPath.IsSameSpot(lower, new Point3D(1301, 1560, 30)));
        }

        [Fact]
        public void LegacyNavSkipUsesXyOnlyAndRoutedSkipNeedsHeight()
        {
            var lanePoint = new Point3D(973, 1830, 0);

            Assert.True(BaseAI.CanSkipNavPoint(985, 1840, 90, lanePoint, false));
            Assert.False(BaseAI.CanSkipNavPoint(985, 1856, 90, lanePoint, false));

            Assert.False(BaseAI.CanSkipNavPoint(985, 1840, 90, lanePoint, true));
            Assert.True(BaseAI.CanSkipNavPoint(
                985,
                1840,
                10,
                new Point3D(973, 1830, 0),
                true));
        }

        [Fact]
        public void SameGoalKeepsActivePathForFreshPoint()
        {
            var goal = new Point3D(1300, 1560, 52);

            Assert.True(PathFollower.SameGoal(goal, new Point3D(1300, 1560, 52)));
            Assert.False(PathFollower.SameGoal(goal, new Point3D(1300, 1560, 30)));
            Assert.False(PathFollower.SameGoal(goal, new Point3D(1310, 1560, 52)));
            Assert.False(PathFollower.SameGoal(goal, null));
        }

        [Fact]
        public void TeleporterEdgeNeedsCreaturesSameMapAndNoBlocker()
        {
            var map = new Map(1, 1, 0, 128, 128, 0, "Trammel", MapRules.TrammelRules);
            var other = new Map(2, 2, 0, 128, 128, 0, "Felucca", MapRules.FeluccaRules);
            var destination = new Point3D(110, 120, 5);

            Assert.True(Teleporter.CanUseForCreaturePath(
                true,
                true,
                false,
                false,
                false,
                false,
                false,
                false,
                false,
                destination,
                map,
                null,
                out Point3D hop));
            Assert.Equal(destination, hop);

            Assert.False(Teleporter.CanUseForCreaturePath(
                true, false, false, false, false, false, false, false, false,
                destination, map, null, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                false, true, false, false, false, false, false, false, false,
                destination, map, null, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, false, false, false, false, false,
                Point3D.Zero, map, null, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, false, false, false, false, false,
                destination, map, other, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, true, true, false, false, false, false, false,
                destination, map, map, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, true, true, false, false, false,
                destination, map, map, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, false, false, true, false, false,
                destination, map, map, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, false, false, false, true, false,
                destination, map, map, out _));
            Assert.False(Teleporter.CanUseForCreaturePath(
                true, true, false, false, false, false, false, false, true,
                destination, map, map, out _));
        }

        [Fact]
        public void TeleporterHopMustMoveCloserToGoal()
        {
            var start = new Point3D(100, 100, 0);
            var goal = new Point3D(140, 100, 0);

            Assert.True(MovementPath.TeleportMovesCloser(
                start,
                new Point3D(130, 100, 0),
                goal));
            Assert.False(MovementPath.TeleportMovesCloser(
                start,
                new Point3D(100, 100, 0),
                goal));
            Assert.False(MovementPath.TeleportMovesCloser(
                start,
                new Point3D(80, 100, 0),
                goal));
            Assert.Equal(12, MovementPath.TeleportEstimateSteps(
                new Point3D(10, 20, 0),
                new Point3D(22, 17, 0)));
        }

        [Fact]
        public void RoutedGoalRefreshesWhenWaypointPointChanges()
        {
            var goal = new Point3D(1300, 1560, 52);

            Assert.False(BaseAI.NavGoalNeedsRefresh(goal, 0, 0, new Point3D(1300, 1560, 52)));
            Assert.True(BaseAI.NavGoalNeedsRefresh(goal, 0, 1, new Point3D(1300, 1560, 52)));
            Assert.True(BaseAI.NavGoalNeedsRefresh(goal, 0, 0, new Point3D(1310, 1560, 52)));
            Assert.True(BaseAI.NavGoalNeedsRefresh(goal, 0, 0, new Point3D(1300, 1560, 30)));
            Assert.True(BaseAI.NavGoalNeedsRefresh(null, -1, 0, new Point3D(1300, 1560, 52)));
        }
    }
}
