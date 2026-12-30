using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class HouseStateEngineTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void HitTest_BookshelfInBedroom_MatchesAcrossAllIntegerScales(int scale)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 80f, clock.Now));

        var shelf = engine.GetRoom(RoomId.Bedroom).Hotspots.First(h => h.Id == "bookshelf");
        double sx = (shelf.Bounds.X + shelf.Bounds.Width / 2.0) * scale;
        double sy = (shelf.Bounds.Y + shelf.Bounds.Height / 2.0) * scale;

        var hit = engine.HitTest(sx, sy, scale);
        Assert.Equal(HitTargetKind.Furniture, hit.Kind);
        Assert.Equal("bookshelf", hit.TargetId);
    }

    [Fact]
    public void HitTest_TopTransparentMarginAndOutOfBounds_ReturnsNone()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom);

        Assert.Equal(HitTargetKind.None, engine.HitTest(340, 2, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(-10, 100, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(900, 100, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(double.NaN, 100, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(100, double.PositiveInfinity, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(340, 22, 2).Kind); // y = 11 virtual (top margin)
        Assert.Equal(HitTargetKind.None, engine.HitTest(14, 120, 2).Kind); // x = 7 virtual (left margin)
        Assert.Equal(HitTargetKind.None, engine.HitTest(664, 120, 2).Kind); // x = 332 virtual (right margin)
    }

    [Theory]
    [InlineData(true, 0.0, 0)]
    [InlineData(true, 10.0, 0)]
    [InlineData(false, 0.0, 60)]
    [InlineData(false, 1.5, 60)]
    [InlineData(false, 4.99, 60)]
    [InlineData(false, 5.0, 15)]
    [InlineData(false, 6.0, 15)]
    [InlineData(false, double.NaN, 15)]
    [InlineData(false, double.PositiveInfinity, 15)]
    public void GetTargetFps_ReturnsExpectedAdaptiveRate(bool hidden, double idleSeconds, int expectedFps)
    {
        Assert.Equal(expectedFps, HouseStateEngine.GetTargetFps(hidden, idleSeconds));
    }

    [Fact]
    public void Rooms_ContainExpectedHotspotsInsideInteriorWithoutOverlaps()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom);

        Assert.Equal(4, engine.Rooms.Count);

        var expectedByRoom = new Dictionary<RoomId, Dictionary<string, string>>
        {
            [RoomId.Bedroom] = new()
            {
                ["bookshelf"] = "Lemari Buku",
                ["study_desk"] = "Meja Belajar",
                ["bed"] = "Kasur",
                ["wall_clock"] = "Jam Dinding"
            },
            [RoomId.Kitchen] = new()
            {
                ["stove"] = "Kompor",
                ["dining_table"] = "Meja Makan"
            },
            [RoomId.Living] = new()
            {
                ["sofa"] = "Sofa",
                ["note_board"] = "Papan Notes"
            },
            [RoomId.Garden] = new()
            {
                ["garden_plants"] = "Tanaman"
            }
        };

        foreach (var (roomId, expectedHotspots) in expectedByRoom)
        {
            var room = engine.GetRoom(roomId);
            Assert.Equal(roomId, room.Id);
            Assert.Equal(HouseStateEngine.FloorY, room.FloorY);
            Assert.Equal(24, room.FloorLeftX);
            Assert.Equal(316, room.FloorRightX);
            Assert.Equal(expectedHotspots.Count, room.Hotspots.Count);

            foreach (var hotspot in room.Hotspots)
            {
                Assert.True(expectedHotspots.TryGetValue(hotspot.Id, out var expectedLabel));
                Assert.Equal(expectedLabel, hotspot.Label);
                Assert.Equal(roomId, hotspot.Room);
                Assert.False(string.IsNullOrWhiteSpace(hotspot.PlaceholderMessage));
                Assert.True(
                    hotspot.PlaceholderMessage.Length <= 34,
                    $"{hotspot.Id} PlaceholderMessage length {hotspot.PlaceholderMessage.Length} exceeds 34 chars: '{hotspot.PlaceholderMessage}'.");
                Assert.True(hotspot.Bounds.Width > 0 && hotspot.Bounds.Height > 0);
                Assert.True(hotspot.Bounds.X >= 8, $"{hotspot.Id} X={hotspot.Bounds.X} < 8");
                Assert.True(hotspot.Bounds.X + hotspot.Bounds.Width <= 332, $"{hotspot.Id} right edge > 332");
                Assert.True(hotspot.Bounds.Y >= 12, $"{hotspot.Id} Y={hotspot.Bounds.Y} < 12");
                Assert.True(hotspot.Bounds.Y + hotspot.Bounds.Height <= 108, $"{hotspot.Id} bottom edge > 108");
            }

            for (int i = 0; i < room.Hotspots.Count; i++)
            {
                for (int j = i + 1; j < room.Hotspots.Count; j++)
                {
                    var a = room.Hotspots[i].Bounds;
                    var b = room.Hotspots[j].Bounds;
                    bool overlaps =
                        a.X < b.X + b.Width &&
                        a.X + a.Width > b.X &&
                        a.Y < b.Y + b.Height &&
                        a.Y + a.Height > b.Y;
                    Assert.False(overlaps, $"{room.Hotspots[i].Id} overlaps {room.Hotspots[j].Id} in {roomId}");
                }
            }
        }
    }

    [Fact]
    public void HitTest_CharacterTakesPrecedenceOverFurnitureOnlyWhenInViewedRoom()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom,
            new CharacterState("starter", RoomId.Bedroom, CharacterFsmState.Idle, 165f, clock.Now));

        Assert.True(engine.IsCharacterInViewedRoom);

        // Character stands at (165, 90), which overlaps study_desk.
        var desk = engine.GetRoom(RoomId.Bedroom).Hotspots.First(h => h.Id == "study_desk");
        Assert.True(desk.Bounds.Contains(165, 76));

        var characterHit = engine.HitTest(165 * 2, 76 * 2, 2);
        Assert.Equal(HitTargetKind.Character, characterHit.Kind);
        Assert.Equal("character", characterHit.TargetId);
        Assert.False(string.IsNullOrWhiteSpace(characterHit.Label));

        // Left side of study desk outside the character box still hits the desk.
        var deskHit = engine.HitTest((desk.Bounds.X + 4) * 2, 76 * 2, 2);
        Assert.Equal(HitTargetKind.Furniture, deskHit.Kind);
        Assert.Equal("study_desk", deskHit.TargetId);

        // Move view away and back: view switch does not relocate the character.
        engine.SwitchViewedRoom(RoomId.Kitchen);
        Assert.False(engine.IsCharacterInViewedRoom);
        Assert.Equal(RoomId.Bedroom, engine.CharacterRoom);
        Assert.Equal(HitTargetKind.None, engine.HitTest(165 * 2, 76 * 2, 2).Kind);

        // If character is in Kitchen instead, Bedroom coordinates hit the desk directly.
        var engineOtherRoom = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 165f, clock.Now));
        Assert.False(engineOtherRoom.IsCharacterInViewedRoom);
        var uncoveredDeskHit = engineOtherRoom.HitTest(165 * 2, 76 * 2, 2);
        Assert.Equal(HitTargetKind.Furniture, uncoveredDeskHit.Kind);
        Assert.Equal("study_desk", uncoveredDeskHit.TargetId);
    }

    [Fact]
    public void HitTest_MatchesHotspotsInEveryRoom()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Kitchen,
            new CharacterState("starter", RoomId.Garden, CharacterFsmState.Idle, 280f, clock.Now));

        foreach (var room in engine.Rooms)
        {
            engine.SwitchViewedRoom(room.Id);
            foreach (var hotspot in room.Hotspots)
            {
                double sx = (hotspot.Bounds.X + hotspot.Bounds.Width / 2.0) * 2;
                double sy = (hotspot.Bounds.Y + hotspot.Bounds.Height / 2.0) * 2;
                var hit = engine.HitTest(sx, sy, 2);
                Assert.Equal(HitTargetKind.Furniture, hit.Kind);
                Assert.Equal(hotspot.Id, hit.TargetId);
                Assert.Equal(hotspot.Label, hit.Label);
                Assert.Equal(hotspot.PlaceholderMessage, hit.PlaceholderMessage);
            }
        }
    }

    [Fact]
    public void SetFocusMode_MovesViewAndCharacterToBedroomStudy_AndKeepsViewOnExit()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 100f, clock.Now));

        engine.SetFocusMode(true);

        Assert.Equal(RoomId.Bedroom, engine.ActiveViewedRoom);
        Assert.Equal(RoomId.Bedroom, engine.CharacterRoom);
        Assert.True(engine.IsCharacterInViewedRoom);
        Assert.Equal(CharacterFsmState.Study, engine.CharacterState);
        Assert.Equal(165f, engine.CharacterPosX);
        Assert.True(engine.CurrentPose.FacingRight);
        Assert.Equal(0f, engine.CurrentPose.TiltDegrees);

        // Study desk sits right behind the character during focus mode.
        var desk = engine.GetRoom(RoomId.Bedroom).Hotspots.First(h => h.Id == "study_desk");
        Assert.InRange(engine.CharacterPosX, desk.Bounds.X, desk.Bounds.X + desk.Bounds.Width);

        engine.SetFocusMode(false);
        Assert.Equal(RoomId.Bedroom, engine.ActiveViewedRoom);
        Assert.Equal(CharacterFsmState.Idle, engine.CharacterState);
    }

    [Fact]
    public void HandleCharacterClicked_AndTick_TriggerTalkSquashAndAdvanceSimulation()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 120f, clock.Now));

        engine.HandleCharacterClicked();

        Assert.Equal(CharacterFsmState.Talk, engine.CharacterState);
        Assert.True(engine.CurrentPose.ScaleX > 1.0f);
        Assert.True(engine.CurrentPose.ScaleY < 1.0f);

        engine.Tick(0.05f);
        Assert.Contains(engine.CurrentPose.Particles, p => p.Kind == ParticleKind.Heart);

        // Large delta spike must remain finite and within floor bounds.
        engine.Tick(500f);
        Assert.InRange(engine.CharacterPosX, 24f, 316f);
        Assert.True(float.IsFinite(engine.CurrentPose.OffsetY));
        Assert.InRange(engine.CurrentPose.ScaleX, 0.85f, 1.15f);
        Assert.InRange(engine.CurrentPose.ScaleY, 0.85f, 1.15f);
    }

    [Fact]
    public void CaptureCharacterState_ReturnsSnapshotWithClockTimestampAndSanitizedId()
    {
        var now = new DateTimeOffset(2026, 12, 27, 11, 30, 0, TimeSpan.FromHours(7));
        var clock = new FakeClock(now);
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Garden,
            new CharacterState("starter", RoomId.Garden, CharacterFsmState.TendGarden, 200f, now));

        var snapshot = engine.CaptureCharacterState("  cozy_bot  ");
        Assert.Equal("cozy_bot", snapshot.ActiveCharacterId);
        Assert.Equal(RoomId.Garden, snapshot.CurrentRoomId);
        Assert.Equal(CharacterFsmState.TendGarden, snapshot.FsmState);
        Assert.Equal(200f, snapshot.PosX);
        Assert.Equal(now, snapshot.UpdatedAt);

        Assert.Equal("starter", engine.CaptureCharacterState(" ").ActiveCharacterId);
    }

    [Fact]
    public void ConstructorAndRoomMethods_ValidateInvalidArguments()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        Assert.Throws<ArgumentNullException>(() => new HouseStateEngine(null!, new FixedRandom(), RoomId.Bedroom));
        Assert.Throws<ArgumentNullException>(() => new HouseStateEngine(clock, null!, RoomId.Bedroom));

        var engine = new HouseStateEngine(clock, new FixedRandom(), (RoomId)99);
        Assert.Equal(RoomId.Bedroom, engine.ActiveViewedRoom);

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetRoom((RoomId)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SwitchViewedRoom((RoomId)99));
    }
}
