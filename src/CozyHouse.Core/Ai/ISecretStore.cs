namespace CozyHouse.Core.Ai;

/// <summary>
/// Contract for storing and retrieving the user's AI API key outside plain-text databases or logs.
/// </summary>
public interface ISecretStore
{
    string? Load();
    void Save(string secret);
    void Delete();
    bool HasSecret { get; }
}
