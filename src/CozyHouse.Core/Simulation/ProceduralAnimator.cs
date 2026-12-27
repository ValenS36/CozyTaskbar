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
    private const float SquashDecayRate = 10.0f;

    private readonly ActiveParticle[] _particles = new ActiveParticle[MaxActiveParticles];
    private readonly List<ParticleSnapshot> _particleSnapshots = new(MaxActiveParticles);
    private readonly IReadOnlyList<ParticleSnapshot> _readOnlyParticles;

    private int _activeParticleCount;
    private float _breathPhase;
    private float _walkPhase;
    private float _squashAmount;
    private float _emitCooldown;
    private uint _emitSequence;
    private CharacterFsmState? _lastEmittingState;

    public ProceduralAnimator()
    {
        _readOnlyParticles = _particleSnapshots.AsReadOnly();
    }

    public void TriggerSquashImpulse()
    {
        _squashAmount = SquashImpulseStrength;
    }

    public ProceduralPose Update(float deltaSeconds, CharacterFsmState state, bool facingRight)
    {
        float dt = float.IsFinite(deltaSeconds)
            ? Math.Clamp(deltaSeconds, 0f, MaxDeltaSeconds)
            : 0f;

        if (dt > 0f)
        {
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

        RebuildSnapshots();

        return new ProceduralPose(
            offsetY,
            tiltDegrees,
            scaleX,
            scaleY,
            facingRight,
            _readOnlyParticles);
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

    private void RebuildSnapshots()
    {
        _particleSnapshots.Clear();
        for (int i = 0; i < _activeParticleCount; i++)
        {
            ActiveParticle particle = _particles[i];
            float lifeRatio = Math.Clamp(1f - (particle.Age / particle.Lifetime), 0f, 1f);
            _particleSnapshots.Add(new ParticleSnapshot(
                particle.Kind,
                particle.OffsetX,
                particle.OffsetY,
                lifeRatio));
        }
    }

    private static bool TryGetParticleProfile(CharacterFsmState state, out ParticleProfile profile)
    {
        switch (state)
        {
            case CharacterFsmState.Sleep:
                profile = new ParticleProfile(ParticleKind.Zzz, 6f, -18f, 3f, -7f, 0.85f, 1.8f);
                return true;
            case CharacterFsmState.Cook:
                profile = new ParticleProfile(ParticleKind.Steam, 8f, -12f, 1.5f, -9f, 0.45f, 1.3f);
                return true;
            case CharacterFsmState.Talk:
                profile = new ParticleProfile(ParticleKind.Heart, 4f, -20f, 2f, -10f, 0.45f, 1.1f);
                return true;
            case CharacterFsmState.Study:
                profile = new ParticleProfile(ParticleKind.Sparkle, 0f, -22f, 0f, -5f, 0.55f, 1.0f);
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
