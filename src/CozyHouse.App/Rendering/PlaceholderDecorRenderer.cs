using CozyHouse.Core.Domain;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Procedural pixel-art renderer for the 12 canonical shop decorations.
/// Every pixel stays strictly inside <see cref="DecorSlot.Bounds"/> and uses only
/// exact colors from <see cref="MasterPalette"/> with crisp 1 px <c>#1E1310</c> outlines.
/// </summary>
public static class PlaceholderDecorRenderer
{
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

        SKColor previousColor = paint.Color;
        bool previousAntialias = paint.IsAntialias;
        SKPaintStyle previousStyle = paint.Style;

        paint.IsAntialias = false;
        paint.Style = SKPaintStyle.Fill;

        canvas.Save();
        canvas.ClipRect(SKRect.Create(b.X, b.Y, b.Width, b.Height));

        try
        {
            switch (item.ItemId)
            {
                case "wall_painting_cafe":
                    DrawWallPaintingCafe(canvas, paint, b);
                    break;
                case "wall_garland_lights":
                    DrawWallGarlandLights(canvas, paint, b);
                    break;
                case "wall_herb_rack":
                    DrawWallHerbRack(canvas, paint, b);
                    break;
                case "wall_moon_banner":
                    DrawWallMoonBanner(canvas, paint, b);
                    break;
                case "floor_woven_rug":
                    DrawFloorWovenRug(canvas, paint, b);
                    break;
                case "floor_monstera_pot":
                    DrawFloorMonsteraPot(canvas, paint, b);
                    break;
                case "floor_cushion":
                    DrawFloorCushion(canvas, paint, b);
                    break;
                case "floor_garden_lantern":
                    DrawFloorGardenLantern(canvas, paint, b);
                    break;
                case "table_ceramic_mug":
                    DrawTableCeramicMug(canvas, paint, b);
                    break;
                case "table_candle_jar":
                    DrawTableCandleJar(canvas, paint, b);
                    break;
                case "table_mini_succulent":
                    DrawTableMiniSucculent(canvas, paint, b);
                    break;
                case "table_tea_set":
                    DrawTableTeaSet(canvas, paint, b);
                    break;
                default:
                    DrawOutlinedRect(
                        canvas,
                        paint,
                        b.X + 2,
                        b.Y + 2,
                        Math.Max(4, b.Width - 4),
                        Math.Max(4, b.Height - 4),
                        MasterPalette.WoodMid);
                    break;
            }
        }
        finally
        {
            canvas.Restore();
            paint.Color = previousColor;
            paint.IsAntialias = previousAntialias;
            paint.Style = previousStyle;
        }
    }

    private static void DrawWallPaintingCafe(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int w = Math.Clamp(b.Width - 6, 16, 28);
        int h = Math.Clamp(b.Height - 2, 10, 18);
        int x = b.X + (b.Width - w) / 2;
        int y = b.Y + (b.Height - h) / 2;

        // Brass nail/hanger if vertical clearance allows.
        if (y >= b.Y + 2)
        {
            FillRect(canvas, paint, x + w / 2, y - 2, 1, 2, MasterPalette.Outline);
            FillRect(canvas, paint, x + w / 2, y - 2, 1, 1, MasterPalette.BrassGold);
        }

        // Walnut frame with highlight lip.
        DrawOutlinedRect(canvas, paint, x, y, w, h, MasterPalette.WoodMid);
        FillRect(canvas, paint, x + 1, y + 1, w - 2, 1, MasterPalette.WoodHighlight);

        int ix = x + 2;
        int iy = y + 2;
        int iw = w - 4;
        int ih = h - 4;
        if (iw < 6 || ih < 4)
        {
            return;
        }

        // Interior warm sky + cafe facade illustration.
        FillRect(canvas, paint, ix, iy, iw, ih, MasterPalette.WindowSkyLight);
        int sunX = ix + iw - 5;
        FillRect(canvas, paint, sunX, iy + 1, 3, 3, MasterPalette.LampGlow);
        FillRect(canvas, paint, sunX + 1, iy + 2, 1, 1, MasterPalette.LampCore);

        int wallH = Math.Max(3, ih / 2);
        int wallY = iy + ih - wallH;
        FillRect(canvas, paint, ix, wallY, iw, wallH, MasterPalette.WallCream);

        // Striped terracotta cafe awning.
        FillRect(canvas, paint, ix, wallY - 1, iw, 2, MasterPalette.RoofTerracotta);
        for (int ax = ix + 1; ax < ix + iw - 1; ax += 4)
        {
            FillRect(canvas, paint, ax, wallY - 1, Math.Min(2, ix + iw - ax), 2, MasterPalette.FabricCream);
        }

        // Tiny door and warm glowing window.
        int doorX = ix + 2;
        if (doorX + 3 < ix + iw)
        {
            FillRect(canvas, paint, doorX, wallY + 1, 3, Math.Max(2, wallH - 1), MasterPalette.WoodEspresso);
        }

        int winX = ix + Math.Max(7, iw / 2);
        if (winX + 4 <= ix + iw - 1 && wallH >= 3)
        {
            FillRect(canvas, paint, winX, wallY + 1, 4, Math.Min(2, wallH - 1), MasterPalette.LampAmber);
        }
    }

    private static void DrawWallGarlandLights(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int startX = b.X + 1;
        int endX = b.X + b.Width - 2;
        int span = endX - startX;
        if (span < 8)
        {
            return;
        }

        int baseY = b.Y + 2;
        int sag = Math.Clamp(b.Height / 4, 2, 4);

        // Draped espresso cord across the wall slot.
        for (int x = startX; x <= endX; x++)
        {
            float t = (x - startX) / (float)span;
            float arch = 4f * t * (1f - t);
            int y = baseY + (int)MathF.Round(arch * sag);
            FillRect(canvas, paint, x, y, 1, 1, MasterPalette.Outline);
        }

        // Warm fairy bulbs hung evenly along the cord.
        int spacing = span >= 36 ? 9 : 7;
        for (int i = 0, x = startX + 3; x <= endX - 3; i++, x += spacing)
        {
            float t = (x - startX) / (float)span;
            float arch = 4f * t * (1f - t);
            int cordY = baseY + (int)MathF.Round(arch * sag);
            int bulbY = Math.Min(b.Y + b.Height - 4, cordY + 1);

            FillRect(canvas, paint, x - 1, bulbY, 3, 4, MasterPalette.Outline);
            SKColor bulbColor = (i % 3) switch
            {
                0 => MasterPalette.LampCore,
                1 => MasterPalette.LampGlow,
                _ => MasterPalette.LampAmber
            };
            FillRect(canvas, paint, x, bulbY + 1, 1, 2, bulbColor);
        }
    }

    private static void DrawWallHerbRack(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int railW = Math.Max(16, b.Width - 4);
        int railX = b.X + (b.Width - railW) / 2;
        int railY = b.Height >= 20 ? b.Y + 9 : b.Y + 3;

        // Optional miniature spice jars resting on top of the rack when tall enough.
        if (b.Height >= 20)
        {
            int jarY = railY - 5;
            DrawOutlinedRect(canvas, paint, railX + 3, jarY, 6, 6, MasterPalette.FabricTerracotta);
            FillRect(canvas, paint, railX + 4, jarY + 1, 4, 1, MasterPalette.WoodHighlight);

            DrawOutlinedRect(canvas, paint, railX + 12, jarY + 1, 5, 5, MasterPalette.BrassGold);
            if (railW >= 26)
            {
                DrawOutlinedRect(canvas, paint, railX + 20, jarY, 6, 6, MasterPalette.FabricSage);
            }
        }

        // Horizontal walnut shelf bar.
        DrawOutlinedRect(canvas, paint, railX, railY, railW, 4, MasterPalette.WoodMid);
        FillRect(canvas, paint, railX + 1, railY + 1, railW - 2, 1, MasterPalette.WoodHighlight);

        // Three hanging dried herb bundles below the bar.
        int herbTop = railY + 4;
        int herbH = Math.Clamp(b.Y + b.Height - herbTop - 1, 5, 9);
        int[] offsets = [railW / 4, railW / 2, (railW * 3) / 4];

        for (int i = 0; i < offsets.Length; i++)
        {
            int cx = railX + offsets[i];
            FillRect(canvas, paint, cx - 2, herbTop, 5, herbH, MasterPalette.Outline);
            FillRect(canvas, paint, cx - 1, herbTop, 3, 1, MasterPalette.FabricCream);
            FillRect(canvas, paint, cx - 1, herbTop + 1, 3, Math.Max(2, herbH - 2), i == 1 ? MasterPalette.GardenLeaf : MasterPalette.GardenGreen);
            if (herbH >= 6)
            {
                FillRect(canvas, paint, cx, herbTop + herbH - 3, 1, 2, MasterPalette.GardenDark);
            }
        }
    }

    private static void DrawWallMoonBanner(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int dowelW = Math.Clamp(b.Width - 10, 14, 24);
        int dowelX = b.X + (b.Width - dowelW) / 2;
        int dowelY = b.Y + 1;

        // Hanging cord peak if space allows.
        int bannerW = Math.Max(10, dowelW - 4);
        int bannerX = b.X + (b.Width - bannerW) / 2;
        int bannerY = dowelY + 2;
        int bannerH = Math.Clamp(b.Y + b.Height - bannerY - 1, 8, 19);

        // Wooden dowel rod with brass finials.
        FillRect(canvas, paint, dowelX, dowelY, dowelW, 2, MasterPalette.Outline);
        FillRect(canvas, paint, dowelX + 1, dowelY, dowelW - 2, 1, MasterPalette.WoodLight);
        FillRect(canvas, paint, dowelX, dowelY, 2, 2, MasterPalette.BrassGold);
        FillRect(canvas, paint, dowelX + dowelW - 2, dowelY, 2, 2, MasterPalette.BrassGold);

        // Deep indigo night-sky cloth banner with 1 px outline.
        DrawOutlinedRect(canvas, paint, bannerX, bannerY, bannerW, bannerH, MasterPalette.WindowSkyDeep);

        // Crescent moon & stars inside banner.
        int cx = bannerX + bannerW / 2;
        int cy = bannerY + Math.Max(3, bannerH / 2 - 1);
        FillRect(canvas, paint, cx - 2, cy - 2, 4, 4, MasterPalette.LampGlow);
        FillRect(canvas, paint, cx - 1, cy - 1, 3, 2, MasterPalette.LampCore);
        FillRect(canvas, paint, cx, cy - 1, 2, 2, MasterPalette.WindowSkyDeep);
        FillRect(canvas, paint, bannerX + 2, bannerY + 2, 1, 1, MasterPalette.WallHighlight);
        if (bannerW >= 12)
        {
            FillRect(canvas, paint, bannerX + bannerW - 3, bannerY + bannerH - 4, 1, 1, MasterPalette.WallHighlight);
        }

        // Bottom tassel fringe.
        int fringeY = bannerY + bannerH - 1;
        for (int fx = bannerX + 1; fx < bannerX + bannerW - 1; fx += 2)
        {
            FillRect(canvas, paint, fx, fringeY, 1, 1, (fx / 2 % 2 == 0) ? MasterPalette.BrassGold : MasterPalette.FabricCream);
        }
    }

    private static void DrawFloorWovenRug(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int w = Math.Max(16, b.Width - 2);
        int h = Math.Clamp(b.Height / 3, 7, 10);
        int x = b.X + (b.Width - w) / 2;
        int y = b.Y + b.Height - h;

        DrawOutlinedRect(canvas, paint, x, y, w, h, MasterPalette.FabricTerracotta);
        if (w > 6 && h > 4)
        {
            FillRect(canvas, paint, x + 2, y + 2, w - 4, h - 4, MasterPalette.FabricCream);
        }

        if (w > 10 && h > 6)
        {
            FillRect(canvas, paint, x + 4, y + 3, w - 8, h - 6, MasterPalette.FabricSage);
        }

        // Center woven diamond accent.
        int cx = x + w / 2;
        int cy = y + h / 2;
        FillRect(canvas, paint, cx - 2, cy - 1, 4, 2, MasterPalette.LampGlow);
        FillRect(canvas, paint, cx - 1, cy - 2, 2, 4, MasterPalette.FabricCream);

        // Cream side fringe tassels inside outline edges.
        for (int fy = y + 1; fy < y + h - 1; fy += 2)
        {
            FillRect(canvas, paint, x, fy, 1, 1, MasterPalette.WallHighlight);
            FillRect(canvas, paint, x + w - 1, fy, 1, 1, MasterPalette.WallHighlight);
        }
    }

    private static void DrawFloorMonsteraPot(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int cx = b.X + b.Width / 2;
        int potH = Math.Clamp(b.Height / 3, 7, 10);
        int potW = 14;
        int potX = cx - potW / 2;
        int potY = b.Y + b.Height - potH;

        // Lush monstera leaves fanning upward above the terracotta pot.
        int leafBaseY = potY;
        DrawLeafCluster(canvas, paint, cx - 10, Math.Max(b.Y + 2, leafBaseY - 12), 11, 9);
        DrawLeafCluster(canvas, paint, cx - 1, Math.Max(b.Y + 2, leafBaseY - 11), 11, 9);
        DrawLeafCluster(canvas, paint, cx - 6, Math.Max(b.Y, leafBaseY - 16), 12, 10);

        // Central dark stem tucked inside leaves.
        FillRect(canvas, paint, cx - 1, Math.Max(b.Y + 4, leafBaseY - 7), 2, 7, MasterPalette.GardenDark);

        // Terracotta pot rim and tapered body grounded at bottom of slot.
        DrawOutlinedRect(canvas, paint, potX - 1, potY, potW + 2, 3, MasterPalette.FabricCoral);
        DrawOutlinedRect(canvas, paint, potX, potY + 2, potW, potH - 2, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, potX + 1, potY + 1, potW - 2, 1, MasterPalette.GardenSoil);
        FillRect(canvas, paint, potX + 2, potY + 3, 3, Math.Max(2, potH - 4), MasterPalette.FabricCoral);
    }

    private static void DrawFloorCushion(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int w = Math.Min(b.Width - 4, 22);
        int h = Math.Clamp(b.Height / 2, 9, 13);
        int x = b.X + (b.Width - w) / 2;
        int y = b.Y + b.Height - h;

        // Stepped rounded pouf outline.
        FillRect(canvas, paint, x + 2, y, w - 4, h, MasterPalette.Outline);
        FillRect(canvas, paint, x, y + 2, w, h - 4, MasterPalette.Outline);
        FillRect(canvas, paint, x + 1, y + 1, w - 2, h - 2, MasterPalette.Outline);

        // Plush coral top & terracotta body.
        FillRect(canvas, paint, x + 2, y + 1, w - 4, h - 2, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, x + 1, y + 2, w - 2, h - 4, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, x + 3, y + 1, w - 6, 3, MasterPalette.FabricCoral);

        // Horizontal cream piping band.
        int seamY = y + h / 2;
        FillRect(canvas, paint, x + 1, seamY, w - 2, 1, MasterPalette.FabricCream);
        FillRect(canvas, paint, x + 2, y + h - 2, w - 4, 1, MasterPalette.ShadowDeep);

        // Brass center button tuft.
        int cx = x + w / 2;
        FillRect(canvas, paint, cx - 1, seamY - 1, 2, 2, MasterPalette.Outline);
        FillRect(canvas, paint, cx - 1, seamY - 1, 1, 1, MasterPalette.BrassGold);
    }

    private static void DrawFloorGardenLantern(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int cx = b.X + b.Width / 2;
        int bottomY = b.Y + b.Height;

        // Cast-iron base plate flush on floor.
        DrawOutlinedRect(canvas, paint, cx - 6, bottomY - 3, 12, 3, MasterPalette.IronDark);
        FillRect(canvas, paint, cx - 5, bottomY - 2, 10, 1, MasterPalette.IronMid);

        // Short neck pedestal if slot is tall enough.
        int glassBottomY = bottomY - 3;
        if (b.Height >= 24)
        {
            FillRect(canvas, paint, cx - 2, bottomY - 6, 4, 3, MasterPalette.Outline);
            FillRect(canvas, paint, cx - 1, bottomY - 5, 2, 2, MasterPalette.IronMid);
            glassBottomY = bottomY - 6;
        }

        // Amber glowing glass chamber.
        int glassH = Math.Clamp(b.Height - 13, 7, 10);
        int glassY = glassBottomY - glassH;
        DrawOutlinedRect(canvas, paint, cx - 5, glassY, 10, glassH, MasterPalette.LampAmber);
        FillRect(canvas, paint, cx - 3, glassY + 2, 6, Math.Max(3, glassH - 4), MasterPalette.LampGlow);
        FillRect(canvas, paint, cx - 1, glassY + 3, 2, Math.Max(2, glassH - 6), MasterPalette.LampCore);
        // Side iron mullion ribs.
        FillRect(canvas, paint, cx - 4, glassY + 1, 1, glassH - 2, MasterPalette.IronDark);
        FillRect(canvas, paint, cx + 3, glassY + 1, 1, glassH - 2, MasterPalette.IronDark);

        // Peaked lantern cap and brass ring.
        DrawOutlinedRect(canvas, paint, cx - 6, glassY - 2, 12, 3, MasterPalette.IronDark);
        FillRect(canvas, paint, cx - 4, glassY - 3, 8, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx - 3, glassY - 2, 6, 1, MasterPalette.IronMid);
        if (glassY - 5 >= b.Y)
        {
            FillRect(canvas, paint, cx - 1, glassY - 5, 2, 2, MasterPalette.BrassGold);
        }
    }

    private static void DrawTableCeramicMug(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int bottomY = b.Y + b.Height;
        int mugW = 10;
        int mugH = 9;
        int mugX = b.X + (b.Width - (mugW + 2)) / 2;
        int mugY = bottomY - mugH;

        // Ceramic handle on the right.
        FillRect(canvas, paint, mugX + mugW - 1, mugY + 2, 3, 5, MasterPalette.Outline);
        FillRect(canvas, paint, mugX + mugW - 1, mugY + 3, 2, 3, MasterPalette.FabricCream);

        // Main ceramic body with coral stripe & warm coffee rim.
        DrawOutlinedRect(canvas, paint, mugX, mugY, mugW, mugH, MasterPalette.FabricCream);
        FillRect(canvas, paint, mugX + 1, mugY + 1, mugW - 2, 2, MasterPalette.WoodEspresso);
        FillRect(canvas, paint, mugX + 1, mugY + 4, mugW - 2, 2, MasterPalette.FabricCoral);
        FillRect(canvas, paint, mugX + 1, mugY + 3, 2, mugH - 4, MasterPalette.WallHighlight);

        // Delicate rising steam curls above the rim.
        if (mugY >= b.Y + 4)
        {
            FillRect(canvas, paint, mugX + 3, mugY - 2, 1, 2, MasterPalette.WallHighlight);
            FillRect(canvas, paint, mugX + 4, mugY - 4, 1, 2, MasterPalette.WallCream);
            FillRect(canvas, paint, mugX + 7, mugY - 3, 1, 2, MasterPalette.WallHighlight);
        }
    }

    private static void DrawTableCandleJar(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int bottomY = b.Y + b.Height;
        int jarW = 10;
        int jarH = 8;
        int jarX = b.X + (b.Width - jarW) / 2;
        int jarY = bottomY - jarH;

        // Sage aroma jar with brass label band & cream wax rim.
        DrawOutlinedRect(canvas, paint, jarX, jarY, jarW, jarH, MasterPalette.FabricSage);
        FillRect(canvas, paint, jarX + 1, jarY + 1, jarW - 2, 2, MasterPalette.WallHighlight);
        FillRect(canvas, paint, jarX + 2, jarY + 4, jarW - 4, 2, MasterPalette.BrassGold);

        // Wick and warm flickering flame.
        int cx = jarX + jarW / 2;
        FillRect(canvas, paint, cx, jarY - 1, 1, 1, MasterPalette.Outline);
        if (jarY >= b.Y + 5)
        {
            FillRect(canvas, paint, cx - 1, jarY - 4, 3, 3, MasterPalette.LampAmber);
            FillRect(canvas, paint, cx, jarY - 5, 1, 1, MasterPalette.LampGlow);
            FillRect(canvas, paint, cx, jarY - 3, 1, 2, MasterPalette.LampCore);
        }
    }

    private static void DrawTableMiniSucculent(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int bottomY = b.Y + b.Height;
        int potW = 12;
        int potH = 6;
        int potX = b.X + (b.Width - potW) / 2;
        int potY = bottomY - potH;

        // Compact rosette succulent crown sitting cleanly inside pot rim.
        int cx = b.X + b.Width / 2;
        FillRect(canvas, paint, cx - 5, potY - 3, 10, 4, MasterPalette.Outline);
        FillRect(canvas, paint, cx - 3, potY - 5, 6, 3, MasterPalette.Outline);
        FillRect(canvas, paint, cx - 4, potY - 2, 8, 2, MasterPalette.GardenDark);
        FillRect(canvas, paint, cx - 3, potY - 3, 6, 2, MasterPalette.GardenGreen);
        FillRect(canvas, paint, cx - 2, potY - 4, 4, 2, MasterPalette.GardenLeaf);

        // Low terracotta planter pot.
        DrawOutlinedRect(canvas, paint, potX - 1, potY, potW + 2, 3, MasterPalette.FabricCoral);
        DrawOutlinedRect(canvas, paint, potX, potY + 2, potW, potH - 2, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, potX + 2, potY + 3, 2, Math.Max(1, potH - 4), MasterPalette.FabricCoral);
    }

    private static void DrawTableTeaSet(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int bottomY = b.Y + b.Height;
        int trayW = Math.Min(b.Width - 1, 18);
        int trayX = b.X + (b.Width - trayW) / 2;
        int trayY = bottomY - 3;

        // Wooden serving tray flush on surface.
        DrawOutlinedRect(canvas, paint, trayX, trayY, trayW, 3, MasterPalette.WoodMid);

        // Plump cream ceramic teapot on the left half of tray.
        int potX = trayX + 2;
        int potY = trayY - 6;
        FillRect(canvas, paint, potX - 2, potY + 2, 2, 2, MasterPalette.Outline);
        FillRect(canvas, paint, potX - 1, potY + 2, 1, 1, MasterPalette.FabricCream);
        DrawOutlinedRect(canvas, paint, potX, potY, 8, 7, MasterPalette.FabricCream);
        FillRect(canvas, paint, potX + 2, potY - 1, 4, 2, MasterPalette.Outline);
        FillRect(canvas, paint, potX + 3, potY, 2, 1, MasterPalette.FabricSage);
        FillRect(canvas, paint, potX + 1, potY + 3, 6, 1, MasterPalette.FabricSage);
        FillRect(canvas, paint, potX + 1, potY + 1, 2, 2, MasterPalette.WallHighlight);

        // Matching teacup on the right side of tray.
        int cupX = trayX + trayW - 6;
        int cupY = trayY - 4;
        if (cupX >= potX + 8)
        {
            DrawOutlinedRect(canvas, paint, cupX, cupY, 5, 5, MasterPalette.WallHighlight);
            FillRect(canvas, paint, cupX + 1, cupY + 1, 3, 1, MasterPalette.WoodEspresso);
        }
    }

    private static void DrawLeafCluster(SKCanvas canvas, SKPaint paint, int x, int y, int width, int height)
    {
        if (width < 4 || height < 4)
        {
            return;
        }

        FillRect(canvas, paint, x + 2, y, width - 4, height, MasterPalette.Outline);
        FillRect(canvas, paint, x, y + 2, width, height - 3, MasterPalette.Outline);
        FillRect(canvas, paint, x + 1, y + 3, width - 2, height - 5, MasterPalette.GardenDark);
        FillRect(canvas, paint, x + 3, y + 1, width - 6, height - 3, MasterPalette.GardenGreen);
        FillRect(canvas, paint, x + 3, y + 2, Math.Max(2, width - 7), 2, MasterPalette.GardenLeaf);
    }

    private static void DrawOutlinedRect(SKCanvas canvas, SKPaint paint, int x, int y, int width, int height, SKColor fill)
    {
        FillRect(canvas, paint, x, y, width, height, MasterPalette.Outline);
        if (width > 2 && height > 2)
        {
            FillRect(canvas, paint, x + 1, y + 1, width - 2, height - 2, fill);
        }
    }

    private static void FillRect(SKCanvas canvas, SKPaint paint, int x, int y, int width, int height, SKColor color)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        paint.Color = color;
        canvas.DrawRect(SKRect.Create(x, y, width, height), paint);
    }
}
