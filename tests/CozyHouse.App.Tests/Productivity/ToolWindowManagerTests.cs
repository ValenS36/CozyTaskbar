using System.Runtime.ExceptionServices;
using System.Windows;
using CozyHouse.App.Productivity;
using Xunit;

namespace CozyHouse.App.Tests.Productivity;

public class ToolWindowManagerTests
{
    [Fact]
    public void ShowOrActivate_CreatesOnce_ReusesOpenWindow_AndRecreatesAfterClose()
    {
        RunOnSta(() =>
        {
            using var manager = new ToolWindowManager();
            int factoryCalls = 0;

            Window CreateHiddenTestWindow()
            {
                factoryCalls++;
                return new Window
                {
                    Width = 10,
                    Height = 10,
                    Left = -10000,
                    Top = -10000,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Opacity = 0
                };
            }

            Assert.False(manager.IsOpen("notes"));
            Assert.Equal(0, manager.OpenCount);

            Window first = manager.ShowOrActivate("notes", CreateHiddenTestWindow);
            Assert.Equal(1, factoryCalls);
            Assert.True(manager.IsOpen("notes"));
            Assert.Equal(1, manager.OpenCount);

            Window second = manager.ShowOrActivate("notes", CreateHiddenTestWindow);
            Assert.Same(first, second);
            Assert.Equal(1, factoryCalls);
            Assert.Equal(1, manager.OpenCount);

            first.Close();
            Assert.False(manager.IsOpen("notes"));
            Assert.Equal(0, manager.OpenCount);

            Window third = manager.ShowOrActivate("notes", CreateHiddenTestWindow);
            Assert.NotSame(first, third);
            Assert.Equal(2, factoryCalls);
            Assert.True(manager.IsOpen("notes"));
            Assert.Equal(1, manager.OpenCount);

            third.Close();
            Assert.False(manager.IsOpen("notes"));
            Assert.Equal(0, manager.OpenCount);
        });
    }

    [Fact]
    public void CloseAll_ClosesAllOpenWindowsAndResetsOpenCount()
    {
        RunOnSta(() =>
        {
            using var manager = new ToolWindowManager();
            bool notesClosed = false;
            bool focusClosed = false;

            Window notesWindow = manager.ShowOrActivate("notes", () =>
            {
                var window = CreateOffscreenWindow();
                window.Closed += (_, _) => notesClosed = true;
                return window;
            });

            Window focusWindow = manager.ShowOrActivate("focus", () =>
            {
                var window = CreateOffscreenWindow();
                window.Closed += (_, _) => focusClosed = true;
                return window;
            });

            Assert.Equal(2, manager.OpenCount);
            Assert.True(manager.IsOpen("notes"));
            Assert.True(manager.IsOpen("focus"));
            Assert.True(notesWindow.IsVisible);
            Assert.True(focusWindow.IsVisible);

            manager.CloseAll();

            Assert.True(notesClosed);
            Assert.True(focusClosed);
            Assert.False(manager.IsOpen("notes"));
            Assert.False(manager.IsOpen("focus"));
            Assert.Equal(0, manager.OpenCount);

            // Second call must remain a safe no-op.
            manager.CloseAll();
            Assert.Equal(0, manager.OpenCount);
        });
    }

    [Fact]
    public void CloseAll_KeepsWindowTrackedWhenClosingIsCancelled()
    {
        RunOnSta(() =>
        {
            using var manager = new ToolWindowManager();
            int factoryCalls = 0;
            bool cancelClosing = true;
            bool closed = false;

            Window CreateCancellableWindow()
            {
                factoryCalls++;
                var window = CreateOffscreenWindow();
                window.Closing += (_, e) =>
                {
                    if (cancelClosing)
                    {
                        e.Cancel = true;
                    }
                };
                window.Closed += (_, _) => closed = true;
                return window;
            }

            Window first = manager.ShowOrActivate("notes", CreateCancellableWindow);
            Assert.Equal(1, factoryCalls);
            Assert.Equal(1, manager.OpenCount);

            manager.CloseAll();

            Assert.False(closed);
            Assert.True(first.IsVisible);
            Assert.Equal(1, manager.OpenCount);
            Assert.True(manager.IsOpen("notes"));

            Window reused = manager.ShowOrActivate("notes", CreateCancellableWindow);
            Assert.Same(first, reused);
            Assert.Equal(1, factoryCalls);

            cancelClosing = false;
            manager.CloseAll();

            Assert.True(closed);
            Assert.Equal(0, manager.OpenCount);
            Assert.False(manager.IsOpen("notes"));
        });
    }

    [Fact]
    public void Dispose_ClosesOpenWindows_AndRejectsNewWindows()
    {
        RunOnSta(() =>
        {
            var manager = new ToolWindowManager();
            bool closed = false;

            manager.ShowOrActivate("bookshelf", () =>
            {
                var window = CreateOffscreenWindow();
                window.Closed += (_, _) => closed = true;
                return window;
            });

            Assert.Equal(1, manager.OpenCount);

            manager.Dispose();

            Assert.True(closed);
            Assert.Equal(0, manager.OpenCount);
            Assert.False(manager.IsOpen("bookshelf"));
            Assert.Throws<ObjectDisposedException>(() =>
                manager.ShowOrActivate("bookshelf", CreateOffscreenWindow));
        });
    }

    [Fact]
    public void ShowOrActivate_ValidatesKeyAndFactoryArguments()
    {
        RunOnSta(() =>
        {
            using var manager = new ToolWindowManager();

            Assert.Throws<ArgumentException>(() => manager.ShowOrActivate("", CreateOffscreenWindow));
            Assert.Throws<ArgumentException>(() => manager.ShowOrActivate("   ", CreateOffscreenWindow));
            Assert.Throws<ArgumentNullException>(() => manager.ShowOrActivate<Window>("notes", null!));
        });
    }

    private static Window CreateOffscreenWindow() =>
        new()
        {
            Width = 10,
            Height = 10,
            Left = -10000,
            Top = -10000,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Opacity = 0
        };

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
