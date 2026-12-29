using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Characters;

/// <summary>
/// Discovers and validates custom character packs inside a root characters directory.
/// </summary>
public static class CharacterPackScanner
{
    public static string GetDefaultCharactersDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "characters");

    public static CharacterPackScanResult ScanDirectory(string charactersRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(charactersRoot);

        string rootPath;
        try
        {
            rootPath = Path.GetFullPath(charactersRoot);
            Directory.CreateDirectory(rootPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return new CharacterPackScanResult([], [$"Folder karakter tidak dapat dibuat atau dibuka: {ex.Message}"]);
        }

        string[] subDirectories;
        try
        {
            subDirectories = Directory.EnumerateDirectories(rootPath)
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return new CharacterPackScanResult([], [$"Daftar folder karakter tidak dapat dibaca: {ex.Message}"]);
        }

        var packs = new List<LoadedCharacterPackInfo>();
        var errors = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < subDirectories.Length; i++)
        {
            string subDir = subDirectories[i];
            if (IsReparsePointOrInaccessible(subDir))
            {
                continue;
            }

            string folderName = Path.GetFileName(subDir);
            var (isSuccess, pack, errorMessage) = CharacterPackValidator.ValidatePackDirectory(subDir);
            if (!isSuccess || pack is null)
            {
                errors.Add($"{folderName}: {errorMessage ?? "Paket karakter tidak valid."}");
                continue;
            }

            if (!seenIds.Add(pack.Manifest.Id))
            {
                errors.Add($"{folderName}: ID karakter '{pack.Manifest.Id}' duplikat dengan paket lain.");
                continue;
            }

            packs.Add(pack);
        }

        return new CharacterPackScanResult(packs, errors);
    }

    private static bool IsReparsePointOrInaccessible(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }
}
