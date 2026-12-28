using System.Windows;

namespace CozyHouse.App.Productivity;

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

    public void CloseAll()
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
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // Window may already be closed or dispatcher may be shutting down.
                window.Closed -= closedHandler;
                RemoveIfCurrent(key, window);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseAll();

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

    private void RemoveIfCurrent(string key, Window window)
    {
        if (_openWindows.TryGetValue(key, out (Window Window, EventHandler ClosedHandler) current) &&
            ReferenceEquals(current.Window, window))
        {
            _openWindows.Remove(key);
        }
    }
}
