using System.IO;
using System.Security;
using Microsoft.Win32;

namespace DesktopBars;

/// <summary>Manages the DeskBars sign-in command for the current Windows user.</summary>
internal static class WindowsStartup
{
    internal const string Argument = "--startup";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DeskBars";

    /// <summary>Reads the registration, or returns null if Windows denies access.</summary>
    internal static bool? IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string { Length: > 0 };
        }
        catch (Exception error) when (error is UnauthorizedAccessException or SecurityException or IOException)
        {
            return null;
        }
    }

    /// <summary>Updates only the DeskBars entry and returns an error message if the operation fails.</summary>
    internal static string? SetRegistered(bool enabled)
    {
        var executable = Environment.ProcessPath;
        if (enabled && !string.Equals(Path.GetFileName(executable), "DesktopBars.exe", StringComparison.OrdinalIgnoreCase))
            return "Open DesktopBars.exe directly to enable Windows startup.";

        try
        {
            using var key = enabled
                ? Registry.CurrentUser.CreateSubKey(RunKey)
                : Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (enabled)
            {
                if (key is null) return "DeskBars could not open the Windows startup settings.";
                key.SetValue(ValueName, $"\"{executable}\" {Argument}", RegistryValueKind.String);
            }
            else
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or SecurityException or IOException)
        {
            return "DeskBars could not change the Windows startup setting.";
        }
    }
}
