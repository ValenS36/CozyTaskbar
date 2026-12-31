using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;

namespace CozyHouse.Core.Productivity;

/// <summary>
/// Describes a built-in study timer preset.
/// </summary>
public sealed record StudyPreset(
    StudyTechnique Technique,
    string DisplayName,
    int FocusMinutes,
    int BreakMinutes,
    bool IsCountUp);

/// <summary>
/// Wall-clock study timer that survives tray hiding and PC sleep/wake without losing elapsed time.
/// </summary>
public sealed class StudyTimerService(
    IClock clock,
    StudySessionRepository sessionRepository,
    CoinLedgerRepository coinLedger,
    Action<bool> setCharacterFocusMode)
{
    private static readonly IReadOnlyList<StudyPreset> PresetList = Array.AsReadOnly<StudyPreset>(
    [
        new(StudyTechnique.Pomodoro, "Pomodoro", 25, 5, false),
        new(StudyTechnique.Rule5217, "52/17", 52, 17, false),
        new(StudyTechnique.DeepWork, "Deep Work", 50, 10, false),
        new(StudyTechnique.Flowtime, "Flowtime", 0, 0, true)
    ]);

    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly StudySessionRepository _sessionRepository = sessionRepository ?? throw new ArgumentNullException(nameof(sessionRepository));
    private readonly CoinLedgerRepository _coinLedger = coinLedger ?? throw new ArgumentNullException(nameof(coinLedger));
    private readonly Action<bool> _setCharacterFocusMode = setCharacterFocusMode ?? throw new ArgumentNullException(nameof(setCharacterFocusMode));

    private StudyPreset _preset = PresetList[0];
    private StudyTechnique _technique = StudyTechnique.Pomodoro;
    private StudyPhase _phase = StudyPhase.Idle;
    private DateTimeOffset _startedAt;
    private DateTimeOffset? _segmentStartUtc;
    private TimeSpan _accumulatedBeforePause = TimeSpan.Zero;
    private TimeSpan _lastCompletedElapsed = TimeSpan.Zero;
    private bool _lastCompletedWasBreak;
    private int _plannedFocusMinutes = PresetList[0].FocusMinutes;
    private int _plannedBreakMinutes = PresetList[0].BreakMinutes;

    public static IReadOnlyList<StudyPreset> Presets => PresetList;

    public event EventHandler<StudyTechnique>? FocusStarted;

    public event EventHandler<StudySessionRecord>? FocusCompleted;

    public event EventHandler? BreakCompleted;

    public static int CalculateFocusCoins(int actualFocusMinutes) =>
        Math.Max(0, actualFocusMinutes) / 5;

    public static int CalculateFlowtimeBreakMinutes(int actualFocusMinutes) =>
        Math.Max(1, Math.Max(0, actualFocusMinutes) / 5);

    public void StartFocus(StudyTechnique technique) =>
        BeginFocus(GetPreset(technique));

    public void StartCustomFocus(int focusMinutes, int breakMinutes)
    {
        int clampedFocus = Math.Clamp(focusMinutes, 1, 180);
        int clampedBreak = Math.Clamp(breakMinutes, 1, 60);
        BeginFocus(new StudyPreset(StudyTechnique.Pomodoro, "Custom", clampedFocus, clampedBreak, false));
    }

    private void BeginFocus(StudyPreset preset)
    {
        DateTimeOffset now = _clock.Now;

        _preset = preset;
        _technique = preset.Technique;
        _plannedFocusMinutes = preset.FocusMinutes;
        _plannedBreakMinutes = preset.BreakMinutes;
        _startedAt = now;
        _segmentStartUtc = now.ToUniversalTime();
        _accumulatedBeforePause = TimeSpan.Zero;
        _lastCompletedElapsed = TimeSpan.Zero;
        _lastCompletedWasBreak = false;
        _phase = StudyPhase.Focus;

        _setCharacterFocusMode(true);
        FocusStarted?.Invoke(this, _technique);
    }

    public void Pause()
    {
        if (_phase != StudyPhase.Focus)
        {
            return;
        }

        _accumulatedBeforePause += SafeDelta(_clock.Now.ToUniversalTime(), _segmentStartUtc);
        _segmentStartUtc = null;
        _phase = StudyPhase.Paused;
    }

    public void Resume()
    {
        if (_phase != StudyPhase.Paused)
        {
            return;
        }

        _segmentStartUtc = _clock.Now.ToUniversalTime();
        _phase = StudyPhase.Focus;
    }

    public void StartBreak(int? overrideMinutes = null)
    {
        bool wasInFocusOrPaused = _phase is StudyPhase.Focus or StudyPhase.Paused;
        bool focusModeAlreadyCleared = false;
        DateTimeOffset now = _clock.Now;

        if (wasInFocusOrPaused)
        {
            TimeSpan elapsed = _phase == StudyPhase.Focus
                ? _accumulatedBeforePause + SafeDelta(now.ToUniversalTime(), _segmentStartUtc)
                : _accumulatedBeforePause;

            if (elapsed >= TimeSpan.FromMinutes(1))
            {
                CompleteAndPersistFocus(now, elapsed);
                focusModeAlreadyCleared = true;
            }
        }

        int breakMinutes = overrideMinutes.HasValue
            ? Math.Max(1, overrideMinutes.Value)
            : _plannedBreakMinutes > 0
                ? _plannedBreakMinutes
                : _preset.IsCountUp
                    ? CalculateFlowtimeBreakMinutes(0)
                    : Math.Max(1, _preset.BreakMinutes);

        _plannedBreakMinutes = breakMinutes;
        _segmentStartUtc = now.ToUniversalTime();
        _accumulatedBeforePause = TimeSpan.Zero;
        _lastCompletedElapsed = TimeSpan.Zero;
        _lastCompletedWasBreak = false;
        _phase = StudyPhase.Break;

        if (wasInFocusOrPaused && !focusModeAlreadyCleared)
        {
            _setCharacterFocusMode(false);
        }
    }

    public StudySessionRecord? StopAndSaveFocus()
    {
        if (_phase is not (StudyPhase.Focus or StudyPhase.Paused))
        {
            return null;
        }

        DateTimeOffset now = _clock.Now;
        TimeSpan elapsed = _phase == StudyPhase.Focus
            ? _accumulatedBeforePause + SafeDelta(now.ToUniversalTime(), _segmentStartUtc)
            : _accumulatedBeforePause;

        return CompleteAndPersistFocus(now, elapsed);
    }

    public StudyTimerSnapshot Tick()
    {
        DateTimeOffset now = _clock.Now;
        DateTimeOffset nowUtc = now.ToUniversalTime();

        if (_phase == StudyPhase.Focus && !_preset.IsCountUp)
        {
            TimeSpan elapsed = _accumulatedBeforePause + SafeDelta(nowUtc, _segmentStartUtc);
            TimeSpan plannedDuration = TimeSpan.FromMinutes(_plannedFocusMinutes);
            if (elapsed >= plannedDuration)
            {
                CompleteAndPersistFocus(now, elapsed);
                return BuildSnapshot(nowUtc);
            }
        }
        else if (_phase == StudyPhase.Break)
        {
            TimeSpan elapsed = _accumulatedBeforePause + SafeDelta(nowUtc, _segmentStartUtc);
            TimeSpan plannedBreak = TimeSpan.FromMinutes(_plannedBreakMinutes);
            if (elapsed >= plannedBreak)
            {
                _phase = StudyPhase.Completed;
                _segmentStartUtc = null;
                _accumulatedBeforePause = TimeSpan.Zero;
                _lastCompletedElapsed = plannedBreak;
                _lastCompletedWasBreak = true;
                BreakCompleted?.Invoke(this, EventArgs.Empty);
                return BuildSnapshot(nowUtc);
            }
        }

        return BuildSnapshot(nowUtc);
    }

    public StudyTimerSnapshot GetSnapshot() =>
        BuildSnapshot(_clock.Now.ToUniversalTime());

    private StudySessionRecord CompleteAndPersistFocus(DateTimeOffset now, TimeSpan elapsed)
    {
        TimeSpan clampedElapsed = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
        if (!_preset.IsCountUp)
        {
            TimeSpan plannedDuration = TimeSpan.FromMinutes(_plannedFocusMinutes);
            if (clampedElapsed > plannedDuration)
            {
                clampedElapsed = plannedDuration;
            }
        }

        int actualMinutes = (int)Math.Clamp(clampedElapsed.Ticks / TimeSpan.TicksPerMinute, 0L, int.MaxValue);
        int coinsEarned = CalculateFocusCoins(actualMinutes);

        if (_preset.IsCountUp)
        {
            _plannedBreakMinutes = CalculateFlowtimeBreakMinutes(actualMinutes);
        }

        var record = new StudySessionRecord(
            Id: Guid.NewGuid().ToString("N"),
            Technique: _technique,
            PlannedMinutes: _plannedFocusMinutes,
            ActualMinutes: actualMinutes,
            CoinsEarned: coinsEarned,
            StartedAt: _startedAt,
            EndedAt: now);

        using (var connection = _sessionRepository.Database.OpenConnection())
        using (var transaction = connection.BeginTransaction(deferred: false))
        {
            _sessionRepository.Insert(connection, transaction, record);
            if (coinsEarned > 0)
            {
                _coinLedger.AddEntry(
                    connection,
                    transaction,
                    coinsEarned,
                    CoinLedgerRepository.ReasonStudyBonus,
                    record.Id,
                    now);
            }

            transaction.Commit();
        }

        _phase = StudyPhase.Completed;
        _segmentStartUtc = null;
        _accumulatedBeforePause = TimeSpan.Zero;
        _lastCompletedElapsed = clampedElapsed;
        _lastCompletedWasBreak = false;

        _setCharacterFocusMode(false);
        FocusCompleted?.Invoke(this, record);
        return record;
    }

    private StudyTimerSnapshot BuildSnapshot(DateTimeOffset nowUtc)
    {
        return _phase switch
        {
            StudyPhase.Idle => new StudyTimerSnapshot(
                _technique,
                StudyPhase.Idle,
                TimeSpan.Zero,
                _preset.IsCountUp ? TimeSpan.Zero : TimeSpan.FromMinutes(_plannedFocusMinutes),
                _plannedFocusMinutes,
                _plannedBreakMinutes,
                _preset.IsCountUp),

            StudyPhase.Focus => BuildFocusSnapshot(
                _accumulatedBeforePause + SafeDelta(nowUtc, _segmentStartUtc)),

            StudyPhase.Paused => BuildFocusSnapshot(_accumulatedBeforePause),

            StudyPhase.Break => BuildBreakSnapshot(
                _accumulatedBeforePause + SafeDelta(nowUtc, _segmentStartUtc)),

            StudyPhase.Completed => new StudyTimerSnapshot(
                _technique,
                StudyPhase.Completed,
                _lastCompletedElapsed,
                TimeSpan.Zero,
                _plannedFocusMinutes,
                _plannedBreakMinutes,
                !_lastCompletedWasBreak && _preset.IsCountUp),

            _ => new StudyTimerSnapshot(
                _technique,
                _phase,
                TimeSpan.Zero,
                TimeSpan.Zero,
                _plannedFocusMinutes,
                _plannedBreakMinutes,
                _preset.IsCountUp)
        };
    }

    private StudyTimerSnapshot BuildFocusSnapshot(TimeSpan elapsed)
    {
        TimeSpan clampedElapsed = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
        TimeSpan remaining = _preset.IsCountUp
            ? TimeSpan.Zero
            : MaxZero(TimeSpan.FromMinutes(_plannedFocusMinutes) - clampedElapsed);

        return new StudyTimerSnapshot(
            _technique,
            _phase,
            clampedElapsed,
            remaining,
            _plannedFocusMinutes,
            _plannedBreakMinutes,
            _preset.IsCountUp);
    }

    private StudyTimerSnapshot BuildBreakSnapshot(TimeSpan elapsed)
    {
        TimeSpan clampedElapsed = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
        TimeSpan remaining = MaxZero(TimeSpan.FromMinutes(_plannedBreakMinutes) - clampedElapsed);

        return new StudyTimerSnapshot(
            _technique,
            StudyPhase.Break,
            clampedElapsed,
            remaining,
            _plannedFocusMinutes,
            _plannedBreakMinutes,
            IsCountUp: false);
    }

    private static StudyPreset GetPreset(StudyTechnique technique)
    {
        for (int i = 0; i < PresetList.Count; i++)
        {
            if (PresetList[i].Technique == technique)
            {
                return PresetList[i];
            }
        }

        throw new ArgumentOutOfRangeException(nameof(technique), technique, "Unknown study technique.");
    }

    private static TimeSpan SafeDelta(DateTimeOffset nowUtc, DateTimeOffset? segmentStartUtc)
    {
        if (!segmentStartUtc.HasValue)
        {
            return TimeSpan.Zero;
        }

        TimeSpan delta = nowUtc - segmentStartUtc.Value;
        return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
    }

    private static TimeSpan MaxZero(TimeSpan value) =>
        value > TimeSpan.Zero ? value : TimeSpan.Zero;
}
