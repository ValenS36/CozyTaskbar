using System.Windows;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Allows tool windows with close confirmation prompts to bypass prompting during forced teardown.
/// </summary>
public interface IForceClosableWindow
{
    void ForceClose();
}

/// <summary>
/// Manages on-demand productivity popup windows so at most one instance per tool key
/// exists at a time and closed windows are released immediately for garbage collection.
/// </summary>
public sealed class ToolWindowManager : IDisposable
{
    private readonly Dictionary<string, (Window Window, EventHandler ClosedHandler)> _openWindows =
        new(StringComparer.OrdinalIgnoreCase);

    private bool _disposed;

    public int OpenCount => _openWindows.Count;

    public bool IsOpen(string key) =>
        !string.IsNullOrWhiteSpace(key) && _openWindows.ContainsKey(key);

    public TWindow ShowOrActivate<TWindow>(string key, Func<TWindow> factory)
        where TWindow : Window
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        if (_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) existing))
        {
            if (existing.Window is not TWindow typedExisting)
            {
                throw new InvalidOperationException(
                    $"Tool window key '{key}' is already open with type '{existing.Window.GetType().Name}'.");
            }

            if (typedExisting.WindowState == WindowState.Minimized)
            {
                typedExisting.WindowState = WindowState.Normal;
            }

            if (!typedExisting.IsVisible)
            {
                typedExisting.Show();
            }

            typedExisting.Activate();
            return typedExisting;
        }

        TWindow window = factory()
            ?? throw new InvalidOperationException($"Factory for tool window '{key}' returned null.");

        EventHandler? onClosed = null;
        onClosed = (_, _) =>
        {
            window.Closed -= onClosed;
            RemoveIfCurrent(key, window);
        };

        window.Closed += onClosed;
        _openWindows[key] = (window, onClosed);

        try
        {
            window.Show();
        }
        catch
        {
            window.Closed -= onClosed;
            RemoveIfCurrent(key, window);
            throw;
        }

        if (_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) active) &&
            ReferenceEquals(active.Window, window) &&
            window.IsVisible)
        {
            window.Activate();
        }

        return window;
    }

    public bool TryCloseKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) ||
            !_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) entry))
        {
            return true;
        }

        try
        {
            entry.Window.Close();
        }
        catch (InvalidOperationException)
        {
            // Window may already be closed or dispatcher may be shutting down.
            entry.Window.Closed -= entry.ClosedHandler;
            RemoveIfCurrent(key, entry.Window);
            return true;
        }

        return !(_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) current) &&
            ReferenceEquals(current.Window, entry.Window));
    }

    public void CloseAll() => CloseAllCore(force: false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseAllCore(force: true);

        if (_openWindows.Count > 0)
        {
            var residual = _openWindows.Values.ToArray();
            _openWindows.Clear();
            foreach ((Window window, EventHandler closedHandler) in residual)
            {
                window.Closed -= closedHandler;
            }
        }
    }

    private void CloseAllCore(bool force)
    {
        if (_openWindows.Count == 0)
        {
            return;
        }

        var snapshot = _openWindows.ToArray();
        foreach ((string key, (Window window, EventHandler closedHandler)) in snapshot)
        {
            try
            {
                if (force && window is IForceClosableWindow forceClosable)
                {
                    forceClosable.ForceClose();
                }
                else
                {
                    window.Close();
                }
            }
            catch (InvalidOperationException)
            {
                // Window may already be closed or dispatcher may be shutting down.
                window.Closed -= closedHandler;
                RemoveIfCurrent(key, window);
            }
        }
    }

    private void RemoveIfCurrent(string key, Window window)
    {
        if (_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) current) &&
            ReferenceEquals(current.Window, window))
        {
            _openWindows.Remove(key);
        }
    }
}
