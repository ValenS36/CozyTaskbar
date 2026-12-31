using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Simulation;

/// <summary>
/// Offline autonomous behavior state machine for the chibi resident.
/// Uses local wall-clock time to weight daily routines with zero network or AI calls.
/// </summary>
public sealed class CharacterBehaviorFsm
{
    public const float MinFloorX = 24f;
    public const float MaxFloorX = 316f;
    public const float MaxDeltaSeconds = 0.1f;

    private const string DefaultCharacterId = "starter";
    private const float DefaultPosX = 170f;
    private const float FocusPosX = 165f;
    private const float MidFloorX = (MinFloorX + MaxFloorX) * 0.5f;
    private const float MinWalkDistance = 12f;
    private const float WalkSpeedPxPerSecond = 28f;
    private const float TalkDurationSeconds = 2.0f;
    private const float PostFocusIdleSeconds = 3.0f;
    private const float IdleMinSeconds = 3.0f;
    private const float IdleMaxSeconds = 6.0f;
    private const float ActivityMinSeconds = 12.0f;
    private const float ActivityMaxSeconds = 22.0f;
    private const float WalkMinSeconds = 6.0f;
    private const float WalkMaxSeconds = 10.0f;

    private static readonly RoomId[] AllRooms =
    [
        RoomId.Kitchen,
        RoomId.Living,
        RoomId.Bedroom,
        RoomId.Garden
    ];

    private readonly IClock _clock;
    private readonly IRandomSource _random;

    private float _targetX;
    private float _stateTimer;
    private CharacterFsmState? _preTalkState;
    private float _preTalkTimer;
    private CharacterFsmState? _pendingActivityState;
    private ActivityPoseAnchor? _pendingActivityAnchor;
    private bool _pendingActivityIsAutonomous;
    private bool _stopIdleOnArrival;
    private bool _avoidStudyOnNextTransition;

    public CharacterBehaviorFsm(IClock clock, IRandomSource random, CharacterState? initialState = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _random = random ?? throw new ArgumentNullException(nameof(random));

        if (initialState is null)
        {
            CurrentRoom = RoomId.Bedroom;
            CurrentState = CharacterFsmState.Idle;
            PosX = DefaultPosX;
        }
        else
        {
            CurrentRoom = Enum.IsDefined(initialState.CurrentRoomId)
                ? initialState.CurrentRoomId
                : RoomId.Bedroom;
            CurrentState = Enum.IsDefined(initialState.FsmState)
                ? initialState.FsmState
                : CharacterFsmState.Idle;
            PosX = float.IsFinite(initialState.PosX)
                ? Math.Clamp(initialState.PosX, MinFloorX, MaxFloorX)
                : DefaultPosX;
        }

        FacingRight = true;

        if (CurrentState == CharacterFsmState.Walk)
        {
            BeginWalk();
        }
        else if (CurrentState == CharacterFsmState.Talk)
        {
            _preTalkState = CharacterFsmState.Idle;
            _preTalkTimer = PostFocusIdleSeconds;
            _targetX = PosX;
            _stateTimer = TalkDurationSeconds;
        }
        else
        {
            _targetX = PosX;
            _stateTimer = NextDuration(IdleMinSeconds, IdleMaxSeconds);
        }
    }

    public event EventHandler<CharacterFsmState>? AutonomousActivityStarted;

    public RoomId CurrentRoom { get; private set; }
    public CharacterFsmState CurrentState { get; private set; }
    public float PosX { get; private set; }
    public bool FacingRight { get; private set; }
    public bool IsFocusMode { get; private set; }
    public bool LastClickWasWhileSleeping { get; private set; }

    public void Update(float deltaSeconds)
    {
        float dt = float.IsFinite(deltaSeconds)
            ? Math.Clamp(deltaSeconds, 0f, MaxDeltaSeconds)
            : 0f;
        if (dt <= 0f || IsFocusMode)
        {
            return;
        }

        if (CurrentState == CharacterFsmState.Walk)
        {
            if (UpdateWalk(dt))
            {
                return;
            }

            _stateTimer -= dt;
            if (_stateTimer <= 0f)
            {
                TransitionToNextState();
            }

            return;
        }

        _stateTimer -= dt;
        if (_stateTimer > 0f)
        {
            return;
        }

        if (CurrentState == CharacterFsmState.Talk)
        {
            CurrentState = _preTalkState ?? CharacterFsmState.Idle;
            _stateTimer = Math.Max(_preTalkTimer, 1.0f);
            _preTalkState = null;
            _preTalkTimer = 0f;
            return;
        }

        TransitionToNextState();
    }

