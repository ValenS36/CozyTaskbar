namespace CozyHouse.Core.Characters;

/// <summary>
/// Copies bundled character packs from the application directory into the user's
/// characters folder without overwriting any existing user files.
/// </summary>
public static class BundledCharacterPackSeeder
{
    private const string ManifestFileName = "character.json";

    public static int SeedMissingPacks(string bundledCharactersRoot, string targetCharactersRoot)
    {
        if (string.IsNullOrWhiteSpace(bundledCharactersRoot) ||
            string.IsNullOrWhiteSpace(targetCharactersRoot) ||
            !Directory.Exists(bundledCharactersRoot))
        {
            return 0;
        }

        string sourceRoot;
        string destRoot;
        try
        {
            sourceRoot = Path.GetFullPath(bundledCharactersRoot);
            destRoot = Path.GetFullPath(targetCharactersRoot);
            Directory.CreateDirectory(destRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return 0;
        }

        string destRootWithSeparator = destRoot.EndsWith(Path.DirectorySeparatorChar)
            ? destRoot
            : destRoot + Path.DirectorySeparatorChar;

        string[] packDirectories;
        try
        {
            packDirectories = Directory.EnumerateDirectories(sourceRoot)
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return 0;
        }

        int copiedCount = 0;

        foreach (string packDir in packDirectories)
        {
            if (IsReparsePointOrInaccessible(packDir))
            {
                continue;
            }

            string manifestPath = Path.Combine(packDir, ManifestFileName);
            if (!File.Exists(manifestPath) || IsReparsePointOrInaccessible(manifestPath))
            {
                continue;
            }

            copiedCount += CopyDirectoryMissingFiles(packDir, sourceRoot, destRootWithSeparator);
        }

        return copiedCount;
    }

    private static int CopyDirectoryMissingFiles(
        string currentDir,
        string sourceRoot,
        string destRootWithSeparator)
    {
        int copied = 0;

        string[] files;
        try
        {
            files = Directory.GetFiles(currentDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return 0;
        }

        foreach (string sourceFile in files)
        {
            if (IsReparsePointOrInaccessible(sourceFile))
            {
                continue;
            }

            try
            {
                string relativePath = Path.GetRelativePath(sourceRoot, sourceFile);
                string destFile = Path.GetFullPath(Path.Combine(destRootWithSeparator, relativePath));
                if (!destFile.StartsWith(destRootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.Exists(destFile))
                {
                    continue;
                }

                string? destParent = Path.GetDirectoryName(destFile);
                if (!string.IsNullOrEmpty(destParent))
                {
                    Directory.CreateDirectory(destParent);
                }

                File.Copy(sourceFile, destFile, overwrite: false);
                copied++;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Skip locked, read-only, or invalid files so startup continues cleanly.
            }
        }

        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(currentDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return copied;
        }

        foreach (string subDir in subDirs)
        {
            if (IsReparsePointOrInaccessible(subDir))
            {
                continue;
            }

            copied += CopyDirectoryMissingFiles(subDir, sourceRoot, destRootWithSeparator);
        }

        return copied;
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
