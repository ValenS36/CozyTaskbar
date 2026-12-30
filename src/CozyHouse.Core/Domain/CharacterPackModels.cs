namespace CozyHouse.Core.Domain;

/// <summary>
/// AI persona settings embedded in a custom character manifest.
/// </summary>
public sealed record CharacterPersonaDef(string SystemPrompt, string Greeting);

/// <summary>
/// Procedural animation parameters for a custom character.
/// </summary>
public sealed record CharacterProceduralMotionDef(
    bool BreathingEnabled,
    float BreathingAmplitude,
    float WalkTiltDegrees,
    float SquashStretchStrength);

/// <summary>
/// Sprite-sheet animation metadata for a single character action.
/// </summary>
public sealed record CharacterAnimationDef(
    string File,
    int Frames,
    float Fps,
    bool Loop);

/// <summary>
/// Validated representation of a <c>character.json</c> manifest.
/// </summary>
public sealed record CharacterPackManifest(
    int SchemaVersion,
    string Id,
    string DisplayName,
    string ArtStyle,
    bool NearestNeighbor,
    string RigMode,
    int FrameWidth,
    int FrameHeight,
    float AnchorY,
    bool FacingDefaultRight,
    CharacterPersonaDef Persona,
    CharacterProceduralMotionDef ProceduralMotion,
    IReadOnlyDictionary<string, CharacterAnimationDef> Animations,
    CharacterVoiceDef? Voice = null);

/// <summary>
/// Validated character pack metadata with resolved absolute animation file paths and fallback warnings.
/// </summary>
public sealed record LoadedCharacterPackInfo(
    string DirectoryPath,
    CharacterPackManifest Manifest,
    IReadOnlyDictionary<string, string> ResolvedAnimationFiles,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? ResolvedVoiceFiles = null);

/// <summary>
/// Result of scanning a character packs root directory.
/// </summary>
public sealed record CharacterPackScanResult(
    IReadOnlyList<LoadedCharacterPackInfo> Packs,
    IReadOnlyList<string> Errors);