    public void SetFocusMode(bool active)
    {
        if (active)
        {
            IsFocusMode = true;
            CurrentRoom = RoomId.Bedroom;
            CurrentState = CharacterFsmState.Study;
            PosX = FocusPosX;
            FacingRight = true;
            _targetX = FocusPosX;
            _stateTimer = 0f;
            _preTalkState = null;
            _preTalkTimer = 0f;
            _pendingActivityState = null;
            _pendingActivityAnchor = null;
            _pendingActivityIsAutonomous = false;
            _stopIdleOnArrival = false;
            _avoidStudyOnNextTransition = false;
            return;
        }

        if (!IsFocusMode)
        {
            return;
        }

        IsFocusMode = false;
        CurrentState = CharacterFsmState.Idle;
        _targetX = PosX;
        _stateTimer = PostFocusIdleSeconds;
        _preTalkState = null;
        _preTalkTimer = 0f;
        // Guarantee the first autonomous transition after exiting focus picks a non-Study action.
        _avoidStudyOnNextTransition = true;
    }

    public void TriggerClickReaction()
    {
        if (IsFocusMode)
        {
            LastClickWasWhileSleeping = false;
            return;
        }

        if (CurrentState != CharacterFsmState.Talk)
        {
            LastClickWasWhileSleeping = CurrentState == CharacterFsmState.Sleep;
            _preTalkState = CurrentState;
            _preTalkTimer = _stateTimer;
            CurrentState = CharacterFsmState.Talk;
        }

        _stateTimer = TalkDurationSeconds;
    }

    public void CommandActivity(RoomId room, CharacterFsmState activity)
    {
        if (IsFocusMode || !Enum.IsDefined(room) || !Enum.IsDefined(activity))
        {
            return;
        }

        _preTalkState = null;
        _preTalkTimer = 0f;
        _pendingActivityState = null;
        _pendingActivityAnchor = null;
        _pendingActivityIsAutonomous = false;
        _stopIdleOnArrival = false;

        ActivityPoseAnchor? anchor = ActivityAnchors.TryGetAnchor(room, activity);
        if (anchor is { } target)
        {
            if (CurrentRoom != room)
            {
                CurrentRoom = room;
                float spawnOffset = target.PosX > MidFloorX ? -36f : 36f;
                PosX = Math.Clamp(target.PosX + spawnOffset, MinFloorX, MaxFloorX);
            }

            if (Math.Abs(PosX - target.PosX) > 2f)
            {
                CurrentState = CharacterFsmState.Walk;
                _targetX = target.PosX;
                FacingRight = _targetX >= PosX;
                _pendingActivityState = activity;
                _pendingActivityAnchor = target;
                _stateTimer = Math.Max(WalkMinSeconds, Math.Abs(_targetX - PosX) / WalkSpeedPxPerSecond + 1f);
            }
            else
            {
                CurrentState = activity;
                PosX = target.PosX;
                FacingRight = target.FacingRight;
                _targetX = target.PosX;
                _stateTimer = NextDuration(ActivityMinSeconds, ActivityMaxSeconds);
            }

            return;
        }

        CurrentRoom = room;
        CurrentState = activity;
        _targetX = PosX;
        _stateTimer = activity == CharacterFsmState.Talk
            ? TalkDurationSeconds
            : NextDuration(IdleMinSeconds, IdleMaxSeconds);
    }

    public void CommandWalkTo(RoomId room, float targetX)
    {
        if (IsFocusMode || !Enum.IsDefined(room) || !float.IsFinite(targetX))
        {
            return;
        }

        float clampedTarget = Math.Clamp(targetX, MinFloorX, MaxFloorX);
        _preTalkState = null;
        _preTalkTimer = 0f;
        _pendingActivityState = null;
        _pendingActivityAnchor = null;
        _pendingActivityIsAutonomous = false;

        if (CurrentRoom != room)
        {
            CurrentRoom = room;
        }

        if (Math.Abs(PosX - clampedTarget) > 2f)
        {
            CurrentState = CharacterFsmState.Walk;
            _targetX = clampedTarget;
            FacingRight = _targetX >= PosX;
            _stopIdleOnArrival = true;
            _stateTimer = Math.Max(WalkMinSeconds, Math.Abs(_targetX - PosX) / WalkSpeedPxPerSecond + 1f);
        }
        else
        {
            CurrentState = CharacterFsmState.Idle;
            PosX = clampedTarget;
            _targetX = clampedTarget;
            _stopIdleOnArrival = false;
            _stateTimer = NextDuration(IdleMinSeconds, IdleMaxSeconds);
        }
    }

