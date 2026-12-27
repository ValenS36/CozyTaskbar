namespace CozyHouse.Core.Simulation;

/// <summary>
/// Abstraction over random number generation for deterministic simulation testing.
/// </summary>
public interface IRandomSource
{
    int NextInt(int minInclusive, int maxExclusive);
    float NextFloat();
}

/// <summary>
/// Production random source backed by <see cref="Random.Shared"/>.
/// </summary>
public sealed class SystemRandomSource : IRandomSource
{
    public int NextInt(int minInclusive, int maxExclusive) =>
        Random.Shared.Next(minInclusive, maxExclusive);

    public float NextFloat() => Random.Shared.NextSingle();
}
