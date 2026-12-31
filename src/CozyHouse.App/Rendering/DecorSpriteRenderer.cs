using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using CozyHouse.Core.Domain;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Thread-safe cached sprite renderer for embedded pixel-art decor PNGs under
/// <c>CozyHouse.App.Assets.Decor.&lt;spriteKey&gt;.png</c>.
/// Falls back cleanly to <see cref="PlaceholderDecorRenderer"/> when a key is unknown or missing.
/// </summary>
public static class DecorSpriteRenderer
{
    public const string ResourcePrefix = "CozyHouse.App.Assets.Decor.";

    private static readonly Assembly ResourceAssembly = typeof(DecorSpriteRenderer).Assembly;
    private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);

    private static readonly ConcurrentDictionary<string, Lazy<SKImage?>> SpriteCache = new(StringComparer.Ordinal);

    public static string GetManifestResourceName(string spriteKey) =>
        $"{ResourcePrefix}{spriteKey}.png";

    public static IReadOnlyList<string> GetEmbeddedDecorKeys()
    {
        string[] names = ResourceAssembly.GetManifestResourceNames();
        var keys = new List<string>();
        foreach (string name in names)
        {
            if (name.StartsWith(ResourcePrefix, StringComparison.Ordinal) &&
                name.EndsWith(".png", StringComparison.Ordinal))
            {
                keys.Add(name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - 4));
            }
        }

        keys.Sort(StringComparer.Ordinal);
        return keys;
    }

    public static SKImage? GetOrLoadSprite(string? spriteKey)
    {
        if (!IsValidSpriteKey(spriteKey))
        {
            return null;
        }

        Lazy<SKImage?> lazy = SpriteCache.GetOrAdd(
            spriteKey!,
            static key => new Lazy<SKImage?>(() => LoadEmbeddedSprite(key), LazyThreadSafetyMode.ExecutionAndPublication));

        return lazy.Value;
    }

    public static void DrawPlacedDecor(SKCanvas canvas, SKPaint paint, PlacedItem item, DecorSlot slot)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(paint);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(slot);

        VirtualRect b = slot.Bounds;
        if (b.Width <= 0 || b.Height <= 0)
        {
            return;
        }

        SKImage? sprite = GetOrLoadSprite(item.ItemId);
        if (sprite is null || sprite.Width <= 0 || sprite.Height <= 0)
        {
            PlaceholderDecorRenderer.DrawPlacedDecor(canvas, paint, item, slot);
            return;
        }

        // Preserve crisp pixel size when the sprite already fits inside the slot;
        // scale down uniformly (preserving aspect ratio) only if larger than the slot.
        int drawW = sprite.Width;
        int drawH = sprite.Height;
        if (drawW > b.Width || drawH > b.Height)
        {
            float scale = Math.Min((float)b.Width / drawW, (float)b.Height / drawH);
            drawW = Math.Max(1, (int)MathF.Floor(drawW * scale));
            drawH = Math.Max(1, (int)MathF.Floor(drawH * scale));
        }

        int destX = b.X + ((b.Width - drawW) / 2);
        int destY = slot.Layer == DecorLayer.Wall
            ? b.Y + ((b.Height - drawH) / 2)
            : b.Y + b.Height - drawH;

        var destRect = SKRect.Create(destX, destY, drawW, drawH);

        canvas.Save();
        canvas.ClipRect(SKRect.Create(b.X, b.Y, b.Width, b.Height));
        try
        {
            canvas.DrawImage(sprite, destRect, NearestSampling);
        }
        finally
        {
            canvas.Restore();
        }
    }

    private static bool IsValidSpriteKey(string? spriteKey)
    {
        if (string.IsNullOrWhiteSpace(spriteKey))
        {
            return false;
        }

        for (int i = 0; i < spriteKey.Length; i++)
        {
            char c = spriteKey[i];
            bool ok = (c >= 'a' && c <= 'z') ||
                      (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') ||
                      c == '_' ||
                      c == '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static SKImage? LoadEmbeddedSprite(string spriteKey)
    {
        string resourceName = GetManifestResourceName(spriteKey);
        using Stream? stream = ResourceAssembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using SKBitmap? bitmap = SKBitmap.Decode(stream);
        return bitmap is not null ? SKImage.FromBitmap(bitmap) : null;
    }
}
