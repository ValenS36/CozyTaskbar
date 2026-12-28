using System.IO;
using CozyHouse.App.Productivity;
using SkiaSharp;
using Xunit;

namespace CozyHouse.App.Tests.Productivity;

public sealed class CoverImageHelperTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _coversDir;

    public CoverImageHelperTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_covers_{Guid.NewGuid():N}");
        _coversDir = Path.Combine(_tempRoot, "covers");
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void ImportAndResizeCover_Resizes600x900To160x240PngAndCreatesDirectory()
    {
        Assert.Equal(240, CoverImageHelper.MaxCoverHeight);
        string sourcePath = CreateTempPng("tall.png", 600, 900, new SKColor(0xD8, 0x9B, 0x52));
        Assert.False(Directory.Exists(_coversDir));

        string outputPath = CoverImageHelper.ImportAndResizeCover(sourcePath, _coversDir, "book-tall");

        Assert.Equal(Path.GetFullPath(Path.Combine(_coversDir, "book-tall.png")), Path.GetFullPath(outputPath));
        Assert.True(File.Exists(outputPath));

        using SKBitmap decoded = SKBitmap.Decode(outputPath);
        Assert.NotNull(decoded);
        Assert.Equal(160, decoded.Width);
        Assert.Equal(240, decoded.Height);
    }

    [Fact]
    public void ImportAndResizeCover_DoesNotUpscaleSmallImage_AndPreservesExactMaxHeightBoundary()
    {
        string smallPath = CreateTempPng("small.png", 100, 150, new SKColor(0x5E, 0x8F, 0xA8));
        string smallOutput = CoverImageHelper.ImportAndResizeCover(smallPath, _coversDir, "book-small");

        using (SKBitmap decodedSmall = SKBitmap.Decode(smallOutput))
        {
            Assert.NotNull(decodedSmall);
            Assert.Equal(100, decodedSmall.Width);
            Assert.Equal(150, decodedSmall.Height);
        }

        string boundaryPath = CreateTempPng("boundary.png", 480, 240, new SKColor(0x6E, 0x8C, 0x58));
        string boundaryOutput = CoverImageHelper.ImportAndResizeCover(boundaryPath, _coversDir, "book-boundary");

        using (SKBitmap decodedBoundary = SKBitmap.Decode(boundaryOutput))
        {
            Assert.NotNull(decodedBoundary);
            Assert.Equal(480, decodedBoundary.Width);
            Assert.Equal(240, decodedBoundary.Height);
        }

        string widePath = CreateTempPng("wide.png", 1200, 600, new SKColor(0x9E, 0x47, 0x3D));
        string wideOutput = CoverImageHelper.ImportAndResizeCover(widePath, _coversDir, "book-wide");

        using (SKBitmap decodedWide = SKBitmap.Decode(wideOutput))
        {
            Assert.NotNull(decodedWide);
            Assert.Equal(480, decodedWide.Width);
            Assert.Equal(240, decodedWide.Height);
        }
    }

    [Fact]
    public void ImportAndResizeCover_CanOverwriteExistingCoverIncludingItself()
    {
        string firstSource = CreateTempPng("first.png", 300, 600, SKColors.CornflowerBlue);
        string outputPath = CoverImageHelper.ImportAndResizeCover(firstSource, _coversDir, "book-overwrite");

        string reimportedPath = CoverImageHelper.ImportAndResizeCover(outputPath, _coversDir, "book-overwrite");
        Assert.Equal(Path.GetFullPath(outputPath), Path.GetFullPath(reimportedPath));

        using SKBitmap decoded = SKBitmap.Decode(reimportedPath);
        Assert.NotNull(decoded);
        Assert.Equal(120, decoded.Width);
        Assert.Equal(240, decoded.Height);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("sub/book")]
    [InlineData("sub\\book")]
    [InlineData("book..id")]
    [InlineData("bad:id")]
    [InlineData("CON")]
    [InlineData(".")]
    [InlineData("   ")]
    public void ImportAndResizeCover_RejectsUnsafeBookId(string unsafeBookId)
    {
        string sourcePath = CreateTempPng("src.png", 100, 150, SKColors.BurlyWood);

        Assert.Throws<ArgumentException>(() =>
            CoverImageHelper.ImportAndResizeCover(sourcePath, _coversDir, unsafeBookId));

        Assert.False(File.Exists(Path.Combine(_tempRoot, "escape.png")));
    }

    [Fact]
    public void ImportAndResizeCover_ThrowsForMissingOrCorruptSourceFile()
    {
        string missingPath = Path.Combine(_tempRoot, "missing.png");
        Assert.Throws<FileNotFoundException>(() =>
            CoverImageHelper.ImportAndResizeCover(missingPath, _coversDir, "book-missing"));

        string corruptPath = Path.Combine(_tempRoot, "corrupt.png");
        File.WriteAllText(corruptPath, "not a real image");
        Assert.Throws<InvalidDataException>(() =>
            CoverImageHelper.ImportAndResizeCover(corruptPath, _coversDir, "book-corrupt"));
        Assert.False(File.Exists(Path.Combine(_coversDir, "book-corrupt.png")));
    }

    private string CreateTempPng(string fileName, int width, int height, SKColor color)
    {
        string path = Path.Combine(_tempRoot, fileName);
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(color);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 95);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
