namespace CozyHouse.Core.Simulation;

/// <summary>
/// Abstraction over wall-clock time for deterministic local scheduling and testing.
/// </summary>
public interface IClock
{
    DateTimeOffset Now { get; }
}

/// <summary>
/// Production clock returning the local system date and time.
/// </summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}
