using System.IO;
using SkiaSharp;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Imports book cover images into the local covers directory as downscaled PNGs.
/// </summary>
public static class CoverImageHelper
{
    public const int MaxCoverHeight = 240;

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string ImportAndResizeCover(string sourceImagePath, string coversDirectory, string bookId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceImagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(coversDirectory);

        string safeBookId = ValidateBookId(bookId);

        if (!File.Exists(sourceImagePath))
        {
            throw new FileNotFoundException("Cover source image was not found.", sourceImagePath);
        }

        string coversRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(coversDirectory));
        string coversRootWithSeparator = Path.EndsInDirectorySeparator(coversRoot)
            ? coversRoot
            : coversRoot + Path.DirectorySeparatorChar;

        string outputPath = Path.GetFullPath(Path.Combine(coversRoot, $"{safeBookId}.png"));
        if (!outputPath.StartsWith(coversRootWithSeparator, PathComparison) ||
            !string.Equals(Path.GetDirectoryName(outputPath), coversRoot, PathComparison))
        {
            throw new ArgumentException("Book ID resolves outside the covers directory.", nameof(bookId));
        }

        using SKBitmap sourceBitmap = SKBitmap.Decode(sourceImagePath)
            ?? throw new InvalidDataException($"Could not decode cover image '{sourceImagePath}'.");

        if (sourceBitmap.Width <= 0 || sourceBitmap.Height <= 0)
        {
            throw new InvalidDataException($"Cover image '{sourceImagePath}' has invalid dimensions.");
        }

        SKBitmap? resizedBitmap = null;
        try
        {
            SKBitmap outputBitmap = sourceBitmap;
            if (sourceBitmap.Height > MaxCoverHeight)
            {
                double scale = (double)MaxCoverHeight / sourceBitmap.Height;
                int targetWidth = Math.Max(1, (int)Math.Round(sourceBitmap.Width * scale));
                var targetInfo = new SKImageInfo(targetWidth, MaxCoverHeight);
                var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

                resizedBitmap = sourceBitmap.Resize(targetInfo, sampling)
                    ?? throw new InvalidOperationException("Failed to resize cover image.");
                outputBitmap = resizedBitmap;
            }

            using SKImage encodedImage = SKImage.FromBitmap(outputBitmap);
            using SKData encodedData = encodedImage.Encode(SKEncodedImageFormat.Png, 95)
                ?? throw new InvalidOperationException("Failed to encode cover image as PNG.");

            Directory.CreateDirectory(coversRoot);

            string tempPath = Path.Combine(coversRoot, $".{safeBookId}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (FileStream stream = File.Create(tempPath))
                {
                    encodedData.SaveTo(stream);
                }

                File.Move(tempPath, outputPath, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }
        finally
        {
            resizedBitmap?.Dispose();
        }

        return outputPath;
    }

    private static string ValidateBookId(string bookId)
    {
        if (string.IsNullOrWhiteSpace(bookId))
        {
            throw new ArgumentException("Book ID must not be empty.", nameof(bookId));
        }

        string trimmed = bookId.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('/', StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains(':', StringComparison.Ordinal) ||
            trimmed.StartsWith('.') ||
            trimmed.EndsWith('.') ||
            trimmed.IndexOfAny(InvalidFileNameChars) >= 0)
        {
            throw new ArgumentException("Book ID contains invalid path or filename characters.", nameof(bookId));
        }

        string baseName = trimmed.Split('.')[0];
        if (WindowsReservedNames.Contains(trimmed) || WindowsReservedNames.Contains(baseName))
        {
            throw new ArgumentException("Book ID must not be a reserved device name.", nameof(bookId));
        }

        return trimmed;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp cover file.
        }
    }
}
