using Microsoft.Win32;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Manages per-user Windows auto-start registration under
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run with zero elevation required.
/// </summary>
public static class WindowsAutoStartHelper
{
    public const string DefaultRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "CozyTaskbarHouse";

    public static string FormatExecutableCommand(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string trimmed = executablePath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Executable path must not be empty.", nameof(executablePath));
        }

        return $"\"{trimmed}\"";
    }

    public static string? GetRegisteredCommand(
        string valueName = DefaultValueName,
        string registrySubKeyPath = DefaultRunSubKeyPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        ValidateKeyArgs(valueName, registrySubKeyPath);

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(registrySubKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public static bool IsEnabled(
        string valueName = DefaultValueName,
        string registrySubKeyPath = DefaultRunSubKeyPath)
    {
        string? command = GetRegisteredCommand(valueName, registrySubKeyPath);
        return !string.IsNullOrWhiteSpace(command);
    }

    public static bool SetEnabled(
        bool enabled,
        string? executablePath = null,
        string valueName = DefaultValueName,
        string registrySubKeyPath = DefaultRunSubKeyPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        ValidateKeyArgs(valueName, registrySubKeyPath);

        if (enabled)
        {
            string? resolvedExe = string.IsNullOrWhiteSpace(executablePath)
                ? Environment.ProcessPath
                : executablePath;

            if (string.IsNullOrWhiteSpace(resolvedExe))
            {
                return false;
            }

            string command = FormatExecutableCommand(resolvedExe);
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(registrySubKeyPath, writable: true);
            key.SetValue(valueName, command, RegistryValueKind.String);
            return true;
        }

        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(registrySubKeyPath, writable: true))
        {
            key?.DeleteValue(valueName, throwOnMissingValue: false);
        }

        return true;
    }

    private static void ValidateKeyArgs(string valueName, string registrySubKeyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        ArgumentException.ThrowIfNullOrWhiteSpace(registrySubKeyPath);
    }
}
