using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class CharacterBehaviorFsmTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private sealed class FixedRandom(int nextInt, float nextFloat = 0.5f) : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) =>
            Math.Clamp(nextInt, minInclusive, maxExclusive - 1);

        public float NextFloat() => nextFloat;
    }

    private sealed class SequenceRandom(int[] ints, float[] floats) : IRandomSource
    {
        private int _intIndex;
        private int _floatIndex;

        public int NextInt(int minInclusive, int maxExclusive)
        {
            int raw = ints[Math.Min(_intIndex++, ints.Length - 1)];
            return Math.Clamp(raw, minInclusive, maxExclusive - 1);
        }

        public float NextFloat() => floats[Math.Min(_floatIndex++, floats.Length - 1)];
    }

    [Fact]
    public void Update_LargeDeltaSpike_ClampsStepAndKeepsCharacterWithinFloorBounds()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.9f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Walk, 310f, clock.Now));

        fsm.Update(300f);

        Assert.InRange(fsm.PosX, CharacterBehaviorFsm.MinFloorX, CharacterBehaviorFsm.MaxFloorX);
        Assert.False(float.IsNaN(fsm.PosX));
        // Clamped to MaxDeltaSeconds (0.1s) * ~28 px/s toward 286.8f.
        Assert.Equal(307.2f, fsm.PosX, precision: 2);
        Assert.False(fsm.FacingRight);
    }

    [Fact]
    public void SetFocusMode_FromKitchenCook_MovesToBedroomStudy_AndResumesRoamingOnStop()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 100f, clock.Now));

        fsm.SetFocusMode(true);
        Assert.True(fsm.IsFocusMode);
        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Study, fsm.CurrentState);
        Assert.Equal(165f, fsm.PosX);

        fsm.Update(1.0f);
        Assert.Equal(CharacterFsmState.Study, fsm.CurrentState);

        fsm.SetFocusMode(false);
        Assert.False(fsm.IsFocusMode);
        Assert.Equal(CharacterFsmState.Idle, fsm.CurrentState);

        for (int i = 0; i < 120; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.NotEqual(CharacterFsmState.Study, fsm.CurrentState);
    }

    [Fact]
    public void Update_LateNightHour_TransitionsTowardBedroomSleep()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.05f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        for (int i = 0; i < 100; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Sleep, fsm.CurrentState);
    }

    [Fact]
    public void SetFocusMode_ExitWithHighRandomRoll_FirstTransitionIsNotStudy()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.95f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        fsm.SetFocusMode(true);
        fsm.SetFocusMode(false);
        Assert.Equal(CharacterFsmState.Idle, fsm.CurrentState);

        // Short post-focus idle timer (<= 4s) must expire and pick a non-Study state.
        for (int i = 0; i < 41; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.NotEqual(CharacterFsmState.Idle, fsm.CurrentState);
        Assert.NotEqual(CharacterFsmState.Study, fsm.CurrentState);
    }

    [Fact]
    public void SetFocusMode_FalseWhenNotInFocus_DoesNotInterruptCurrentState()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 100f, clock.Now));

        fsm.SetFocusMode(false);

        Assert.False(fsm.IsFocusMode);
        Assert.Equal(RoomId.Kitchen, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Cook, fsm.CurrentState);
        Assert.Equal(100f, fsm.PosX);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-5f)]
    [InlineData(0f)]
    public void Update_NonFiniteOrNonPositiveDelta_LeavesStateAndPositionUnchanged(float delta)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.9f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Walk, 150f, clock.Now));

        fsm.Update(delta);

        Assert.Equal(150f, fsm.PosX);
        Assert.Equal(RoomId.Living, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Walk, fsm.CurrentState);
    }

    [Theory]
    [InlineData(-100f, CharacterFsmState.Idle, 24f)]
    [InlineData(999f, CharacterFsmState.Idle, 316f)]
    [InlineData(float.NaN, CharacterFsmState.Idle, 170f)]
    [InlineData(float.PositiveInfinity, CharacterFsmState.Idle, 170f)]
    [InlineData(float.NegativeInfinity, CharacterFsmState.Idle, 170f)]
    public void Constructor_SanitizesInitialPosition(float rawPosX, CharacterFsmState state, float expectedPosX)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Living, state, rawPosX, clock.Now));

        Assert.Equal(expectedPosX, fsm.PosX);
    }

    [Fact]
    public void Constructor_NullOrUndefinedInitialState_UsesSafeDefaults()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));

        var defaultFsm = new CharacterBehaviorFsm(clock, new FixedRandom(0));
        Assert.Equal(RoomId.Bedroom, defaultFsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Idle, defaultFsm.CurrentState);
        Assert.InRange(defaultFsm.PosX, CharacterBehaviorFsm.MinFloorX, CharacterBehaviorFsm.MaxFloorX);

        var invalidFsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", (RoomId)99, (CharacterFsmState)99, 120f, clock.Now));
        Assert.Equal(RoomId.Bedroom, invalidFsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Idle, invalidFsm.CurrentState);
        Assert.Equal(120f, invalidFsm.PosX);
    }

    [Theory]
    [InlineData(7, 0.1f, CharacterFsmState.Cook)]
    [InlineData(8, 0.5f, CharacterFsmState.Eat)]
    [InlineData(12, 0.1f, CharacterFsmState.Cook)]
    [InlineData(13, 0.5f, CharacterFsmState.Eat)]
    [InlineData(18, 0.1f, CharacterFsmState.Cook)]
    [InlineData(19, 0.5f, CharacterFsmState.Eat)]
    public void Update_MealHours_PreferKitchenCookAndEat(int hour, float roll, CharacterFsmState expectedState)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, hour, 15, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, roll),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        for (int i = 0; i < 80; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(RoomId.Kitchen, fsm.CurrentRoom);
        Assert.Equal(expectedState, fsm.CurrentState);
    }

    [Theory]
    [InlineData(22)]
    [InlineData(0)]
    [InlineData(5)]
    public void Update_SleepWindowBoundaries_TransitionToBedroomSleep(int hour)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, hour, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.2f),
            new CharacterState("starter", RoomId.Garden, CharacterFsmState.Idle, 160f, clock.Now));

        for (int i = 0; i < 80; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Sleep, fsm.CurrentState);
    }

    [Fact]
    public void Update_WalkState_MovesRightAtConfiguredSpeed()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.9f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Walk, 100f, clock.Now));

        for (int i = 0; i < 10; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.True(fsm.FacingRight);
        Assert.Equal(128f, fsm.PosX, precision: 2);
    }

    [Theory]
    [InlineData(12, 0.10f, RoomId.Kitchen, CharacterFsmState.Cook)]
    [InlineData(12, 0.50f, RoomId.Kitchen, CharacterFsmState.Eat)]
    [InlineData(14, 0.95f, RoomId.Bedroom, CharacterFsmState.Study)]
    [InlineData(23, 0.20f, RoomId.Bedroom, CharacterFsmState.Sleep)]
    [InlineData(14, 0.55f, RoomId.Garden, CharacterFsmState.TendGarden)]
    public void Update_AutonomousActivityTransitions_SnapToActivityAnchor(
        int hour,
        float roll,
        RoomId expectedRoom,
        CharacterFsmState expectedState)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 30, hour, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, roll),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 111f, clock.Now));

        for (int i = 0; i < 80; i++)
        {
            fsm.Update(0.1f);
        }

        ActivityPoseAnchor? anchor = ActivityAnchors.TryGetAnchor(expectedRoom, expectedState);
        Assert.NotNull(anchor);
        Assert.Equal(expectedRoom, fsm.CurrentRoom);
        Assert.Equal(expectedState, fsm.CurrentState);
        Assert.Equal(anchor.Value.PosX, fsm.PosX);
        Assert.Equal(anchor.Value.FacingRight, fsm.FacingRight);
    }

    [Fact]
    public void Constructor_ExplicitActivityInitialState_PreservesSuppliedPosX()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 142f, clock.Now));

        Assert.Equal(142f, fsm.PosX);
    }

    [Fact]
    public void CommandActivity_WalksToFurnitureAnchorFirstThenEntersActivity()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 150f, clock.Now));

        fsm.CommandActivity(RoomId.Kitchen, CharacterFsmState.Cook);
        Assert.Equal(RoomId.Kitchen, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Walk, fsm.CurrentState);
        Assert.Equal(150f, fsm.PosX);

        for (int i = 0; i < 40; i++)
        {
            fsm.Update(0.1f);
        }

        ActivityPoseAnchor? cookAnchor = ActivityAnchors.TryGetAnchor(RoomId.Kitchen, CharacterFsmState.Cook);
        Assert.NotNull(cookAnchor);
        Assert.Equal(CharacterFsmState.Cook, fsm.CurrentState);
        Assert.Equal(cookAnchor.Value.PosX, fsm.PosX);
        Assert.Equal(cookAnchor.Value.FacingRight, fsm.FacingRight);
    }

    [Fact]
    public void CommandWalkTo_AndFaceToward_BehaveAsExpected()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        fsm.FaceToward(100f);
        Assert.False(fsm.FacingRight);

        fsm.FaceToward(240f);
        Assert.True(fsm.FacingRight);

        fsm.CommandWalkTo(RoomId.Living, 220f);
        Assert.Equal(CharacterFsmState.Walk, fsm.CurrentState);

        // FaceToward must be ignored while walking.
        fsm.FaceToward(100f);
        Assert.True(fsm.FacingRight);

        for (int i = 0; i < 30; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.True(fsm.PosX >= 219f);

        ActivityPoseAnchor? sofaAnchor = ActivityAnchors.TryGetAnchor(RoomId.Living, CharacterFsmState.Eat);
        Assert.NotNull(sofaAnchor);
        Assert.Equal(112f, sofaAnchor.Value.PosX);
        Assert.False(sofaAnchor.Value.ShowFloorShadow);
    }

    [Fact]
    public void TriggerClickReaction_EntersTalkTemporarily_RestoresState_AndIgnoresFocusMode()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 120f, clock.Now));

        fsm.TriggerClickReaction();
        Assert.Equal(CharacterFsmState.Talk, fsm.CurrentState);

        // Refreshing mid-talk should keep Talk and preserve Cook as the return state.
        for (int i = 0; i < 10; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(CharacterFsmState.Talk, fsm.CurrentState);
        fsm.TriggerClickReaction();

        for (int i = 0; i < 15; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(CharacterFsmState.Talk, fsm.CurrentState);

        for (int i = 0; i < 6; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(CharacterFsmState.Cook, fsm.CurrentState);
        Assert.Equal(RoomId.Kitchen, fsm.CurrentRoom);

        fsm.SetFocusMode(true);
        fsm.TriggerClickReaction();
        Assert.Equal(CharacterFsmState.Study, fsm.CurrentState);
        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
    }

    [Fact]
    public void Update_DaytimeRoomChange_TransitionsToDifferentRoomAndClampsTarget()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new SequenceRandom([0], [0.5f, 0.7f, 0.0f]),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        for (int i = 0; i < 50; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.NotEqual(RoomId.Living, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Walk, fsm.CurrentState);
        Assert.InRange(fsm.PosX, CharacterBehaviorFsm.MinFloorX, CharacterBehaviorFsm.MaxFloorX);
    }

    [Fact]
    public void ToSnapshot_ReturnsCurrentStateWithClockTimestampAndSanitizedId()
    {
        var now = new DateTimeOffset(2026, 12, 27, 16, 45, 0, TimeSpan.FromHours(7));
        var clock = new FakeClock(now);
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0),
            new CharacterState("starter", RoomId.Garden, CharacterFsmState.TendGarden, 210f, now));

        var snapshot = fsm.ToSnapshot("  custom_cat  ");
        Assert.Equal("custom_cat", snapshot.ActiveCharacterId);
        Assert.Equal(RoomId.Garden, snapshot.CurrentRoomId);
        Assert.Equal(CharacterFsmState.TendGarden, snapshot.FsmState);
        Assert.Equal(210f, snapshot.PosX);
        Assert.Equal(now, snapshot.UpdatedAt);

        var blankIdSnapshot = fsm.ToSnapshot("   ");
        Assert.Equal("starter", blankIdSnapshot.ActiveCharacterId);
    }

    [Fact]
    public void SystemClockAndRandomSource_ReturnValidValues()
    {
        var clock = new SystemClock();
        var before = DateTimeOffset.Now;
        var current = clock.Now;
        var after = DateTimeOffset.Now;
        Assert.InRange(current, before.AddSeconds(-1), after.AddSeconds(1));

        var random = new SystemRandomSource();
        int intValue = random.NextInt(0, 4);
        float floatValue = random.NextFloat();
        Assert.InRange(intValue, 0, 3);
        Assert.InRange(floatValue, 0f, 1f);
    }

    [Theory]
    [InlineData(12, 0.10f, CharacterFsmState.Cook)]
    [InlineData(12, 0.50f, CharacterFsmState.Eat)]
    [InlineData(14, 0.95f, CharacterFsmState.Study)]
    [InlineData(23, 0.20f, CharacterFsmState.Sleep)]
    [InlineData(14, 0.55f, CharacterFsmState.TendGarden)]
    public void AutonomousActivityStarted_FiresForAutonomousTransitions_AndBubblesThroughEngine(
        int hour,
        float roll,
        CharacterFsmState expected)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 31, hour, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(
            clock,
            new FixedRandom(0, roll),
            RoomId.Living,
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 111f, clock.Now));

        var fired = new List<CharacterFsmState>();
        engine.AutonomousActivityStarted += (_, state) => fired.Add(state);

        for (int i = 0; i < 80; i++)
        {
            engine.Tick(0.1f);
        }

        Assert.Equal([expected], fired);
    }

    [Fact]
    public void AutonomousActivityStarted_DoesNotFireForCommandActivityOrFocusMode()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.1f),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 150f, clock.Now));

        var fired = new List<CharacterFsmState>();
        fsm.AutonomousActivityStarted += (_, state) => fired.Add(state);

        fsm.CommandActivity(RoomId.Kitchen, CharacterFsmState.Cook);
        for (int i = 0; i < 40; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(CharacterFsmState.Cook, fsm.CurrentState);
        Assert.Empty(fired);

        fsm.SetFocusMode(true);
        Assert.Empty(fired);
    }

    [Fact]
    public void ActivityDuration_UsesCalmerTwelveToTwentyTwoSecondPacing()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(
            clock,
            new FixedRandom(0, 0.0f),
            new CharacterState("starter", RoomId.Bedroom, CharacterFsmState.Idle, 240f, clock.Now));

        // Transition into Sleep after ~3s idle + short walk.
        for (int i = 0; i < 60; i++)
        {
            fsm.Update(0.1f);
            if (fsm.CurrentState == CharacterFsmState.Sleep)
            {
                break;
            }
        }

        Assert.Equal(CharacterFsmState.Sleep, fsm.CurrentState);

        // Must remain in Sleep for at least 11.5s (ActivityMinSeconds = 12s).
        for (int i = 0; i < 115; i++)
        {
            fsm.Update(0.1f);
        }

        Assert.Equal(CharacterFsmState.Sleep, fsm.CurrentState);
    }

    [Fact]
    public void HandleCharacterClicked_SetsLastClickWasWhileSleepingAppropriately()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(
            clock,
            new FixedRandom(0, 0.1f),
            RoomId.Bedroom,
            new CharacterState("starter", RoomId.Bedroom, CharacterFsmState.Sleep, 250f, clock.Now));

        engine.HandleCharacterClicked();
        Assert.True(engine.LastClickWasWhileSleeping);
        Assert.Equal(CharacterFsmState.Talk, engine.CharacterState);

        // Clicking an awake character sets LastClickWasWhileSleeping to false.
        var awakeEngine = new HouseStateEngine(
            clock,
            new FixedRandom(0, 0.1f),
            RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 120f, clock.Now));

        awakeEngine.HandleCharacterClicked();
        Assert.False(awakeEngine.LastClickWasWhileSleeping);
        Assert.Equal(CharacterFsmState.Talk, awakeEngine.CharacterState);

        // Clicking during FocusMode clears the sleepy flag.
        engine.SetFocusMode(true);
        engine.HandleCharacterClicked();
        Assert.False(engine.LastClickWasWhileSleeping);
    }
}
