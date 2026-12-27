using System.Collections.ObjectModel;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Curated 36-color warm cozy pixel-art palette inspired by dark walnut cafe interiors.
/// </summary>
public static class MasterPalette
{
    // Outlines & deep shadows (2)
    public static readonly SKColor Outline = new(0x1E, 0x13, 0x10);
    public static readonly SKColor ShadowDeep = new(0x2A, 0x1A, 0x15);

    // Dark walnut & warm woods (6)
    public static readonly SKColor WoodEspresso = new(0x3B, 0x24, 0x1B);
    public static readonly SKColor WoodDark = new(0x4E, 0x30, 0x22);
    public static readonly SKColor WoodMid = new(0x6F, 0x46, 0x2E);
    public static readonly SKColor WoodWarm = new(0x8D, 0x5A, 0x39);
    public static readonly SKColor WoodLight = new(0xB0, 0x78, 0x4C);
    public static readonly SKColor WoodHighlight = new(0xCC, 0x9A, 0x68);

    // Terracotta roofs (3)
    public static readonly SKColor RoofSlateDark = new(0x4B, 0x2E, 0x26);
    public static readonly SKColor RoofTerracotta = new(0x7D, 0x42, 0x30);
    public static readonly SKColor RoofHighlight = new(0xA1, 0x5C, 0x40);

    // Warm plaster walls (4)
    public static readonly SKColor WallShadow = new(0xB6, 0x94, 0x73);
    public static readonly SKColor WallWarm = new(0xD8, 0xBC, 0x98);
    public static readonly SKColor WallCream = new(0xEC, 0xD8, 0xB8);
    public static readonly SKColor WallHighlight = new(0xF6, 0xEA, 0xD2);

    // Lamp glow & candle light (3)
    public static readonly SKColor LampAmber = new(0xE8, 0xA4, 0x44);
    public static readonly SKColor LampGlow = new(0xF8, 0xD2, 0x7A);
    public static readonly SKColor LampCore = new(0xFF, 0xF3, 0xC4);

    // Window & courtyard sky (3)
    public static readonly SKColor WindowSkyDeep = new(0x4C, 0x6B, 0x82);
    public static readonly SKColor WindowSky = new(0x78, 0x9E, 0xB2);
    public static readonly SKColor WindowSkyLight = new(0xB4, 0xCE, 0xD8);

    // Brick & cozy textiles (5)
    public static readonly SKColor BrickMute = new(0x8E, 0x4A, 0x3A);
    public static readonly SKColor FabricTerracotta = new(0xB8, 0x5F, 0x47);
    public static readonly SKColor FabricCoral = new(0xD2, 0x7F, 0x63);
    public static readonly SKColor FabricCream = new(0xF0, 0xDF, 0xC2);
    public static readonly SKColor FabricSage = new(0x70, 0x8B, 0x6B);

    // Cast iron, stone & brass (3)
    public static readonly SKColor IronDark = new(0x3F, 0x37, 0x35);
    public static readonly SKColor IronMid = new(0x6A, 0x5F, 0x5A);
    public static readonly SKColor BrassGold = new(0xCF, 0xA0, 0x52);

    // Garden foliage & soil (4)
    public static readonly SKColor GardenDark = new(0x33, 0x50, 0x2F);
    public static readonly SKColor GardenGreen = new(0x4F, 0x7B, 0x43);
    public static readonly SKColor GardenLeaf = new(0x7B, 0xA4, 0x5A);
    public static readonly SKColor GardenSoil = new(0x5B, 0x3B, 0x28);

    // Original chibi resident tones (3)
    public static readonly SKColor SkinBase = new(0xF2, 0xCC, 0xB0);
    public static readonly SKColor CharacterHair = new(0x47, 0x2A, 0x1E);
    public static readonly SKColor CharacterDress = new(0xA4, 0x53, 0x44);

    /// <summary>
    /// All 36 master palette entries in canonical order.
    /// </summary>
    public static IReadOnlyList<SKColor> AllColors { get; } = Array.AsReadOnly(
    [
        Outline,
        ShadowDeep,
        WoodEspresso,
        WoodDark,
        WoodMid,
        WoodWarm,
        WoodLight,
        WoodHighlight,
        RoofSlateDark,
        RoofTerracotta,
        RoofHighlight,
        WallShadow,
        WallWarm,
        WallCream,
        WallHighlight,
        LampAmber,
        LampGlow,
        LampCore,
        WindowSkyDeep,
        WindowSky,
        WindowSkyLight,
        BrickMute,
        FabricTerracotta,
        FabricCoral,
        FabricCream,
        FabricSage,
        IronDark,
        IronMid,
        BrassGold,
        GardenDark,
        GardenGreen,
        GardenLeaf,
        GardenSoil,
        SkinBase,
        CharacterHair,
        CharacterDress
    ]);
}
