using CozyHouse.App.Productivity;
using Microsoft.Win32;
using Xunit;

namespace CozyHouse.App.Tests.Productivity;

public sealed class WindowsAutoStartHelperTests : IDisposable
{
    private readonly string _testSubKeyPath;
    private readonly string _testValueName;

    public WindowsAutoStartHelperTests()
    {
        _testSubKeyPath = $@"Software\CozyTaskbarHouse_Tests_{Guid.NewGuid():N}";
        _testValueName = "CozyTaskbarHouseTest";
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(_testSubKeyPath, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void FormatExecutableCommand_QuotesPathAndStripsDuplicateQuotes()
    {
        string formatted = WindowsAutoStartHelper.FormatExecutableCommand(@"C:\Program Files\Cozy House\CozyHouse.App.exe");
        Assert.Equal("\"C:\\Program Files\\Cozy House\\CozyHouse.App.exe\"", formatted);

        string alreadyQuoted = WindowsAutoStartHelper.FormatExecutableCommand("\"C:\\Cozy\\CozyHouse.App.exe\"");
        Assert.Equal("\"C:\\Cozy\\CozyHouse.App.exe\"", alreadyQuoted);
    }

    [Fact]
    public void FormatExecutableCommand_RejectsEmptyOrWhitespace()
    {
        Assert.Throws<ArgumentException>(() => WindowsAutoStartHelper.FormatExecutableCommand("   "));
        Assert.Throws<ArgumentException>(() => WindowsAutoStartHelper.FormatExecutableCommand("\"\""));
    }

    [Fact]
    public void SetEnabled_EnableReadAndDisableInIsolatedHkcuSubKey()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.False(WindowsAutoStartHelper.IsEnabled(_testValueName, _testSubKeyPath));
        Assert.Null(WindowsAutoStartHelper.GetRegisteredCommand(_testValueName, _testSubKeyPath));

        const string fakeExe = @"C:\Portable\CozyHouse.App.exe";
        bool enabledOk = WindowsAutoStartHelper.SetEnabled(true, fakeExe, _testValueName, _testSubKeyPath);
        Assert.True(enabledOk);
        Assert.True(WindowsAutoStartHelper.IsEnabled(_testValueName, _testSubKeyPath));
        Assert.Equal($"\"{fakeExe}\"", WindowsAutoStartHelper.GetRegisteredCommand(_testValueName, _testSubKeyPath));

        bool disabledOk = WindowsAutoStartHelper.SetEnabled(false, null, _testValueName, _testSubKeyPath);
        Assert.True(disabledOk);
        Assert.False(WindowsAutoStartHelper.IsEnabled(_testValueName, _testSubKeyPath));
        Assert.Null(WindowsAutoStartHelper.GetRegisteredCommand(_testValueName, _testSubKeyPath));
    }
}
