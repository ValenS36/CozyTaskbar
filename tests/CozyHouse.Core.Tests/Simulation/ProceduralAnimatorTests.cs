using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class ProceduralAnimatorTests
{
    [Fact]
    public void Update_HugeDelta_ProducesFiniteBoundedPose()
    {
        var animator = new ProceduralAnimator();
        animator.TriggerSquashImpulse();
        var pose = animator.Update(300f, CharacterFsmState.Walk, true);

        Assert.True(float.IsFinite(pose.OffsetY) && Math.Abs(pose.OffsetY) <= 1.5f);
        Assert.True(float.IsFinite(pose.TiltDegrees) && Math.Abs(pose.TiltDegrees) <= 3.5f);
        Assert.InRange(pose.ScaleX, 0.85f, 1.15f);
        Assert.InRange(pose.ScaleY, 0.85f, 1.15f);
    }

    [Theory]
    [InlineData(CharacterFsmState.Sleep, ParticleKind.Zzz)]
    [InlineData(CharacterFsmState.Cook, ParticleKind.Steam)]
    [InlineData(CharacterFsmState.Eat, ParticleKind.Steam)]
    [InlineData(CharacterFsmState.Talk, ParticleKind.Heart)]
    [InlineData(CharacterFsmState.Study, ParticleKind.Sparkle)]
    [InlineData(CharacterFsmState.TendGarden, ParticleKind.WaterDrop)]
    public void Update_EmitsStateSpecificParticles(CharacterFsmState state, ParticleKind expected)
    {
        var animator = new ProceduralAnimator();
        ProceduralPose pose = animator.Update(0.05f, state, true);
        for (int i = 0; i < 30; i++)
        {
            pose = animator.Update(0.1f, state, true);
        }

        Assert.Contains(pose.Particles, p => p.Kind == expected);
    }

    [Fact]
    public void Update_BedOffsetTransition_FollowsSmoothParabolicHopArc()
    {
        var animator = new ProceduralAnimator();
        animator.Update(0f, CharacterFsmState.Idle, true, 0f);
        Assert.Equal(0f, animator.VisualAnchorOffsetY);

        // Mid-hop onto bed (target -14f): parabolic arc lifts above -14f briefly before settling.
        bool sawArcLift = false;
        for (int i = 0; i < 6; i++)
        {
            animator.Update(0.04f, CharacterFsmState.Sleep, true, -14f);
            if (animator.VisualAnchorOffsetY < -14f)
            {
                sawArcLift = true;
            }
        }

        Assert.True(sawArcLift, $"Expected parabolic arc lift above -14f, got final {animator.VisualAnchorOffsetY}.");

        for (int i = 0; i < 10; i++)
        {
            animator.Update(0.05f, CharacterFsmState.Sleep, true, -14f);
        }

        Assert.Equal(-14f, animator.VisualAnchorOffsetY);
    }

    [Fact]
    public void TriggerCelebration_EmitsBoundedSparklesAndHearts()
    {
        var animator = new ProceduralAnimator();
        animator.TriggerCelebration(true);
        ProceduralPose pose = animator.Update(0f, CharacterFsmState.Talk, true);

        Assert.InRange(pose.Particles.Count, 1, ProceduralAnimator.MaxActiveParticles);
        Assert.Contains(pose.Particles, p => p.Kind == ParticleKind.Heart);
        Assert.Contains(pose.Particles, p => p.Kind == ParticleKind.Sparkle);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-1.5f)]
    [InlineData(0f)]
    public void Update_NonFiniteOrNonPositiveDelta_ProducesSafeBoundedPoseWithoutAdvancing(float deltaSeconds)
    {
        var animator = new ProceduralAnimator();
        var baseline = animator.Update(0.1f, CharacterFsmState.Idle, true);

        var pose = animator.Update(deltaSeconds, CharacterFsmState.Idle, false);

        Assert.True(float.IsFinite(pose.OffsetY) && Math.Abs(pose.OffsetY) <= 1.5f);
        Assert.Equal(baseline.OffsetY, pose.OffsetY);
        Assert.True(float.IsFinite(pose.TiltDegrees));
        Assert.Equal(0f, pose.TiltDegrees);
        Assert.InRange(pose.ScaleX, 0.85f, 1.15f);
        Assert.InRange(pose.ScaleY, 0.85f, 1.15f);
        Assert.False(pose.FacingRight);
    }

    [Fact]
    public void TriggerSquashImpulse_AppliesSquashWithinBoundsAndDecaysExponentiallyToOne()
    {
        var animator = new ProceduralAnimator();
        animator.TriggerSquashImpulse();

        var initial = animator.Update(0f, CharacterFsmState.Idle, true);
        Assert.InRange(initial.ScaleX, 1.01f, 1.15f);
        Assert.InRange(initial.ScaleY, 0.85f, 0.99f);

        ProceduralPose current = initial;
        for (int i = 0; i < 30; i++)
        {
            current = animator.Update(0.05f, CharacterFsmState.Idle, true);
            Assert.InRange(current.ScaleX, 0.85f, 1.15f);
            Assert.InRange(current.ScaleY, 0.85f, 1.15f);
        }

        Assert.InRange(current.ScaleX, 0.995f, 1.005f);
        Assert.InRange(current.ScaleY, 0.995f, 1.005f);
    }

    [Fact]
    public void Update_BreathingOscillatesWithinBoundsAndWalkTiltsWithinBounds()
    {
        var animator = new ProceduralAnimator();
        float minOffsetY = float.MaxValue;
        float maxOffsetY = float.MinValue;
        float minTilt = float.MaxValue;
        float maxTilt = float.MinValue;

        for (int i = 0; i < 60; i++)
        {
            var pose = animator.Update(0.05f, CharacterFsmState.Walk, true);
            Assert.InRange(pose.OffsetY, -1.5f, 1.5f);
            Assert.InRange(pose.TiltDegrees, -3.5f, 3.5f);
            minOffsetY = Math.Min(minOffsetY, pose.OffsetY);
            maxOffsetY = Math.Max(maxOffsetY, pose.OffsetY);
            minTilt = Math.Min(minTilt, pose.TiltDegrees);
            maxTilt = Math.Max(maxTilt, pose.TiltDegrees);
        }

        Assert.True(maxOffsetY - minOffsetY > 0.5f);
        Assert.True(maxTilt - minTilt > 1.0f);

        var idlePose = animator.Update(0.05f, CharacterFsmState.Idle, false);
        Assert.Equal(0f, idlePose.TiltDegrees);
        Assert.False(idlePose.FacingRight);
    }

    [Fact]
    public void Update_ParticlesAreCappedAtEightAndHaveValidLifeRatios()
    {
        var animator = new ProceduralAnimator();
        ProceduralPose pose = animator.Update(0.1f, CharacterFsmState.Cook, true);

        for (int i = 0; i < 100; i++)
        {
            pose = animator.Update(0.1f, CharacterFsmState.Cook, true);
            Assert.True(pose.Particles.Count <= 8);
            foreach (var particle in pose.Particles)
            {
                Assert.True(float.IsFinite(particle.OffsetX));
                Assert.True(float.IsFinite(particle.OffsetY));
                Assert.InRange(particle.LifeRatio, 0f, 1f);
            }
        }

        // Switching to a non-emitting state lets active particles expire naturally.
        for (int i = 0; i < 60; i++)
        {
            pose = animator.Update(0.1f, CharacterFsmState.Idle, true);
        }

        Assert.Empty(pose.Particles);

        // Rapidly switching emitting states must saturate at the 8-particle cap without overflowing.
        CharacterFsmState[] emittingStates =
        [
            CharacterFsmState.Sleep,
            CharacterFsmState.Cook,
            CharacterFsmState.Talk,
            CharacterFsmState.Study
        ];

        for (int i = 0; i < 20; i++)
        {
            pose = animator.Update(0.05f, emittingStates[i % emittingStates.Length], true);
            Assert.True(pose.Particles.Count <= ProceduralAnimator.MaxActiveParticles);
        }

        Assert.Equal(ProceduralAnimator.MaxActiveParticles, pose.Particles.Count);
    }

    [Fact]
    public void Update_DoesNotMutatePreviouslyCapturedPoseParticles()
    {
        var animator = new ProceduralAnimator();
        var capturedPose = animator.Update(0.05f, CharacterFsmState.Sleep, true);
        capturedPose = animator.Update(0.05f, CharacterFsmState.Study, true);

        Assert.Equal(2, capturedPose.Particles.Count);
        ParticleSnapshot[] expectedParticles = capturedPose.Particles.ToArray();

        ProceduralPose laterPose = capturedPose;
        for (int i = 0; i < 60; i++)
        {
            laterPose = animator.Update(0.1f, CharacterFsmState.Idle, true);
        }

        Assert.Empty(laterPose.Particles);
        Assert.Equal(expectedParticles, capturedPose.Particles);
    }
}
