using Microsoft.Win32;

namespace DeskVault.Win32;

/// <summary>Start with Windows through HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "DeskVault";

    public static string CommandFor(string exePath) => $"\"{exePath}\" --startup";

    public static bool IsEnabled(string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
        var value = key?.GetValue(ValueName) as string;
        return value != null && value.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetEnabled(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (enabled) key.SetValue(ValueName, CommandFor(exePath), RegistryValueKind.String);
        else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
    }
}
