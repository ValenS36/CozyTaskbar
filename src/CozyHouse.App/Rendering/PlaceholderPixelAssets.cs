using System.Text;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Procedural pixel-art drawing routines for room shells, furniture hotspots,
/// the original chibi resident, particles, and pixel speech bubbles.
/// All shapes snap to integer pixels with anti-aliasing disabled and 1 px outlines.
/// </summary>
public static class PlaceholderPixelAssets
{
    public static void DrawHouseShell(SKCanvas canvas, SKPaint paint, RoomId room)
    {
        if (room == RoomId.Garden)
        {
            DrawGardenShell(canvas, paint);
            return;
        }

        const int left = HouseStateEngine.RoomLeftX;       // 8
        const int right = HouseStateEngine.RoomRightX;     // 332 (exclusive)
        const int width = right - left;                    // 324
        const int roofTop = HouseStateEngine.RoofTopY;     // 12
        const int floorY = HouseStateEngine.FloorY;        // 90

        // Beveled terracotta roof silhouette (stays strictly inside x = 8..331, y = 12..18).
        FillRect(canvas, paint, left + 4, roofTop, width - 8, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 2, roofTop + 1, width - 4, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 3, roofTop + 1, width - 6, 1, MasterPalette.RoofHighlight);
        FillRect(canvas, paint, left, roofTop + 2, width, 5, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, roofTop + 2, width - 2, 4, MasterPalette.RoofTerracotta);
        FillRect(canvas, paint, left + 1, roofTop + 2, width - 2, 1, MasterPalette.RoofHighlight);

        // Staggered roof tile texture clamped inside interior tile band.
        for (int tx = left + 4; tx < right - 4; tx += 12)
        {
            int highlightW = Math.Min(5, right - 1 - tx);
            if (highlightW > 0)
            {
                FillRect(canvas, paint, tx, roofTop + 4, highlightW, 1, MasterPalette.RoofHighlight);
            }

            if (tx + 5 < right - 1)
            {
                FillRect(canvas, paint, tx + 5, roofTop + 3, 1, 3, MasterPalette.RoofSlateDark);
            }

            int slateW = Math.Min(4, right - 1 - (tx + 6));
            if (slateW > 0)
            {
                FillRect(canvas, paint, tx + 6, roofTop + 5, slateW, 1, MasterPalette.RoofSlateDark);
            }
        }

        // Ceiling cornice beam.
        FillRect(canvas, paint, left, roofTop + 6, width, 3, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, roofTop + 7, width - 2, 1, MasterPalette.WoodEspresso);
        FillRect(canvas, paint, left + 1, roofTop + 8, width - 2, 1, MasterPalette.WoodMid);

        // Interior warm plaster back wall (x = 16..323, y = 21..89).
        const int innerLeft = left + 8;    // 16
        const int innerWidth = width - 16; // 308
        FillRect(canvas, paint, innerLeft, roofTop + 9, innerWidth, floorY - (roofTop + 9), MasterPalette.WallWarm);

        // Subtle wallpaper stripes & ceiling shadow.
        for (int wx = innerLeft + 6; wx < innerLeft + innerWidth; wx += 14)
        {
            FillRect(canvas, paint, wx, roofTop + 9, 4, 44, MasterPalette.WallCream);
        }
        FillRect(canvas, paint, innerLeft, roofTop + 9, innerWidth, 2, MasterPalette.WallShadow);
        FillRect(canvas, paint, innerLeft, roofTop + 11, innerWidth, 1, MasterPalette.WallWarm);

        // Dark walnut wainscoting dado rail (y = 64..89).
        FillRect(canvas, paint, innerLeft, 64, innerWidth, 1, MasterPalette.Outline);
        FillRect(canvas, paint, innerLeft, 65, innerWidth, 1, MasterPalette.WoodHighlight);
        FillRect(canvas, paint, innerLeft, 66, innerWidth, 1, MasterPalette.WoodMid);
        FillRect(canvas, paint, innerLeft, 67, innerWidth, 1, MasterPalette.Outline);
        FillRect(canvas, paint, innerLeft, 68, innerWidth, floorY - 68, MasterPalette.WoodDark);

        for (int px = innerLeft + 4; px + 16 <= innerLeft + innerWidth - 2; px += 22)
        {
            FillRect(canvas, paint, px, 70, 16, 17, MasterPalette.WoodEspresso);
            FillRect(canvas, paint, px + 1, 71, 14, 15, MasterPalette.WoodMid);
            FillRect(canvas, paint, px + 2, 72, 12, 13, MasterPalette.WoodDark);
            FillRect(canvas, paint, px + 2, 72, 12, 1, MasterPalette.WoodWarm);
        }

        // Baseboard strip right above floor line.
        FillRect(canvas, paint, innerLeft, floorY - 3, innerWidth, 1, MasterPalette.WoodHighlight);
        FillRect(canvas, paint, innerLeft, floorY - 2, innerWidth, 2, MasterPalette.WoodEspresso);

        // Left & right structural walnut wall pillars.
        DrawWallPillar(canvas, paint, left, roofTop + 8, floorY - (roofTop + 8), isLeft: true);
        DrawWallPillar(canvas, paint, right - 8, roofTop + 8, floorY - (roofTop + 8), isLeft: false);

        // Warm wooden plank floor slab + taskbar foundation beam (y = 90..109).
        FillRect(canvas, paint, left, floorY, width, 20, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, floorY, width - 2, 1, MasterPalette.ShadowDeep);
        FillRect(canvas, paint, left + 1, floorY + 1, width - 2, 2, MasterPalette.WoodLight);
        FillRect(canvas, paint, left + 1, floorY + 3, width - 2, 7, MasterPalette.WoodMid);

        // Plank horizontal grain and staggered seams.
        FillRect(canvas, paint, left + 1, floorY + 4, width - 2, 1, MasterPalette.WoodWarm);
        FillRect(canvas, paint, left + 1, floorY + 6, width - 2, 1, MasterPalette.WoodEspresso);
        FillRect(canvas, paint, left + 1, floorY + 7, width - 2, 1, MasterPalette.WoodLight);
        FillRect(canvas, paint, left + 1, floorY + 9, width - 2, 1, MasterPalette.WoodDark);

        for (int fx = left + 12; fx < right - 6; fx += 26)
        {
            FillRect(canvas, paint, fx, floorY + 1, 1, 5, MasterPalette.WoodEspresso);
            if (fx + 13 < right - 1)
            {
                FillRect(canvas, paint, fx + 13, floorY + 7, 1, 3, MasterPalette.WoodEspresso);
            }
        }

        // Solid foundation lip resting flush on the taskbar.
        FillRect(canvas, paint, left + 1, floorY + 10, width - 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, floorY + 11, width - 2, 7, MasterPalette.WoodDark);
        FillRect(canvas, paint, left + 1, floorY + 11, width - 2, 1, MasterPalette.WoodWarm);
        FillRect(canvas, paint, left + 1, floorY + 17, width - 2, 1, MasterPalette.ShadowDeep);

        for (int bx = left + 22; bx < right - 12; bx += 36)
        {
            FillRect(canvas, paint, bx, floorY + 12, 4, 5, MasterPalette.WoodEspresso);
            FillRect(canvas, paint, bx + 1, floorY + 13, 2, 3, MasterPalette.WoodMid);
        }
    }

    public static void DrawRoomBackdrop(SKCanvas canvas, SKPaint paint, RoomId room)
    {
        switch (room)
        {
            case RoomId.Kitchen:
                DrawKitchenBackdrop(canvas, paint);
                break;
            case RoomId.Living:
                DrawLivingBackdrop(canvas, paint);
                break;
            case RoomId.Bedroom:
                DrawBedroomBackdrop(canvas, paint);
                break;
            case RoomId.Garden:
                DrawGardenBackdrop(canvas, paint);
                break;
        }
    }

    public static void DrawFurnitureHotspot(
        SKCanvas canvas,
        SKPaint paint,
        FurnitureHotspot hotspot,
        CharacterFsmState characterState,
        bool isCharacterInRoom)
    {
        switch (hotspot.Id)
        {
            case "stove":
                DrawStove(canvas, paint, hotspot.Bounds, isCharacterInRoom && characterState == CharacterFsmState.Cook);
                break;
            case "dining_table":
                DrawDiningTable(canvas, paint, hotspot.Bounds);
                break;
            case "sofa":
                DrawSofa(canvas, paint, hotspot.Bounds);
                break;
            case "note_board":
                DrawNoteBoard(canvas, paint, hotspot.Bounds);
                break;
            case "bookshelf":
                DrawBookshelf(canvas, paint, hotspot.Bounds);
                break;
            case "wall_clock":
                DrawWallClock(canvas, paint, hotspot.Bounds);
                break;
            case "study_desk":
                DrawStudyDesk(canvas, paint, hotspot.Bounds, isCharacterInRoom && characterState == CharacterFsmState.Study);
                break;
            case "bed":
                DrawBed(canvas, paint, hotspot.Bounds);
                break;
            case "garden_plants":
                DrawGardenPlants(canvas, paint, hotspot.Bounds);
                break;
            default:
                DrawOutlinedRect(
                    canvas,
                    paint,
                    hotspot.Bounds.X,
                    hotspot.Bounds.Y,
                    hotspot.Bounds.Width,
                    hotspot.Bounds.Height,
                    MasterPalette.WoodMid);
                break;
        }
    }

