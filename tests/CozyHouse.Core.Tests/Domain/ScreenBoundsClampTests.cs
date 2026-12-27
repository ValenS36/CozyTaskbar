using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.Core.Tests.Domain;

public class ScreenBoundsClampTests
{
    [Theory]
    [InlineData(1, 340, 110)]
    [InlineData(2, 680, 220)]
    [InlineData(3, 1020, 330)]
    [InlineData(0, 680, 220)]
    [InlineData(4, 680, 220)]
    [InlineData(-2, 680, 220)]
    public void GetWindowSize_EnforcesIntegerScalePresets(int rawScale, double expectedW, double expectedH)
    {
        var (w, h) = ScreenBoundsClamp.GetWindowSize(rawScale);
        Assert.Equal(expectedW, w);
        Assert.Equal(expectedH, h);
    }

    [Fact]
    public void GetDefaultAboveTaskbarPosition_CentersAndRestsOnWorkAreaBottom()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1032);
        var pos = ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(workArea, 2);
        Assert.Equal(620, pos.X);
        Assert.Equal(812, pos.Y);
    }

    [Fact]
    public void GetDefaultAboveTaskbarPosition_AccountsForExtraHeightAndWorkAreaOrigin()
    {
        var workArea = new ScreenRect(-1920, 40, 1920, 1000);
        var pos = ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(workArea, 2, extraHeight: 28);
        Assert.Equal(-1920 + (1920 - 680) / 2.0, pos.X);
        Assert.Equal(40 + 1000 - (220 + 28), pos.Y);
    }

    [Fact]
    public void ClampToWorkArea_RecoversOffscreenDisconnectedMonitorPosition()
    {
        var primaryWorkArea = new ScreenRect(0, 0, 1920, 1032);
        var savedOnSecondMonitor = new ScreenPoint(2600, 1400);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(savedOnSecondMonitor, primaryWorkArea, 2);
        Assert.Equal(1920 - 680, clamped.X);
        Assert.Equal(1032 - 220, clamped.Y);
    }

    [Fact]
    public void ClampToWorkArea_HandlesNegativeOffscreenCoordinates()
    {
        var primaryWorkArea = new ScreenRect(0, 0, 1366, 728);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(new ScreenPoint(-900, -400), primaryWorkArea, 2);
        Assert.Equal(0, clamped.X);
        Assert.Equal(0, clamped.Y);
    }

    [Fact]
    public void ClampToWorkArea_AccountsForExtraHeightAtBottomEdge()
    {
        var primaryWorkArea = new ScreenRect(0, 0, 1920, 1032);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(new ScreenPoint(500, 900), primaryWorkArea, 2, extraHeight: 28);
        Assert.Equal(500, clamped.X);
        Assert.Equal(1032 - (220 + 28), clamped.Y);
    }

    [Fact]
    public void ClampToWorkArea_LocksToOriginWhenWorkAreaSmallerThanWindow()
    {
        var tinyWorkArea = new ScreenRect(50, 30, 500, 230);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(new ScreenPoint(900, 900), tinyWorkArea, 2, extraHeight: 28);
        Assert.Equal(50, clamped.X);
        Assert.Equal(30, clamped.Y);
    }

    [Theory]
    [InlineData(1, 100, 50, 100, 50)]
    [InlineData(2, 200, 100, 100, 50)]
    [InlineData(3, 300, 150, 100, 50)]
    [InlineData(99, 200, 100, 100, 50)]
    public void ScreenToVirtual_MapsIdenticallyAcrossScales(int scale, double sx, double sy, double vx, double vy)
    {
        var pt = ScreenBoundsClamp.ScreenToVirtual(sx, sy, scale);
        Assert.Equal(vx, pt.X);
        Assert.Equal(vy, pt.Y);
    }
}
