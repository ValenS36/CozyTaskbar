using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Simulation;

/// <summary>
/// Computes subtle procedural breathing, walk tilt, squash-and-stretch impulses,
/// and lightweight pixel particles for the chibi resident.
/// </summary>
public sealed class ProceduralAnimator
{
    public const float MaxDeltaSeconds = 0.1f;
    public const float MaxOffsetYPx = 1.5f;
    public const float MaxWalkTiltDegrees = 3.5f;
    public const float MinScale = 0.85f;
    public const float MaxScale = 1.15f;
    public const int MaxActiveParticles = 8;

    private const float TwoPi = MathF.PI * 2f;
    private const float BreathingFrequency = 2.2f;
    private const float BreathingAmplitudePx = 1.0f;
    private const float WalkTiltFrequency = 8.0f;
    private const float WalkTiltAmplitudeDegrees = 3.0f;
    private const float SquashImpulseStrength = 0.14f;
    private const float TransitionSquashStrength = 0.05f;
    private const float LandingSquashStrength = 0.07f;
    private const float SeatHopDurationSeconds = 0.18f;
    private const float BedHopDurationSeconds = 0.26f;
    private const float SquashDecayRate = 10.0f;

    private readonly ActiveParticle[] _particles = new ActiveParticle[MaxActiveParticles];

    private int _activeParticleCount;
    private float _breathPhase;
    private float _walkPhase;
    private float _squashAmount;
    private float _emitCooldown;
    private uint _emitSequence;
    private CharacterFsmState? _lastEmittingState;
    private CharacterFsmState _lastState;
    private bool _initialized;
    private float _currentAnchorOffsetY;
    private float _hopStartOffsetY;
    private float _hopTargetOffsetY;
    private float _hopArcHeight;
    private float _hopElapsed;
    private float _hopDuration;

    public float VisualAnchorOffsetY { get; private set; }

    public void TriggerSquashImpulse()
    {
        _squashAmount = SquashImpulseStrength;
    }

    public void TriggerCelebration(bool facingRight)
    {
        TriggerSquashImpulse();
        float direction = facingRight ? 1f : -1f;
        for (int i = 0; i < 3 && _activeParticleCount < MaxActiveParticles; i++)
        {
            ParticleKind kind = i == 1 ? ParticleKind.Heart : ParticleKind.Sparkle;
            float spreadX = (i - 1) * 9f;
            _particles[_activeParticleCount++] = new ActiveParticle
            {
                Kind = kind,
                OffsetX = spreadX + (2f * direction),
                OffsetY = -62f - (i == 1 ? 4f : 0f),
                VelocityX = (i - 1) * 5f,
                VelocityY = -12f - (i % 2) * 3f,
                Age = 0f,
                Lifetime = 1.15f
            };
        }
    }

    public ProceduralPose Update(
        float deltaSeconds,
        CharacterFsmState state,
        bool facingRight,
        float targetAnchorOffsetY = 0f)
    {
        float safeTargetOffsetY = float.IsFinite(targetAnchorOffsetY) ? targetAnchorOffsetY : 0f;
        if (!_initialized)
        {
            _initialized = true;
            _lastState = state;
            _currentAnchorOffsetY = safeTargetOffsetY;
            _hopStartOffsetY = safeTargetOffsetY;
            _hopTargetOffsetY = safeTargetOffsetY;
            _hopDuration = 0f;
            _hopElapsed = 0f;
            VisualAnchorOffsetY = safeTargetOffsetY;
        }

        float dt = float.IsFinite(deltaSeconds)
            ? Math.Clamp(deltaSeconds, 0f, MaxDeltaSeconds)
            : 0f;

        if (dt > 0f)
        {
            if (MathF.Abs(safeTargetOffsetY - _hopTargetOffsetY) > 0.5f)
            {
                _hopStartOffsetY = _currentAnchorOffsetY;
                _hopTargetOffsetY = safeTargetOffsetY;
                _hopArcHeight = -6f;
                _hopElapsed = 0f;
                _hopDuration = BedHopDurationSeconds;
            }
            else if (_lastState != state)
            {
                if (_lastState == CharacterFsmState.Walk &&
                    state is CharacterFsmState.Eat or CharacterFsmState.Study &&
                    MathF.Abs(safeTargetOffsetY) < 0.5f)
                {
                    _hopStartOffsetY = _currentAnchorOffsetY;
                    _hopTargetOffsetY = safeTargetOffsetY;
                    _hopArcHeight = -3f;
                    _hopElapsed = 0f;
                    _hopDuration = SeatHopDurationSeconds;
                }

                if (_squashAmount < TransitionSquashStrength)
                {
                    _squashAmount = TransitionSquashStrength;
                }
            }

            _lastState = state;

            if (_hopDuration > 0f)
            {
                _hopElapsed += dt;
                float t = Math.Clamp(_hopElapsed / _hopDuration, 0f, 1f);
                float smooth = t * t * (3f - (2f * t));
                float arc = _hopArcHeight * 4f * t * (1f - t);
                _currentAnchorOffsetY = _hopStartOffsetY + ((_hopTargetOffsetY - _hopStartOffsetY) * smooth);
                VisualAnchorOffsetY = _currentAnchorOffsetY + arc;

                if (t >= 1f)
                {
                    _hopDuration = 0f;
                    _currentAnchorOffsetY = _hopTargetOffsetY;
                    VisualAnchorOffsetY = _hopTargetOffsetY;
                    if (_squashAmount < LandingSquashStrength)
                    {
                        _squashAmount = LandingSquashStrength;
                    }
                }
            }
            else
            {
                _currentAnchorOffsetY = safeTargetOffsetY;
                VisualAnchorOffsetY = safeTargetOffsetY;
            }

            _breathPhase = (_breathPhase + dt * BreathingFrequency) % TwoPi;

            if (state == CharacterFsmState.Walk)
            {
                _walkPhase = (_walkPhase + dt * WalkTiltFrequency) % TwoPi;
            }
            else
            {
                _walkPhase = 0f;
            }

            if (_squashAmount > 0f)
            {
                _squashAmount *= MathF.Exp(-SquashDecayRate * dt);
                if (_squashAmount < 1e-4f)
                {
                    _squashAmount = 0f;
                }
            }

            UpdateParticles(dt, state, facingRight);
        }

        float offsetY = Math.Clamp(MathF.Sin(_breathPhase) * BreathingAmplitudePx, -MaxOffsetYPx, MaxOffsetYPx);
        float tiltDegrees = state == CharacterFsmState.Walk
            ? Math.Clamp(MathF.Sin(_walkPhase) * WalkTiltAmplitudeDegrees, -MaxWalkTiltDegrees, MaxWalkTiltDegrees)
            : 0f;
        float scaleX = Math.Clamp(1f + _squashAmount, MinScale, MaxScale);
        float scaleY = Math.Clamp(1f - _squashAmount, MinScale, MaxScale);

        return new ProceduralPose(
            offsetY,
            tiltDegrees,
            scaleX,
            scaleY,
            facingRight,
            CreateParticleSnapshotArray());
    }