    public void FaceToward(float targetX)
    {
        if (IsFocusMode || CurrentState != CharacterFsmState.Idle || !float.IsFinite(targetX))
        {
            return;
        }

        if (Math.Abs(targetX - PosX) >= 4f)
        {
            FacingRight = targetX > PosX;
        }
    }

    public CharacterState ToSnapshot(string activeCharacterId)
    {
        string sanitizedId = string.IsNullOrWhiteSpace(activeCharacterId)
            ? DefaultCharacterId
            : activeCharacterId.Trim();

        return new CharacterState(
            sanitizedId,
            CurrentRoom,
            CurrentState,
            Math.Clamp(PosX, MinFloorX, MaxFloorX),
            _clock.Now);
    }

    private bool UpdateWalk(float dt)
    {
        float diff = _targetX - PosX;
        float distance = Math.Abs(diff);
        float maxStep = WalkSpeedPxPerSecond * dt;

        if (distance <= maxStep)
        {
            PosX = Math.Clamp(_targetX, MinFloorX, MaxFloorX);
            if (_pendingActivityState is { } pendingState && _pendingActivityAnchor is { } pendingAnchor)
            {
                bool isAutonomous = _pendingActivityIsAutonomous;
                _pendingActivityState = null;
                _pendingActivityAnchor = null;
                _pendingActivityIsAutonomous = false;
                _stopIdleOnArrival = false;
                CurrentState = pendingState;
                PosX = pendingAnchor.PosX;
                FacingRight = pendingAnchor.FacingRight;
                _targetX = pendingAnchor.PosX;
                _stateTimer = NextDuration(ActivityMinSeconds, ActivityMaxSeconds);
                if (isAutonomous)
                {
                    RaiseAutonomousActivityStartedIfEligible(pendingState);
                }

                return true;
            }

            if (_stopIdleOnArrival)
            {
                _stopIdleOnArrival = false;
                CurrentState = CharacterFsmState.Idle;
                _targetX = PosX;
                _stateTimer = NextDuration(IdleMinSeconds, IdleMaxSeconds);
                return true;
            }

            TransitionToNextState();
            return true;
        }

        FacingRight = diff > 0f;
        PosX = Math.Clamp(PosX + Math.Sign(diff) * maxStep, MinFloorX, MaxFloorX);
        return false;
    }

    private void BeginWalk()
    {
        _targetX = PickTargetX();
        FacingRight = _targetX >= PosX;
        _stateTimer = NextDuration(WalkMinSeconds, WalkMaxSeconds);
    }

    private void TransitionToNextState()
    {
        int hour = _clock.Now.Hour;
        float roll = NextUnitFloat();
        bool avoidStudy = _avoidStudyOnNextTransition;
        _avoidStudyOnNextTransition = false;

        (RoomId nextRoom, CharacterFsmState nextState) = SelectNextActivity(hour, roll, avoidStudy);
        RoomId previousRoom = CurrentRoom;
        CurrentRoom = nextRoom;
        _pendingActivityState = null;
        _pendingActivityAnchor = null;
        _pendingActivityIsAutonomous = false;
        _stopIdleOnArrival = false;

        if (nextState == CharacterFsmState.Walk)
        {
            CurrentState = CharacterFsmState.Walk;
            BeginWalk();
        }
        else if (nextState == CharacterFsmState.Idle)
        {
            CurrentState = CharacterFsmState.Idle;
            _targetX = PosX;
            _stateTimer = NextDuration(IdleMinSeconds, IdleMaxSeconds);
        }
        else
        {
            ActivityPoseAnchor? anchor = ActivityAnchors.TryGetAnchor(nextRoom, nextState);
            if (anchor is { } target)
            {
                if (nextRoom != previousRoom)
                {
                    float entryOffset = target.PosX > MidFloorX ? -32f : 32f;
                    PosX = Math.Clamp(target.PosX + entryOffset, MinFloorX, MaxFloorX);
                }

                if (Math.Abs(PosX - target.PosX) > 2f)
                {
                    CurrentState = CharacterFsmState.Walk;
                    _targetX = target.PosX;
                    FacingRight = _targetX >= PosX;
                    _pendingActivityState = nextState;
                    _pendingActivityAnchor = target;
                    _pendingActivityIsAutonomous = true;
                    _stateTimer = Math.Max(WalkMinSeconds, Math.Abs(_targetX - PosX) / WalkSpeedPxPerSecond + 1f);
                }
                else
                {
                    CurrentState = nextState;
                    PosX = target.PosX;
                    FacingRight = target.FacingRight;
                    _targetX = target.PosX;
                    _stateTimer = NextDuration(ActivityMinSeconds, ActivityMaxSeconds);
                    RaiseAutonomousActivityStartedIfEligible(nextState);
                }
            }
            else
            {
                CurrentState = nextState;
                _targetX = PosX;
                _stateTimer = NextDuration(ActivityMinSeconds, ActivityMaxSeconds);
                RaiseAutonomousActivityStartedIfEligible(nextState);
            }
        }
    }

