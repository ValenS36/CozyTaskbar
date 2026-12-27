using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Xunit;
using WpfHitTestResult = System.Windows.Media.HitTestResult;

namespace CozyHouse.App.Tests.Rendering;

public class PixelCanvasControlTests
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
    }

    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Fact]
    public void HitTest_ReturnsNullBeforeFirstFrame()
    {
        RunOnSta(() =>
        {
            var control = new PixelCanvasControl();
            control.Measure(new Size(680, 220));
            control.Arrange(new Rect(0, 0, 680, 220));

            WpfHitTestResult? hit = VisualTreeHelper.HitTest(control, new Point(340, 190));
            Assert.Null(hit);
        });
    }

    [Fact]
    public void HitTest_PassesThroughTransparentPixelsAndHitsOpaquePixelsAt2x()
    {
        RunOnSta(() =>
        {
            var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom);
            using var renderer = new HouseSceneRenderer();
            SKBitmap frame = renderer.RenderFrame(engine);

            var control = new PixelCanvasControl();
            control.Present(frame, 2);
            control.Measure(new Size(680, 220));
            control.Arrange(new Rect(0, 0, 680, 220));

            Assert.True(control.HasFrame);
            Assert.Equal(2, control.Scale);
            Assert.Equal(680, control.Width);
            Assert.Equal(220, control.Height);

            // Top transparent sky margin above roof (virtual x=4, y=2 -> DIP 8, 4).
            Assert.Equal(0, frame.GetPixel(4, 2).Alpha);
            Assert.Null(VisualTreeHelper.HitTest(control, new Point(8, 4)));

            // Side transparent margin (virtual x=2, y=60 -> DIP 4, 120).
            Assert.Equal(0, frame.GetPixel(2, 60).Alpha);
            Assert.Null(VisualTreeHelper.HitTest(control, new Point(4, 120)));

            // Solid floor slab (virtual x=170, y=95 -> DIP 340, 190).
            Assert.Equal(255, frame.GetPixel(170, 95).Alpha);
            WpfHitTestResult? solidHit = VisualTreeHelper.HitTest(control, new Point(340, 190));
            Assert.NotNull(solidHit);
            Assert.Same(control, solidHit.VisualHit);

            // Out-of-bounds points must miss.
            Assert.Null(VisualTreeHelper.HitTest(control, new Point(-1, 100)));
            Assert.Null(VisualTreeHelper.HitTest(control, new Point(680, 100)));
        });
    }

    [Fact]
    public void Present_RejectsWrongDimensionsAndColorType()
    {
        RunOnSta(() =>
        {
            var control = new PixelCanvasControl();

            using var wrongSize = new SKBitmap(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul);
            Assert.Throws<ArgumentException>(() => control.Present(wrongSize, 2));

            using var wrongColor = new SKBitmap(340, 110, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.Throws<ArgumentException>(() => control.Present(wrongColor, 2));
        });
    }

    [Fact]
    public void Present_UpdatesControlSizeFor1x2x3xAndNormalizesInvalidScale()
    {
        RunOnSta(() =>
        {
            using var bitmap = new SKBitmap(340, 110, SKColorType.Bgra8888, SKAlphaType.Premul);
            var control = new PixelCanvasControl();

            control.Present(bitmap, 1);
            Assert.Equal(340, control.Width);
            Assert.Equal(110, control.Height);

            control.Present(bitmap, 3);
            Assert.Equal(1020, control.Width);
            Assert.Equal(330, control.Height);

            control.Present(bitmap, 99);
            Assert.Equal(ScreenBoundsClamp.DefaultScale, control.Scale);
            Assert.Equal(680, control.Width);
            Assert.Equal(220, control.Height);
        });
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