    public static void DrawCharacter(
        SKCanvas canvas,
        SKPaint paint,
        float posX,
        int floorY,
        CharacterFsmState state,
        ProceduralPose pose)
    {
        int anchorX = (int)MathF.Round(posX);
        int anchorY = floorY + (int)MathF.Round(pose.OffsetY);
        float facing = pose.FacingRight ? 1f : -1f;

        // Ground contact shadow stays anchored directly on the floor plane.
        FillRect(canvas, paint, anchorX - 7, floorY - 1, 14, 2, MasterPalette.Outline.WithAlpha(110));

        canvas.Save();
        canvas.Translate(anchorX, anchorY);
        if (MathF.Abs(pose.TiltDegrees) > 0.05f)
        {
            canvas.RotateDegrees(pose.TiltDegrees);
        }

        canvas.Scale(facing * pose.ScaleX, pose.ScaleY);

        int leftLegOffset = state == CharacterFsmState.Walk && pose.TiltDegrees > 0.4f ? -1 : 0;
        int rightLegOffset = state == CharacterFsmState.Walk && pose.TiltDegrees < -0.4f ? -1 : 0;

        // Shoes & legs (y = -4..-1).
        FillRect(canvas, paint, -5, -4 + leftLegOffset, 4, 4, MasterPalette.Outline);
        FillRect(canvas, paint, -4, -3 + leftLegOffset, 2, 2, MasterPalette.WoodEspresso);
        FillRect(canvas, paint, 1, -4 + rightLegOffset, 4, 4, MasterPalette.Outline);
        FillRect(canvas, paint, 2, -3 + rightLegOffset, 2, 2, MasterPalette.WoodEspresso);

        // Original cozy cafe dress + cream pinafore apron (y = -13..-3).
        FillRect(canvas, paint, -7, -13, 14, 10, MasterPalette.Outline);
        FillRect(canvas, paint, -6, -12, 12, 8, MasterPalette.CharacterDress);
        FillRect(canvas, paint, -4, -10, 8, 6, MasterPalette.FabricCream);
        FillRect(canvas, paint, -5, -12, 10, 2, MasterPalette.FabricCream);
        FillRect(canvas, paint, -2, -12, 4, 2, MasterPalette.FabricSage);
        FillRect(canvas, paint, -6, -5, 12, 1, MasterPalette.RoofHighlight);

        // Arms & subtle activity prop.
        FillRect(canvas, paint, -8, -11, 2, 6, MasterPalette.Outline);
        FillRect(canvas, paint, -7, -10, 1, 3, MasterPalette.CharacterDress);
        FillRect(canvas, paint, -7, -7, 1, 1, MasterPalette.SkinBase);

        if (state == CharacterFsmState.Talk)
        {
            // Cheerful wave.
            FillRect(canvas, paint, 6, -15, 3, 6, MasterPalette.Outline);
            FillRect(canvas, paint, 7, -14, 1, 3, MasterPalette.SkinBase);
            FillRect(canvas, paint, 7, -11, 1, 2, MasterPalette.CharacterDress);
        }
        else
        {
            FillRect(canvas, paint, 6, -11, 2, 6, MasterPalette.Outline);
            FillRect(canvas, paint, 6, -10, 1, 3, MasterPalette.CharacterDress);
            FillRect(canvas, paint, 6, -7, 1, 1, MasterPalette.SkinBase);
        }

        DrawCharacterProp(canvas, paint, state);

        // Chibi head silhouette with warm espresso bob hair & cream bow (y = -26..-13).
        FillRect(canvas, paint, -7, -25, 14, 12, MasterPalette.Outline);
        FillRect(canvas, paint, -6, -26, 12, 2, MasterPalette.Outline);
        FillRect(canvas, paint, -8, -23, 2, 9, MasterPalette.Outline);
        FillRect(canvas, paint, 6, -23, 2, 9, MasterPalette.Outline);

        // Hair base & warm crown highlight.
        FillRect(canvas, paint, -6, -25, 12, 11, MasterPalette.CharacterHair);
        FillRect(canvas, paint, -7, -23, 14, 8, MasterPalette.CharacterHair);
        FillRect(canvas, paint, -4, -24, 5, 1, MasterPalette.WoodMid);
        FillRect(canvas, paint, -3, -23, 2, 1, MasterPalette.WoodLight);

        // Cream hair ribbon clip.
        FillRect(canvas, paint, 2, -25, 4, 2, MasterPalette.FabricCream);
        FillRect(canvas, paint, 3, -24, 2, 1, MasterPalette.FabricCoral);

        // Face skin window.
        FillRect(canvas, paint, -5, -20, 10, 7, MasterPalette.SkinBase);
        FillRect(canvas, paint, -4, -21, 8, 1, MasterPalette.SkinBase);
        // Side hair bangs framing face.
        FillRect(canvas, paint, -5, -21, 2, 2, MasterPalette.CharacterHair);
        FillRect(canvas, paint, 3, -21, 2, 2, MasterPalette.CharacterHair);
        FillRect(canvas, paint, -1, -21, 2, 1, MasterPalette.CharacterHair);

        // Eyes & rosy cheeks.
        if (state == CharacterFsmState.Sleep)
        {
            FillRect(canvas, paint, -4, -17, 3, 1, MasterPalette.Outline);
            FillRect(canvas, paint, 1, -17, 3, 1, MasterPalette.Outline);
        }
        else if (state == CharacterFsmState.Talk)
        {
            // Happy curved eyes.
            FillRect(canvas, paint, -3, -18, 2, 1, MasterPalette.Outline);
            FillRect(canvas, paint, 2, -18, 2, 1, MasterPalette.Outline);
            FillRect(canvas, paint, -4, -17, 1, 1, MasterPalette.Outline);
            FillRect(canvas, paint, 4, -17, 1, 1, MasterPalette.Outline);
        }
        else
        {
            FillRect(canvas, paint, -3, -18, 2, 2, MasterPalette.Outline);
            FillRect(canvas, paint, 2, -18, 2, 2, MasterPalette.Outline);
            FillRect(canvas, paint, -3, -18, 1, 1, MasterPalette.WallHighlight);
            FillRect(canvas, paint, 2, -18, 1, 1, MasterPalette.WallHighlight);
        }

        FillRect(canvas, paint, -5, -16, 2, 1, MasterPalette.FabricCoral);
        FillRect(canvas, paint, 3, -16, 2, 1, MasterPalette.FabricCoral);
        FillRect(canvas, paint, 0, -15, 1, 1, MasterPalette.WoodMid);

        canvas.Restore();
    }

    public static void DrawParticles(
        SKCanvas canvas,
        SKPaint paint,
        float characterPosX,
        int floorY,
        IReadOnlyList<ParticleSnapshot> particles)
    {
        for (int i = 0; i < particles.Count; i++)
        {
            ParticleSnapshot p = particles[i];
            int px = (int)MathF.Round(characterPosX + p.OffsetX);
            int py = (int)MathF.Round(floorY + p.OffsetY);
            byte alpha = (byte)Math.Clamp((int)(p.LifeRatio * 255f), 0, 255);
            if (alpha < 16)
            {
                continue;
            }

            if (px < HouseStateEngine.RoomLeftX + 1 || px >= HouseStateEngine.RoomRightX - 5)
            {
                continue;
            }

            if (py < HouseStateEngine.RoofTopY + 1 || py >= ScreenBoundsClamp.VirtualHeight - 2)
            {
                continue;
            }

            switch (p.Kind)
            {
                case ParticleKind.Zzz:
                    DrawZzzGlyph(canvas, paint, px, py, alpha);
                    break;
                case ParticleKind.Steam:
                    FillRect(canvas, paint, px, py, 3, 2, MasterPalette.WallHighlight.WithAlpha(alpha));
                    FillRect(canvas, paint, px + 1, py - 1, 2, 1, MasterPalette.WallCream.WithAlpha(alpha));
                    break;
                case ParticleKind.Heart:
                    DrawHeartGlyph(canvas, paint, px, py, alpha);
                    break;
                case ParticleKind.Sparkle:
                    FillRect(canvas, paint, px + 1, py, 1, 3, MasterPalette.LampCore.WithAlpha(alpha));
                    FillRect(canvas, paint, px, py + 1, 3, 1, MasterPalette.LampGlow.WithAlpha(alpha));
                    FillRect(canvas, paint, px + 1, py + 1, 1, 1, MasterPalette.WallHighlight.WithAlpha(alpha));
                    break;
                case ParticleKind.WaterDrop:
                    FillRect(canvas, paint, px, py + 1, 2, 2, MasterPalette.WindowSky.WithAlpha(alpha));
                    FillRect(canvas, paint, px, py, 1, 1, MasterPalette.WindowSkyLight.WithAlpha(alpha));
                    break;
            }
        }
    }

