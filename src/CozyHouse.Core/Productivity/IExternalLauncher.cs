using System.ComponentModel;
using System.Diagnostics;

namespace CozyHouse.Core.Productivity;

/// <summary>
/// Opens validated book targets (local files or http/https URLs) using the host OS.
/// </summary>
public interface IExternalLauncher
{
    bool TryOpen(string target, out string? errorMessage);
}

/// <summary>
/// Default OS shell launcher backed by <see cref="Process.Start(ProcessStartInfo)"/>.
/// </summary>
public sealed class ShellExternalLauncher : IExternalLauncher
{
    public bool TryOpen(string target, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            errorMessage = "Target buku kosong.";
            return false;
        }

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            errorMessage = null;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception
            or InvalidOperationException
            or FileNotFoundException
            or DirectoryNotFoundException
            or UnauthorizedAccessException
            or PlatformNotSupportedException
            or ArgumentException)
        {
            errorMessage = $"Gagal membuka target buku: {ex.Message}";
            return false;
        }
    }
}