    private void UpdateParticles(float dt, CharacterFsmState state, bool facingRight)
    {
        int writeIndex = 0;
        for (int i = 0; i < _activeParticleCount; i++)
        {
            ActiveParticle particle = _particles[i];
            particle.Age += dt;
            if (particle.Age >= particle.Lifetime)
            {
                continue;
            }

            particle.OffsetX += particle.VelocityX * dt;
            particle.OffsetY += particle.VelocityY * dt;
            _particles[writeIndex++] = particle;
        }

        _activeParticleCount = writeIndex;

        if (!TryGetParticleProfile(state, out ParticleProfile profile))
        {
            _lastEmittingState = null;
            _emitCooldown = 0f;
            return;
        }

        if (_lastEmittingState != state)
        {
            _lastEmittingState = state;
            _emitCooldown = 0f;
        }
        else
        {
            _emitCooldown -= dt;
        }

        if (_emitCooldown <= 0f && _activeParticleCount < MaxActiveParticles)
        {
            SpawnParticle(profile, facingRight);
            _emitCooldown = profile.SpawnInterval;
        }
    }

    private void SpawnParticle(ParticleProfile profile, bool facingRight)
    {
        // Deterministic slight lateral spread without allocating a Random instance.
        float spread = ((_emitSequence++ % 3) - 1) * 3f;
        float direction = facingRight ? 1f : -1f;

        _particles[_activeParticleCount++] = new ActiveParticle
        {
            Kind = profile.Kind,
            OffsetX = profile.StartOffsetX * direction + spread,
            OffsetY = profile.StartOffsetY,
            VelocityX = profile.VelocityX * direction,
            VelocityY = profile.VelocityY,
            Age = 0f,
            Lifetime = profile.Lifetime
        };
    }

    private IReadOnlyList<ParticleSnapshot> CreateParticleSnapshotArray()
    {
        if (_activeParticleCount == 0)
        {
            return Array.Empty<ParticleSnapshot>();
        }

        var snapshots = new ParticleSnapshot[_activeParticleCount];
        for (int i = 0; i < _activeParticleCount; i++)
        {
            ActiveParticle particle = _particles[i];
            float lifeRatio = Math.Clamp(1f - (particle.Age / particle.Lifetime), 0f, 1f);
            snapshots[i] = new ParticleSnapshot(
                particle.Kind,
                particle.OffsetX,
                particle.OffsetY,
                lifeRatio);
        }

        return snapshots;
    }

    private static bool TryGetParticleProfile(CharacterFsmState state, out ParticleProfile profile)
    {
        switch (state)
        {
            case CharacterFsmState.Sleep:
                profile = new ParticleProfile(ParticleKind.Zzz, 12f, -36f, 3f, -8f, 0.85f, 1.8f);
                return true;
            case CharacterFsmState.Cook:
                profile = new ParticleProfile(ParticleKind.Steam, 16f, -44f, 1.5f, -9f, 0.45f, 1.3f);
                return true;
            case CharacterFsmState.Eat:
                profile = new ParticleProfile(ParticleKind.Steam, 8f, -38f, 1f, -7f, 0.70f, 1.1f);
                return true;
            case CharacterFsmState.Talk:
                profile = new ParticleProfile(ParticleKind.Heart, 6f, -62f, 2f, -10f, 0.45f, 1.1f);
                return true;
            case CharacterFsmState.Study:
                profile = new ParticleProfile(ParticleKind.Sparkle, 0f, -64f, 0f, -6f, 0.55f, 1.0f);
                return true;
            case CharacterFsmState.TendGarden:
                profile = new ParticleProfile(ParticleKind.WaterDrop, 24f, -24f, 4f, 18f, 0.25f, 0.65f);
                return true;
            default:
                profile = default;
                return false;
        }
    }

    private struct ActiveParticle
    {
        public ParticleKind Kind;
        public float OffsetX;
        public float OffsetY;
        public float VelocityX;
        public float VelocityY;
        public float Age;
        public float Lifetime;
    }

    private readonly record struct ParticleProfile(
        ParticleKind Kind,
        float StartOffsetX,
        float StartOffsetY,
        float VelocityX,
        float VelocityY,
        float SpawnInterval,
        float Lifetime);
}