    public const int MaxSpeechBubbleChars = 34;

    public static string TruncateSpeechBubbleText(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(rawText.Length, MaxSpeechBubbleChars + 8));
        bool previousWasSpace = false;

        foreach (char ch in rawText.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    sb.Append(' ');
                    previousWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }

        string normalized = sb.ToString().Trim();
        if (normalized.Length <= MaxSpeechBubbleChars)
        {
            return normalized;
        }

        int cutLength = MaxSpeechBubbleChars - 1;
        while (cutLength > 0 && char.IsWhiteSpace(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        if (cutLength > 0 && char.IsHighSurrogate(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        return cutLength == 0
            ? "…"
            : string.Concat(normalized.AsSpan(0, cutLength), "…");
    }

    public static void DrawSpeechBubble(
        SKCanvas canvas,
        SKPaint paint,
        SKFont font,
        float anchorX,
        int anchorY,
        string rawText)
    {
        string displayText = TruncateSpeechBubbleText(rawText);
        if (displayText.Length == 0)
        {
            return;
        }

        const int maxBubbleWidth = 232;
        const int horizontalPadding = 12;
        const int maxTextWidth = maxBubbleWidth - horizontalPadding;

        float measured = font.MeasureText(displayText, paint);
        if (measured > maxTextWidth)
        {
            string baseText = displayText.EndsWith('…')
                ? displayText[..^1]
                : displayText;
            int trimLen = baseText.Length;
            while (trimLen > 0)
            {
                trimLen--;
                while (trimLen > 0 && char.IsWhiteSpace(baseText[trimLen - 1]))
                {
                    trimLen--;
                }

                if (trimLen > 0 && char.IsHighSurrogate(baseText[trimLen - 1]))
                {
                    trimLen--;
                }

                string candidate = trimLen == 0
                    ? "…"
                    : string.Concat(baseText.AsSpan(0, trimLen), "…");
                float candidateWidth = font.MeasureText(candidate, paint);
                if (candidateWidth <= maxTextWidth || trimLen == 0)
                {
                    displayText = candidate;
                    measured = candidateWidth;
                    break;
                }
            }
        }

        int bubbleWidth = Math.Clamp((int)MathF.Ceiling(measured) + horizontalPadding, 30, maxBubbleWidth);
        const int bubbleHeight = 16;
        const int hamburgerAvoidBottomY = 36;
        const int hamburgerAvoidMaxRightX = 300;

        int top = Math.Clamp(anchorY - bubbleHeight - 5, 2, HouseStateEngine.FloorY - 34);

        // Clamp strictly inside room horizontal bounds so outer click-through margins stay alpha == 0,
        // and keep the right edge clear of the top-right HamburgerButton when top < 36.
        int minLeft = HouseStateEngine.RoomLeftX + 2;
        int maxRight = top < hamburgerAvoidBottomY
            ? Math.Min(HouseStateEngine.RoomRightX - 2, hamburgerAvoidMaxRightX)
            : HouseStateEngine.RoomRightX - 2;
        int maxLeft = maxRight - bubbleWidth;
        int left = Math.Clamp((int)MathF.Round(anchorX - bubbleWidth / 2f), minLeft, Math.Max(minLeft, maxLeft));

        // Soft drop shadow + crisp 1 px dark espresso border + parchment fill.
        FillRect(canvas, paint, left + 1, top + 1, bubbleWidth, bubbleHeight, MasterPalette.ShadowDeep.WithAlpha(90));
        DrawOutlinedRect(canvas, paint, left, top, bubbleWidth, bubbleHeight, MasterPalette.WallHighlight);
        FillRect(canvas, paint, left + 1, top + bubbleHeight - 2, bubbleWidth - 2, 1, MasterPalette.WallCream);

        // Downward pointer tail clamped inside bubble width.
        int tailX = Math.Clamp((int)MathF.Round(anchorX), left + 5, left + bubbleWidth - 6);
        FillRect(canvas, paint, tailX - 2, top + bubbleHeight - 1, 5, 2, MasterPalette.WallHighlight);
        FillRect(canvas, paint, tailX - 2, top + bubbleHeight, 1, 2, MasterPalette.Outline);
        FillRect(canvas, paint, tailX + 2, top + bubbleHeight, 1, 2, MasterPalette.Outline);
        FillRect(canvas, paint, tailX - 1, top + bubbleHeight + 1, 3, 1, MasterPalette.WallHighlight);
        FillRect(canvas, paint, tailX, top + bubbleHeight + 2, 1, 1, MasterPalette.Outline);

        // Clip text strictly inside the bubble interior so wide glyph overhangs never escape.
        canvas.Save();
        canvas.ClipRect(new SKRect(left + 2, top + 1, left + bubbleWidth - 2, top + bubbleHeight - 1));
        paint.Color = MasterPalette.Outline;
        canvas.DrawText(displayText, left + 6, top + 11, SKTextAlign.Left, font, paint);
        canvas.Restore();
    }

    private static void DrawGardenShell(SKCanvas canvas, SKPaint paint)
    {
        const int left = HouseStateEngine.RoomLeftX;       // 8
        const int right = HouseStateEngine.RoomRightX;     // 332 (exclusive)
        const int width = right - left;                    // 324
        const int roofTop = HouseStateEngine.RoofTopY;     // 12
        const int floorY = HouseStateEngine.FloorY;        // 90

        // Sky courtyard backdrop inside x = 16..323, y = 19..89.
        const int innerLeft = left + 8;
        const int innerWidth = width - 16;
        FillRect(canvas, paint, innerLeft, roofTop + 7, innerWidth, 18, MasterPalette.WindowSkyDeep);
        FillRect(canvas, paint, innerLeft, roofTop + 25, innerWidth, 24, MasterPalette.WindowSky);
        FillRect(canvas, paint, innerLeft, roofTop + 49, innerWidth, floorY - (roofTop + 49), MasterPalette.WindowSkyLight);

        // Wooden pergola beam header (beveled silhouette matching house footprint).
        FillRect(canvas, paint, left + 4, roofTop, width - 8, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 2, roofTop + 1, width - 4, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 3, roofTop + 1, width - 6, 1, MasterPalette.WoodHighlight);
        FillRect(canvas, paint, left, roofTop + 2, width, 5, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, roofTop + 2, width - 2, 4, MasterPalette.WoodMid);
        FillRect(canvas, paint, left + 1, roofTop + 2, width - 2, 1, MasterPalette.WoodHighlight);

        for (int rx = left + 14; rx < right - 12; rx += 22)
        {
            FillRect(canvas, paint, rx, roofTop + 3, 6, 3, MasterPalette.WoodDark);
            FillRect(canvas, paint, rx + 1, roofTop + 3, 4, 1, MasterPalette.WoodLight);
        }

        FillRect(canvas, paint, left, roofTop + 6, width, 2, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, roofTop + 7, width - 2, 1, MasterPalette.WoodEspresso);

        // Left & right trellis timber posts.
        DrawWallPillar(canvas, paint, left, roofTop + 7, floorY - (roofTop + 7), isLeft: true);
        DrawWallPillar(canvas, paint, right - 8, roofTop + 7, floorY - (roofTop + 7), isLeft: false);

        // Cozy stone garden patio + retaining wooden curb (y = 90..109).
        FillRect(canvas, paint, left, floorY, width, 20, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, floorY, width - 2, 1, MasterPalette.GardenDark);
        FillRect(canvas, paint, left + 1, floorY + 1, width - 2, 9, MasterPalette.GardenSoil);

        // Mossy flagstone path across the terrace (ensuring solid alpha at y = 95).
        for (int sx = left + 8; sx < right - 18; sx += 24)
        {
            int slabW = Math.Min(18, right - 1 - sx);
            FillRect(canvas, paint, sx, floorY + 1, slabW, 4, MasterPalette.WallShadow);
            if (slabW > 2)
            {
                FillRect(canvas, paint, sx + 1, floorY + 2, slabW - 2, 2, MasterPalette.WallWarm);
            }

            int stoneX = sx + 10;
            int stoneW = Math.Min(16, right - 1 - stoneX);
            if (stoneW > 2)
            {
                FillRect(canvas, paint, stoneX, floorY + 6, stoneW, 3, MasterPalette.IronMid);
                FillRect(canvas, paint, stoneX + 1, floorY + 6, stoneW - 2, 1, MasterPalette.WallShadow);
            }
        }

        // Retaining walnut terrace edge.
        FillRect(canvas, paint, left + 1, floorY + 10, width - 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, left + 1, floorY + 11, width - 2, 7, MasterPalette.WoodDark);
        FillRect(canvas, paint, left + 1, floorY + 11, width - 2, 1, MasterPalette.WoodLight);
        FillRect(canvas, paint, left + 1, floorY + 17, width - 2, 1, MasterPalette.ShadowDeep);
    }

    private static void DrawWallPillar(SKCanvas canvas, SKPaint paint, int x, int y, int height, bool isLeft)
    {
        FillRect(canvas, paint, x, y, 8, height, MasterPalette.Outline);
        FillRect(canvas, paint, x + 1, y, 6, height, MasterPalette.WoodDark);
        int highlightX = isLeft ? x + 5 : x + 2;
        FillRect(canvas, paint, highlightX, y, 1, height, MasterPalette.WoodMid);
        FillRect(canvas, paint, isLeft ? x + 6 : x + 1, y, 1, height, MasterPalette.ShadowDeep);
    }

    private static void DrawKitchenBackdrop(SKCanvas canvas, SKPaint paint)
    {
        // Ceramic tile backsplash behind the stove zone.
        DrawOutlinedRect(canvas, paint, 38, 44, 72, 22, MasterPalette.WallHighlight);
        for (int ty = 46; ty < 65; ty += 5)
        {
            FillRect(canvas, paint, 39, ty, 70, 1, MasterPalette.WallShadow);
            int offset = ((ty - 46) / 5 % 2) * 5;
            for (int tx = 44 + offset; tx < 108; tx += 10)
            {
                FillRect(canvas, paint, tx, ty, 1, 5, MasterPalette.WallShadow);
            }
        }

        // Floating spice & mug shelf between stove and dining table.
        DrawOutlinedRect(canvas, paint, 118, 34, 62, 5, MasterPalette.WoodMid);
        FillRect(canvas, paint, 119, 35, 60, 1, MasterPalette.WoodHighlight);
        DrawOutlinedRect(canvas, paint, 124, 28, 7, 7, MasterPalette.FabricTerracotta);
        DrawOutlinedRect(canvas, paint, 134, 30, 6, 5, MasterPalette.FabricCream);
        DrawOutlinedRect(canvas, paint, 144, 27, 8, 8, MasterPalette.FabricSage);
        DrawOutlinedRect(canvas, paint, 158, 29, 7, 6, MasterPalette.BrassGold);
        DrawOutlinedRect(canvas, paint, 168, 30, 6, 5, MasterPalette.WallHighlight);

        // Warm cafe window above dining table.
        DrawCozyWindow(canvas, paint, 200, 24, 66, 26);

        // Pendant lamps positioned in open wall gaps so they never block the shelf or window.
        DrawPendantLamp(canvas, paint, 74, 21, 7);
        DrawPendantLamp(canvas, paint, 190, 21, 9);
        DrawPendantLamp(canvas, paint, 294, 21, 9);

        // Cozy floor runner mat near center.
        FillRect(canvas, paint, 116, 92, 62, 6, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, 118, 93, 58, 4, MasterPalette.FabricCream);
        FillRect(canvas, paint, 120, 94, 54, 2, MasterPalette.FabricTerracotta);

        // Small terracotta herb pot near right wall.
        DrawMiniPottedPlant(canvas, paint, 294, 78);
    }

    private static void DrawLivingBackdrop(SKCanvas canvas, SKPaint paint)
    {
        // Warm cafe window behind the sofa.
        DrawCozyWindow(canvas, paint, 66, 24, 68, 28);

        // Subtle bunting / warm string lights along ceiling.
        FillRect(canvas, paint, 20, 23, 296, 1, MasterPalette.WoodEspresso);
        for (int lx = 36; lx < 306; lx += 30)
        {
            FillRect(canvas, paint, lx, 24, 2, 2, MasterPalette.LampGlow);
            FillRect(canvas, paint, lx - 1, 23, 4, 4, MasterPalette.LampGlow.WithAlpha(42));
        }

        // Tall warm floor lamp between sofa and note board.
        FillRect(canvas, paint, 168, 46, 3, 44, MasterPalette.Outline);
        FillRect(canvas, paint, 169, 47, 1, 42, MasterPalette.BrassGold);
        FillRect(canvas, paint, 164, 87, 11, 3, MasterPalette.Outline);
        FillRect(canvas, paint, 165, 88, 9, 1, MasterPalette.WoodDark);
        // Lamp shade + soft halo.
        FillRect(canvas, paint, 157, 36, 25, 22, MasterPalette.LampGlow.WithAlpha(28));
        FillRect(canvas, paint, 161, 38, 17, 10, MasterPalette.Outline);
        FillRect(canvas, paint, 162, 39, 15, 8, MasterPalette.LampAmber);
        FillRect(canvas, paint, 164, 40, 11, 5, MasterPalette.LampGlow);
        FillRect(canvas, paint, 167, 45, 5, 2, MasterPalette.LampCore);

        // Framed miniature landscape on right wall.
        DrawOutlinedRect(canvas, paint, 284, 34, 26, 20, MasterPalette.WoodMid);
        FillRect(canvas, paint, 287, 37, 20, 14, MasterPalette.WindowSkyLight);
        FillRect(canvas, paint, 287, 45, 20, 6, MasterPalette.GardenGreen);
        FillRect(canvas, paint, 290, 42, 8, 5, MasterPalette.GardenDark);
        FillRect(canvas, paint, 300, 39, 4, 4, MasterPalette.LampCore);

        // Small side table & teacup on right.
        DrawOutlinedRect(canvas, paint, 284, 72, 24, 5, MasterPalette.WoodMid);
        FillRect(canvas, paint, 286, 77, 3, 13, MasterPalette.Outline);
        FillRect(canvas, paint, 287, 77, 1, 13, MasterPalette.WoodDark);
        FillRect(canvas, paint, 303, 77, 3, 13, MasterPalette.Outline);
        FillRect(canvas, paint, 304, 77, 1, 13, MasterPalette.WoodDark);
        DrawOutlinedRect(canvas, paint, 292, 67, 6, 5, MasterPalette.WallHighlight);

        // Potted floor plant on left.
        DrawMiniPottedPlant(canvas, paint, 28, 78);

        // Braided cozy rug in front of sofa.
        FillRect(canvas, paint, 54, 92, 92, 6, MasterPalette.FabricSage);
        FillRect(canvas, paint, 57, 93, 86, 4, MasterPalette.FabricCream);
        FillRect(canvas, paint, 60, 94, 80, 2, MasterPalette.FabricCoral);
    }

    private static void DrawBedroomBackdrop(SKCanvas canvas, SKPaint paint)
    {
        // Warm window between bookshelf and study desk.
        DrawCozyWindow(canvas, paint, 80, 26, 40, 28);

        // Cozy botanical frame above bed.
        DrawOutlinedRect(canvas, paint, 248, 28, 46, 22, MasterPalette.WoodMid);
        FillRect(canvas, paint, 251, 31, 40, 16, MasterPalette.WallHighlight);
        // Tiny potted sprig illustration inside frame.
        FillRect(canvas, paint, 268, 42, 6, 4, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, 270, 35, 2, 7, MasterPalette.GardenDark);
        FillRect(canvas, paint, 265, 36, 5, 2, MasterPalette.GardenGreen);
        FillRect(canvas, paint, 266, 35, 3, 2, MasterPalette.GardenLeaf);
        FillRect(canvas, paint, 272, 37, 5, 2, MasterPalette.GardenGreen);
        FillRect(canvas, paint, 273, 36, 3, 2, MasterPalette.GardenLeaf);
        FillRect(canvas, paint, 269, 33, 4, 2, MasterPalette.FabricCoral);

        // Warm pendant lamps placed cleanly in open wall gaps.
        DrawPendantLamp(canvas, paint, 49, 21, 3);
        DrawPendantLamp(canvas, paint, 212, 21, 10);
        DrawPendantLamp(canvas, paint, 307, 21, 9);

        // Braided bedside rug on the wooden floor slab.
        FillRect(canvas, paint, 226, 92, 86, 6, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, 229, 93, 80, 4, MasterPalette.FabricCream);
        FillRect(canvas, paint, 232, 94, 74, 2, MasterPalette.FabricSage);
    }

    private static void DrawGardenBackdrop(SKCanvas canvas, SKPaint paint)
    {
        // Fluffy pixel clouds in upper sky.
        DrawPixelCloud(canvas, paint, 46, 28, 26);
        DrawPixelCloud(canvas, paint, 174, 24, 34);
        DrawPixelCloud(canvas, paint, 266, 32, 24);

        // Trailing ivy vines hanging down from pergola beams.
        for (int vx = 24; vx < 312; vx += 36)
        {
            int vineLen = 8 + ((vx / 36) % 3) * 5;
            FillRect(canvas, paint, vx, 20, 2, vineLen, MasterPalette.GardenDark);
            for (int vy = 22; vy < 20 + vineLen; vy += 4)
            {
                FillRect(canvas, paint, vx - 2, vy, 3, 2, MasterPalette.GardenGreen);
                FillRect(canvas, paint, vx + 1, vy + 1, 3, 2, MasterPalette.GardenLeaf);
            }
        }

        // Hanging warm garden string lights under pergola.
        FillRect(canvas, paint, 16, 22, 308, 1, MasterPalette.WoodEspresso);
        for (int lx = 34; lx < 310; lx += 34)
        {
            FillRect(canvas, paint, lx - 2, 22, 6, 6, MasterPalette.LampGlow.WithAlpha(44));
            FillRect(canvas, paint, lx, 23, 2, 3, MasterPalette.LampCore);
        }

        // Rolling distant garden hedge clamped inside courtyard posts (x = 16..323).
        const int courtyardRight = HouseStateEngine.RoomRightX - 8;
        for (int hx = 16; hx < courtyardRight; hx += 18)
        {
            int h = 18 + ((hx / 18) % 3) * 4;
            int darkW = Math.Min(20, courtyardRight - hx);
            int greenW = Math.Min(16, courtyardRight - (hx + 2));
            int leafW = Math.Min(9, courtyardRight - (hx + 4));
            FillRect(canvas, paint, hx, 74 - h, darkW, h + 16, MasterPalette.GardenDark);
            if (greenW > 0)
            {
                FillRect(canvas, paint, hx + 2, 74 - h + 2, greenW, h + 6, MasterPalette.GardenGreen);
            }

            if (leafW > 0)
            {
                FillRect(canvas, paint, hx + 4, 74 - h + 3, leafW, 3, MasterPalette.GardenLeaf);
            }
        }

        // Cozy wooden picket fence along the back edge.
        FillRect(canvas, paint, 16, 66, 308, 3, MasterPalette.Outline);
        FillRect(canvas, paint, 16, 67, 308, 1, MasterPalette.WoodMid);
        FillRect(canvas, paint, 16, 80, 308, 3, MasterPalette.Outline);
        FillRect(canvas, paint, 16, 81, 308, 1, MasterPalette.WoodMid);

        for (int px = 18; px + 6 <= courtyardRight; px += 10)
        {
            FillRect(canvas, paint, px, 60, 6, 30, MasterPalette.Outline);
            FillRect(canvas, paint, px + 1, 61, 4, 29, MasterPalette.WoodWarm);
            FillRect(canvas, paint, px + 1, 61, 1, 29, MasterPalette.WoodHighlight);
            FillRect(canvas, paint, px + 2, 59, 2, 1, MasterPalette.Outline);
        }

        // Non-hotspot cozy wooden garden bench on the right terrace.
        DrawOutlinedRect(canvas, paint, 212, 68, 68, 8, MasterPalette.WoodMid);
        FillRect(canvas, paint, 214, 69, 64, 2, MasterPalette.WoodLight);
        DrawOutlinedRect(canvas, paint, 210, 77, 72, 5, MasterPalette.WoodWarm);
        FillRect(canvas, paint, 212, 78, 68, 1, MasterPalette.WoodHighlight);
        FillRect(canvas, paint, 214, 82, 4, 8, MasterPalette.Outline);
        FillRect(canvas, paint, 215, 82, 2, 8, MasterPalette.WoodDark);
        FillRect(canvas, paint, 274, 82, 4, 8, MasterPalette.Outline);
        FillRect(canvas, paint, 275, 82, 2, 8, MasterPalette.WoodDark);

        // Warm garden path lantern beside bench.
        FillRect(canvas, paint, 292, 64, 4, 26, MasterPalette.Outline);
        FillRect(canvas, paint, 293, 65, 2, 24, MasterPalette.IronMid);
        FillRect(canvas, paint, 286, 52, 16, 16, MasterPalette.LampGlow.WithAlpha(40));
        DrawOutlinedRect(canvas, paint, 289, 56, 10, 9, MasterPalette.LampGlow);
        FillRect(canvas, paint, 292, 58, 4, 5, MasterPalette.LampCore);
        DrawOutlinedRect(canvas, paint, 288, 54, 12, 3, MasterPalette.IronDark);
    }

    private static void DrawStove(SKCanvas canvas, SKPaint paint, VirtualRect b, bool isCooking)
    {
        // Pot & kettle resting inside upper bounds (y = b.Y..b.Y+10).
        int topY = b.Y + 9;
        DrawOutlinedRect(canvas, paint, b.X + 7, b.Y + 1, 16, 9, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + 9, b.Y + 2, 12, 2, MasterPalette.FabricCoral);
        FillRect(canvas, paint, b.X + 6, b.Y + 4, 2, 2, MasterPalette.IronDark);
        FillRect(canvas, paint, b.X + 22, b.Y + 4, 2, 2, MasterPalette.IronDark);

        // Brass kettle on right burner.
        DrawOutlinedRect(canvas, paint, b.X + 31, b.Y + 2, 12, 8, MasterPalette.BrassGold);
        FillRect(canvas, paint, b.X + 33, b.Y + 3, 6, 2, MasterPalette.LampGlow);
        FillRect(canvas, paint, b.X + 34, b.Y, 6, 2, MasterPalette.IronDark);

        // Cast-iron range body & walnut side counter trim.
        DrawOutlinedRect(canvas, paint, b.X, topY, b.Width, b.Height - 9, MasterPalette.IronDark);
        FillRect(canvas, paint, b.X + 1, topY + 1, b.Width - 2, 3, MasterPalette.IronMid);
        FillRect(canvas, paint, b.X + 2, topY + 1, b.Width - 4, 1, MasterPalette.WallShadow);

        // 4 brass stove control knobs.
        for (int kx = b.X + 8; kx <= b.X + b.Width - 10; kx += 11)
        {
            FillRect(canvas, paint, kx, topY + 6, 3, 3, MasterPalette.Outline);
            FillRect(canvas, paint, kx + 1, topY + 7, 1, 1, MasterPalette.BrassGold);
        }

        // Oven door with glowing amber grate.
        DrawOutlinedRect(canvas, paint, b.X + 8, topY + 11, b.Width - 16, b.Height - 23, MasterPalette.WoodEspresso);
        FillRect(canvas, paint, b.X + 11, topY + 12, b.Width - 22, 1, MasterPalette.BrassGold);
        FillRect(
            canvas,
            paint,
            b.X + 12,
            topY + 14,
            b.Width - 24,
            Math.Max(4, b.Height - 29),
            isCooking ? MasterPalette.LampGlow : MasterPalette.LampAmber);
        FillRect(canvas, paint, b.X + 15, topY + 15, b.Width - 30, 2, isCooking ? MasterPalette.LampCore : MasterPalette.FabricCoral);
    }

    private static void DrawDiningTable(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        // Left & right tucked cafe chairs.
        DrawOutlinedRect(canvas, paint, b.X, b.Y + 4, 12, b.Height - 4, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 2, b.Y + 6, 8, 6, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + 2, b.Y + 15, 10, 4, MasterPalette.FabricTerracotta);

        DrawOutlinedRect(canvas, paint, b.X + b.Width - 12, b.Y + 4, 12, b.Height - 4, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + b.Width - 10, b.Y + 6, 8, 6, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + b.Width - 12, b.Y + 15, 10, 4, MasterPalette.FabricTerracotta);

        // Props on top of the table (y = b.Y..b.Y+7).
        int tableTopY = b.Y + 7;
        // Ceramic teacup.
        DrawOutlinedRect(canvas, paint, b.X + 23, b.Y + 2, 7, 6, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 24, b.Y + 3, 5, 1, MasterPalette.WoodMid);
        // Plate with cozy croissant/pastry.
        DrawOutlinedRect(canvas, paint, b.X + 42, b.Y + 4, 16, 4, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 45, b.Y + 2, 10, 3, MasterPalette.LampAmber);
        FillRect(canvas, paint, b.X + 47, b.Y + 2, 6, 1, MasterPalette.LampGlow);

        // Tabletop slab + runner cloth.
        DrawOutlinedRect(canvas, paint, b.X + 8, tableTopY, b.Width - 16, 6, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 9, tableTopY + 1, b.Width - 18, 2, MasterPalette.WoodLight);
        FillRect(canvas, paint, b.X + 28, tableTopY, b.Width - 56, 6, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 29, tableTopY + 1, b.Width - 58, 4, MasterPalette.FabricCream);
        FillRect(canvas, paint, b.X + 30, tableTopY + 5, b.Width - 60, 4, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 31, tableTopY + 5, b.Width - 62, 3, MasterPalette.FabricCream);

        // Sturdy table legs flush with floor.
        FillRect(canvas, paint, b.X + 14, tableTopY + 6, 5, b.Height - 13, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 15, tableTopY + 6, 3, b.Height - 14, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + b.Width - 19, tableTopY + 6, 5, b.Height - 13, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + b.Width - 18, tableTopY + 6, 3, b.Height - 14, MasterPalette.WoodDark);
    }

    private static void DrawSofa(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        // Wooden sofa feet.
        FillRect(canvas, paint, b.X + 4, b.Y + b.Height - 3, 5, 3, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 5, b.Y + b.Height - 2, 3, 1, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + b.Width - 9, b.Y + b.Height - 3, 5, 3, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + b.Width - 8, b.Y + b.Height - 2, 3, 1, MasterPalette.WoodDark);

        // Tufted backrest.
        DrawOutlinedRect(canvas, paint, b.X + 6, b.Y, b.Width - 12, 16, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + 8, b.Y + 2, b.Width - 16, 4, MasterPalette.FabricCoral);
        for (int tx = b.X + 20; tx < b.X + b.Width - 20; tx += 16)
        {
            FillRect(canvas, paint, tx, b.Y + 7, 2, 2, MasterPalette.BrickMute);
            FillRect(canvas, paint, tx + 8, b.Y + 10, 2, 2, MasterPalette.BrickMute);
        }

        // Cream throw pillow on left.
        DrawOutlinedRect(canvas, paint, b.X + 12, b.Y + 6, 13, 10, MasterPalette.FabricCream);
        FillRect(canvas, paint, b.X + 14, b.Y + 8, 9, 2, MasterPalette.WallHighlight);

        // Folded sage blanket draped over right back corner.
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 26, b.Y + 3, 14, 14, MasterPalette.FabricSage);
        FillRect(canvas, paint, b.X + b.Width - 24, b.Y + 5, 10, 2, MasterPalette.GardenLeaf);

        // Armrests + seat cushions + wood base.
        DrawOutlinedRect(canvas, paint, b.X, b.Y + 9, 10, 19, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + 2, b.Y + 10, 6, 2, MasterPalette.FabricCoral);
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 10, b.Y + 9, 10, 19, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + b.Width - 8, b.Y + 10, 6, 2, MasterPalette.FabricCoral);

        int seatWidth = (b.Width - 18) / 2;
        DrawOutlinedRect(canvas, paint, b.X + 9, b.Y + 15, seatWidth, 10, MasterPalette.FabricCoral);
        FillRect(canvas, paint, b.X + 11, b.Y + 16, seatWidth - 4, 2, MasterPalette.FabricCream.WithAlpha(90));
        DrawOutlinedRect(canvas, paint, b.X + 9 + seatWidth - 1, b.Y + 15, seatWidth + 1, 10, MasterPalette.FabricCoral);
        FillRect(canvas, paint, b.X + 11 + seatWidth, b.Y + 16, seatWidth - 4, 2, MasterPalette.FabricCream.WithAlpha(90));

        DrawOutlinedRect(canvas, paint, b.X + 2, b.Y + 24, b.Width - 4, 4, MasterPalette.WoodMid);
    }

    private static void DrawNoteBoard(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        DrawOutlinedRect(canvas, paint, b.X, b.Y, b.Width, b.Height, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 1, b.Y + 1, b.Width - 2, 1, MasterPalette.WoodHighlight);
        DrawOutlinedRect(canvas, paint, b.X + 3, b.Y + 3, b.Width - 6, b.Height - 6, MasterPalette.WoodLight);

        // Cork grain stipple.
        for (int cy = b.Y + 6; cy < b.Y + b.Height - 5; cy += 4)
        {
            for (int cx = b.X + 6 + (cy % 2) * 3; cx < b.X + b.Width - 6; cx += 9)
            {
                FillRect(canvas, paint, cx, cy, 1, 1, MasterPalette.WoodWarm);
            }
        }

        // Pinned sticky notes in harmonious warm colors.
        DrawStickyNote(canvas, paint, b.X + 7, b.Y + 7, 15, 11, MasterPalette.WallHighlight);
        DrawStickyNote(canvas, paint, b.X + 25, b.Y + 6, 16, 12, MasterPalette.LampGlow);
        DrawStickyNote(canvas, paint, b.X + 44, b.Y + 8, 12, 11, MasterPalette.FabricCoral);
        DrawStickyNote(canvas, paint, b.X + 12, b.Y + 21, 19, 9, MasterPalette.FabricSage);
        DrawStickyNote(canvas, paint, b.X + 36, b.Y + 20, 17, 10, MasterPalette.FabricCream);
    }

    private static void DrawBookshelf(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        // Outer bookcase frame with crown trim.
        DrawOutlinedRect(canvas, paint, b.X, b.Y, b.Width, b.Height, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + 1, b.Y + 1, b.Width - 2, 2, MasterPalette.WoodHighlight);
        FillRect(canvas, paint, b.X + 3, b.Y + 4, b.Width - 6, b.Height - 8, MasterPalette.WoodEspresso);

        SKColor[] bookColors =
        [
            MasterPalette.FabricTerracotta,
            MasterPalette.FabricSage,
            MasterPalette.WindowSkyDeep,
            MasterPalette.BrassGold,
            MasterPalette.FabricCream,
            MasterPalette.BrickMute,
            MasterPalette.WoodLight
        ];

        int innerX = b.X + 4;
        int innerW = b.Width - 8;
        int shelfStep = (b.Height - 8) / 4;

        for (int shelf = 0; shelf < 4; shelf++)
        {
            int sy = b.Y + 4 + (shelf + 1) * shelfStep;
            FillRect(canvas, paint, b.X + 2, sy - 2, b.Width - 4, 2, MasterPalette.WoodMid);
            FillRect(canvas, paint, b.X + 2, sy - 2, b.Width - 4, 1, MasterPalette.WoodLight);

            // Pack colorful books along each shelf.
            int bx = innerX;
            int colorIdx = shelf * 2;
            while (bx < innerX + innerW - 4)
            {
                int bw = 3 + ((bx + shelf) % 3);
                if (bx + bw > innerX + innerW)
                {
                    break;
                }

                int bh = shelfStep - 4 - ((bx * 3 + shelf) % 3);
                SKColor color = bookColors[colorIdx++ % bookColors.Length];
                FillRect(canvas, paint, bx, sy - 2 - bh, bw, bh, MasterPalette.Outline);
                if (bw >= 3)
                {
                    FillRect(canvas, paint, bx + 1, sy - 1 - bh, bw - 2, bh - 1, color);
                    FillRect(canvas, paint, bx + 1, sy - bh + 1, bw - 2, 1, MasterPalette.WallHighlight.WithAlpha(120));
                }

                bx += bw + 1;
            }
        }
    }

    private static void DrawWallClock(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        int cx = b.X + b.Width / 2;
        int cy = b.Y + b.Height / 2;

        // Octagonal dark wood & brass bezel.
        FillRect(canvas, paint, b.X + 4, b.Y, b.Width - 8, b.Height, MasterPalette.Outline);
        FillRect(canvas, paint, b.X, b.Y + 4, b.Width, b.Height - 8, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 2, b.Y + 2, b.Width - 4, b.Height - 4, MasterPalette.Outline);

        FillRect(canvas, paint, b.X + 4, b.Y + 1, b.Width - 8, b.Height - 2, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 1, b.Y + 4, b.Width - 2, b.Height - 8, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 3, b.Y + 3, b.Width - 6, b.Height - 6, MasterPalette.BrassGold);

        // Cream dial face.
        FillRect(canvas, paint, b.X + 5, b.Y + 4, b.Width - 10, b.Height - 8, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 4, b.Y + 5, b.Width - 8, b.Height - 10, MasterPalette.WallHighlight);

        // Cardinal tick marks.
        FillRect(canvas, paint, cx, b.Y + 4, 1, 2, MasterPalette.Outline);
        FillRect(canvas, paint, cx, b.Y + b.Height - 6, 1, 2, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 4, cy, 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + b.Width - 6, cy, 2, 1, MasterPalette.Outline);

        // Cozy classic 10:10 pixel hands.
        FillRect(canvas, paint, cx - 3, cy - 2, 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx - 2, cy - 1, 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx + 1, cy - 1, 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx + 2, cy - 2, 2, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx + 3, cy - 3, 1, 1, MasterPalette.Outline);
        FillRect(canvas, paint, cx, cy, 1, 1, MasterPalette.BrassGold);
    }

    private static void DrawStudyDesk(SKCanvas canvas, SKPaint paint, VirtualRect b, bool isStudying)
    {
        int surfaceY = b.Y + 10;

        // Warm brass desk lamp glow cone (subtle, inside bounds).
        FillRect(canvas, paint, b.X + 36, b.Y + 2, 22, 10, MasterPalette.LampGlow.WithAlpha(isStudying ? (byte)75 : (byte)42));

        // Desk props: stack of books, open notebook, brass lamp.
        DrawOutlinedRect(canvas, paint, b.X + 4, b.Y + 5, 13, 6, MasterPalette.FabricSage);
        DrawOutlinedRect(canvas, paint, b.X + 5, b.Y + 3, 11, 3, MasterPalette.FabricTerracotta);
        DrawOutlinedRect(canvas, paint, b.X + 20, b.Y + 6, 16, 5, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 28, b.Y + 7, 1, 3, MasterPalette.WallShadow);

        // Small brass lamp on right side.
        FillRect(canvas, paint, b.X + 47, b.Y + 5, 3, 6, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 48, b.Y + 5, 1, 5, MasterPalette.BrassGold);
        DrawOutlinedRect(canvas, paint, b.X + 42, b.Y + 1, 12, 5, MasterPalette.LampAmber);
        FillRect(canvas, paint, b.X + 44, b.Y + 4, 8, 2, MasterPalette.LampCore);

        // Walnut desk tabletop & drawer pedestal.
        DrawOutlinedRect(canvas, paint, b.X, surfaceY, b.Width, 5, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 1, surfaceY + 1, b.Width - 2, 1, MasterPalette.WoodHighlight);

        // Left legs.
        FillRect(canvas, paint, b.X + 3, surfaceY + 5, 5, b.Height - 15, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 4, surfaceY + 5, 3, b.Height - 16, MasterPalette.WoodDark);

        // Right drawer cabinet with brass pulls.
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 22, surfaceY + 4, 20, b.Height - 14, MasterPalette.WoodDark);
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 19, surfaceY + 7, 14, 6, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + b.Width - 13, surfaceY + 9, 3, 2, MasterPalette.BrassGold);
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 19, surfaceY + 15, 14, 6, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + b.Width - 13, surfaceY + 17, 3, 2, MasterPalette.BrassGold);

        // Small tucked chair silhouette.
        DrawOutlinedRect(canvas, paint, b.X + 14, surfaceY + 8, 20, 4, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + 16, surfaceY + 12, 3, b.Height - 22, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + 29, surfaceY + 12, 3, b.Height - 22, MasterPalette.Outline);
    }

    private static void DrawBed(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        // Wooden footboard (left) & headboard (right).
        DrawOutlinedRect(canvas, paint, b.X, b.Y + 8, 7, b.Height - 8, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 2, b.Y + 9, 3, 1, MasterPalette.WoodHighlight);

        DrawOutlinedRect(canvas, paint, b.X + b.Width - 10, b.Y, 10, b.Height, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + b.Width - 8, b.Y + 2, 6, 12, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + b.Width - 8, b.Y + 1, 6, 1, MasterPalette.WoodHighlight);

        // Plump cream pillow against headboard.
        DrawOutlinedRect(canvas, paint, b.X + b.Width - 28, b.Y + 5, 19, 10, MasterPalette.FabricCream);
        FillRect(canvas, paint, b.X + b.Width - 26, b.Y + 7, 15, 2, MasterPalette.WallHighlight);

        // Mattress & warm terracotta quilt with folded sheet edge.
        DrawOutlinedRect(canvas, paint, b.X + 6, b.Y + 11, b.Width - 15, 10, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, b.X + 8, b.Y + 12, b.Width - 26, 2, MasterPalette.FabricCoral);
        FillRect(canvas, paint, b.X + b.Width - 26, b.Y + 11, 7, 9, MasterPalette.FabricCream);
        FillRect(canvas, paint, b.X + b.Width - 25, b.Y + 12, 5, 2, MasterPalette.WallHighlight);

        // Quilt stitching accents.
        for (int qx = b.X + 12; qx < b.X + b.Width - 28; qx += 8)
        {
            FillRect(canvas, paint, qx, b.Y + 16, 4, 1, MasterPalette.BrickMute);
        }

        // Solid wooden bed frame rail.
        DrawOutlinedRect(canvas, paint, b.X + 2, b.Y + 20, b.Width - 6, 6, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + 3, b.Y + 21, b.Width - 8, 1, MasterPalette.WoodLight);
        FillRect(canvas, paint, b.X + 2, b.Y + 26, 5, 2, MasterPalette.Outline);
        FillRect(canvas, paint, b.X + b.Width - 9, b.Y + 26, 5, 2, MasterPalette.Outline);
    }

    private static void DrawGardenPlants(SKCanvas canvas, SKPaint paint, VirtualRect b)
    {
        // Wooden raised planter box on the left (width 62 px).
        int boxY = b.Y + 18;
        int boxH = b.Height - 18;
        DrawOutlinedRect(canvas, paint, b.X, boxY, 62, boxH, MasterPalette.WoodMid);
        FillRect(canvas, paint, b.X + 1, boxY + 1, 60, 2, MasterPalette.WoodLight);
        FillRect(canvas, paint, b.X + 2, boxY + 3, 58, 4, MasterPalette.GardenSoil);
        FillRect(canvas, paint, b.X + 1, boxY + 8, 60, 1, MasterPalette.WoodDark);
        FillRect(canvas, paint, b.X + 1, boxY + 12, 60, 1, MasterPalette.WoodDark);

        // Lush layered pixel shrubs & blossoms emerging above the planter box.
        DrawBushCluster(canvas, paint, b.X + 4, b.Y + 4, 20, 16);
        DrawBushCluster(canvas, paint, b.X + 21, b.Y, 22, 20);
        DrawBushCluster(canvas, paint, b.X + 40, b.Y + 6, 18, 14);

        // Little warm flowers inside the foliage.
        FillRect(canvas, paint, b.X + 11, b.Y + 7, 3, 3, MasterPalette.FabricCoral);
        FillRect(canvas, paint, b.X + 12, b.Y + 8, 1, 1, MasterPalette.LampCore);
        FillRect(canvas, paint, b.X + 29, b.Y + 4, 3, 3, MasterPalette.LampGlow);
        FillRect(canvas, paint, b.X + 30, b.Y + 5, 1, 1, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 46, b.Y + 9, 3, 3, MasterPalette.WallHighlight);
        FillRect(canvas, paint, b.X + 47, b.Y + 10, 1, 1, MasterPalette.FabricCoral);

        // Terracotta pot with fern & small brass watering can on right.
        DrawMiniPottedPlant(canvas, paint, b.X + 64, b.Y + b.Height - 12);

        // Brass watering can flush on floor strictly inside hotspot bounds.
        int canX = b.X + 78;
        int canY = b.Y + b.Height - 9;
        // Arched top handle.
        FillRect(canvas, paint, canX + 2, canY - 3, 6, 1, MasterPalette.Outline);
        FillRect(canvas, paint, canX + 1, canY - 2, 1, 2, MasterPalette.Outline);
        FillRect(canvas, paint, canX + 8, canY - 2, 1, 2, MasterPalette.Outline);
        DrawOutlinedRect(canvas, paint, canX, canY, 10, 9, MasterPalette.BrassGold);
        FillRect(canvas, paint, canX + 2, canY + 2, 6, 2, MasterPalette.LampGlow);
        // Angled spout pointing left toward the fern pot.
        FillRect(canvas, paint, canX - 3, canY + 2, 3, 2, MasterPalette.Outline);
        FillRect(canvas, paint, canX - 2, canY + 2, 2, 1, MasterPalette.BrassGold);
        FillRect(canvas, paint, canX - 4, canY + 1, 2, 2, MasterPalette.Outline);
        FillRect(canvas, paint, canX + 10, canY + 2, 2, 5, MasterPalette.Outline);
        FillRect(canvas, paint, canX + 10, canY + 3, 1, 3, MasterPalette.BrassGold);
    }

    private static void DrawCharacterProp(SKCanvas canvas, SKPaint paint, CharacterFsmState state)
    {
        switch (state)
        {
            case CharacterFsmState.Cook:
                FillRect(canvas, paint, 7, -15, 2, 9, MasterPalette.Outline);
                FillRect(canvas, paint, 7, -14, 1, 7, MasterPalette.WoodLight);
                break;
            case CharacterFsmState.Eat:
                DrawOutlinedRect(canvas, paint, 4, -12, 6, 5, MasterPalette.WallHighlight);
                FillRect(canvas, paint, 5, -11, 4, 1, MasterPalette.WoodMid);
                break;
            case CharacterFsmState.Study:
                DrawOutlinedRect(canvas, paint, 4, -12, 7, 5, MasterPalette.FabricCream);
                FillRect(canvas, paint, 7, -11, 1, 3, MasterPalette.WoodMid);
                break;
            case CharacterFsmState.TendGarden:
                DrawOutlinedRect(canvas, paint, 6, -10, 6, 5, MasterPalette.BrassGold);
                FillRect(canvas, paint, 12, -9, 2, 1, MasterPalette.Outline);
                break;
        }
    }

    private static void DrawCozyWindow(SKCanvas canvas, SKPaint paint, int x, int y, int width, int height)
    {
        DrawOutlinedRect(canvas, paint, x, y, width, height, MasterPalette.WoodMid);
        int glassX = x + 3;
        int glassY = y + 3;
        int glassW = width - 6;
        int glassH = height - 6;

        // Sky gradient bands.
        int band = Math.Max(1, glassH / 3);
        FillRect(canvas, paint, glassX, glassY, glassW, band, MasterPalette.WindowSkyDeep);
        FillRect(canvas, paint, glassX, glassY + band, glassW, band, MasterPalette.WindowSky);
        FillRect(canvas, paint, glassX, glassY + band * 2, glassW, glassH - band * 2, MasterPalette.WindowSkyLight);

        // Soft pixel cloud.
        FillRect(canvas, paint, glassX + 6, glassY + 4, 12, 3, MasterPalette.WallHighlight);
        FillRect(canvas, paint, glassX + 9, glassY + 2, 6, 2, MasterPalette.WallHighlight);

        // Window muntin crossbars.
        FillRect(canvas, paint, glassX + glassW / 2, glassY, 2, glassH, MasterPalette.WoodDark);
        FillRect(canvas, paint, glassX, glassY + glassH / 2, glassW, 2, MasterPalette.WoodDark);

        // Side cream curtains.
        FillRect(canvas, paint, x + 2, y + 2, 6, height - 5, MasterPalette.FabricCream);
        FillRect(canvas, paint, x + 2, y + 2, 2, height - 5, MasterPalette.WallHighlight);
        FillRect(canvas, paint, x + width - 8, y + 2, 6, height - 5, MasterPalette.FabricCream);
        FillRect(canvas, paint, x + width - 4, y + 2, 2, height - 5, MasterPalette.WallShadow);

        // Wooden windowsill overhang.
        DrawOutlinedRect(canvas, paint, x - 2, y + height - 2, width + 4, 4, MasterPalette.WoodMid);
        FillRect(canvas, paint, x - 1, y + height - 1, width + 2, 1, MasterPalette.WoodHighlight);
    }

    private static void DrawPendantLamp(SKCanvas canvas, SKPaint paint, int centerX, int ceilingY, int cordLength)
    {
        int shadeY = ceilingY + cordLength;
        FillRect(canvas, paint, centerX, ceilingY, 1, cordLength, MasterPalette.Outline);

        // Subtle warm stepped glow halo.
        FillRect(canvas, paint, centerX - 16, shadeY + 2, 33, 24, MasterPalette.LampGlow.WithAlpha(22));
        FillRect(canvas, paint, centerX - 10, shadeY + 3, 21, 14, MasterPalette.LampGlow.WithAlpha(42));

        // Brass fixture cap & cozy domed lamp shade.
        FillRect(canvas, paint, centerX - 2, shadeY - 1, 5, 2, MasterPalette.Outline);
        FillRect(canvas, paint, centerX - 1, shadeY, 3, 1, MasterPalette.BrassGold);
        DrawOutlinedRect(canvas, paint, centerX - 6, shadeY + 1, 13, 5, MasterPalette.WoodMid);
        FillRect(canvas, paint, centerX - 4, shadeY + 2, 9, 2, MasterPalette.LampAmber);
        FillRect(canvas, paint, centerX - 3, shadeY + 5, 7, 2, MasterPalette.LampCore);
    }

    private static void DrawMiniPottedPlant(SKCanvas canvas, SKPaint paint, int x, int y)
    {
        // Lush leafy crown.
        DrawBushCluster(canvas, paint, x, y - 8, 12, 10);
        // Terracotta pot sitting flush at y + 12.
        DrawOutlinedRect(canvas, paint, x + 1, y + 2, 10, 4, MasterPalette.FabricCoral);
        DrawOutlinedRect(canvas, paint, x + 2, y + 5, 8, 7, MasterPalette.FabricTerracotta);
        FillRect(canvas, paint, x + 3, y + 6, 2, 5, MasterPalette.FabricCoral);
    }

    private static void DrawBushCluster(SKCanvas canvas, SKPaint paint, int x, int y, int width, int height)
    {
        // Rounded stepped pixel foliage silhouette with darker base and sunlit crown tufts.
        FillRect(canvas, paint, x + 4, y, Math.Max(2, width - 8), height, MasterPalette.Outline);
        FillRect(canvas, paint, x + 2, y + 2, Math.Max(2, width - 4), Math.Max(2, height - 2), MasterPalette.Outline);
        FillRect(canvas, paint, x, y + 5, width, Math.Max(2, height - 6), MasterPalette.Outline);

        FillRect(canvas, paint, x + 1, y + 6, width - 2, Math.Max(2, height - 8), MasterPalette.GardenDark);
        FillRect(canvas, paint, x + 3, y + 3, width - 6, Math.Max(2, height - 5), MasterPalette.GardenGreen);
        FillRect(canvas, paint, x + 5, y + 1, Math.Max(2, width - 10), Math.Max(2, height - 4), MasterPalette.GardenGreen);

        if (width >= 12)
        {
            FillRect(canvas, paint, x + 5, y + 2, Math.Max(2, width - 10), 2, MasterPalette.GardenLeaf);
            FillRect(canvas, paint, x + 3, y + 4, 4, 3, MasterPalette.GardenLeaf);
            FillRect(canvas, paint, x + width - 8, y + 5, 4, 2, MasterPalette.GardenLeaf);
        }
        else
        {
            FillRect(canvas, paint, x + 4, y + 2, Math.Max(2, width - 8), 2, MasterPalette.GardenLeaf);
        }
    }

    private static void DrawPixelCloud(SKCanvas canvas, SKPaint paint, int x, int y, int width)
    {
        FillRect(canvas, paint, x + 4, y, width - 8, 5, MasterPalette.WallHighlight);
        FillRect(canvas, paint, x, y + 3, width, 4, MasterPalette.WallHighlight);
        FillRect(canvas, paint, x + 2, y + 6, width - 4, 1, MasterPalette.WindowSkyLight);
    }

    private static void DrawStickyNote(SKCanvas canvas, SKPaint paint, int x, int y, int w, int h, SKColor color)
    {
        DrawOutlinedRect(canvas, paint, x, y, w, h, color);
        FillRect(canvas, paint, x + w / 2, y + 1, 2, 2, MasterPalette.BrassGold);
        if (h >= 9 && w >= 12)
        {
            FillRect(canvas, paint, x + 3, y + 5, w - 6, 1, MasterPalette.WoodMid.WithAlpha(140));
            FillRect(canvas, paint, x + 3, y + 7, w - 8, 1, MasterPalette.WoodMid.WithAlpha(140));
        }
    }

    private static void DrawZzzGlyph(SKCanvas canvas, SKPaint paint, int x, int y, byte alpha)
    {
        SKColor ink = MasterPalette.WallHighlight.WithAlpha(alpha);
        SKColor shadow = MasterPalette.Outline.WithAlpha((byte)(alpha / 2));
        FillRect(canvas, paint, x, y + 1, 4, 4, shadow);
        FillRect(canvas, paint, x, y, 4, 1, ink);
        FillRect(canvas, paint, x + 2, y + 1, 1, 1, ink);
        FillRect(canvas, paint, x + 1, y + 2, 1, 1, ink);
        FillRect(canvas, paint, x, y + 3, 4, 1, ink);
    }

    private static void DrawHeartGlyph(SKCanvas canvas, SKPaint paint, int x, int y, byte alpha)
    {
        SKColor heart = MasterPalette.FabricCoral.WithAlpha(alpha);
        FillRect(canvas, paint, x + 1, y, 1, 1, heart);
        FillRect(canvas, paint, x + 3, y, 1, 1, heart);
        FillRect(canvas, paint, x, y + 1, 5, 1, heart);
        FillRect(canvas, paint, x + 1, y + 2, 3, 1, heart);
        FillRect(canvas, paint, x + 2, y + 3, 1, 1, heart);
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