    private void RaiseAutonomousActivityStartedIfEligible(CharacterFsmState state)
    {
        if (state is CharacterFsmState.Cook
            or CharacterFsmState.Eat
            or CharacterFsmState.Study
            or CharacterFsmState.Sleep
            or CharacterFsmState.TendGarden)
        {
            AutonomousActivityStarted?.Invoke(this, state);
        }
    }

    private (RoomId Room, CharacterFsmState State) SelectNextActivity(int hour, float roll, bool avoidStudy)
    {
        if (hour >= 22 || hour <= 5)
        {
            if (roll < 0.80f)
            {
                return (RoomId.Bedroom, CharacterFsmState.Sleep);
            }

            if (roll < 0.90f)
            {
                return (RoomId.Living, CharacterFsmState.Idle);
            }

            return (RoomId.Bedroom, CharacterFsmState.Walk);
        }

        if (hour is 7 or 8 or 12 or 13 or 18 or 19)
        {
            if (roll < 0.40f)
            {
                return (RoomId.Kitchen, CharacterFsmState.Cook);
            }

            if (roll < 0.65f)
            {
                return (RoomId.Kitchen, CharacterFsmState.Eat);
            }

            if (roll < 0.80f)
            {
                return (CurrentRoom, CharacterFsmState.Walk);
            }

            if (roll < 0.90f)
            {
                return (CurrentRoom, CharacterFsmState.Idle);
            }

            return (RoomId.Garden, CharacterFsmState.TendGarden);
        }

        if (roll < 0.30f)
        {
            return (CurrentRoom, CharacterFsmState.Walk);
        }

        if (roll < 0.50f)
        {
            return (CurrentRoom, CharacterFsmState.Idle);
        }

        if (roll < 0.65f)
        {
            return (RoomId.Garden, CharacterFsmState.TendGarden);
        }

        if (roll < 0.80f)
        {
            return (PickDifferentRoom(), CharacterFsmState.Walk);
        }

        return avoidStudy
            ? (PickDifferentRoom(), CharacterFsmState.Walk)
            : (RoomId.Bedroom, CharacterFsmState.Study);
    }

    private RoomId PickDifferentRoom()
    {
        int currentIndex = Array.IndexOf(AllRooms, CurrentRoom);
        if (currentIndex < 0)
        {
            currentIndex = 0;
        }

        int offset = 1 + Math.Clamp(_random.NextInt(0, AllRooms.Length - 1), 0, AllRooms.Length - 2);
        return AllRooms[(currentIndex + offset) % AllRooms.Length];
    }

    private float PickTargetX()
    {
        float candidate = MinFloorX + NextUnitFloat() * (MaxFloorX - MinFloorX);
        if (Math.Abs(candidate - PosX) < MinWalkDistance)
        {
            candidate = PosX < MidFloorX ? MaxFloorX : MinFloorX;
        }

        return Math.Clamp(candidate, MinFloorX, MaxFloorX);
    }

    private float NextDuration(float minSeconds, float maxSeconds) =>
        minSeconds + NextUnitFloat() * (maxSeconds - minSeconds);

    private float NextUnitFloat()
    {
        float value = _random.NextFloat();
        return float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0.5f;
    }
}
