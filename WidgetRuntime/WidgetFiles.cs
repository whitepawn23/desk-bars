using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace DesktopBars;

/// <summary>Opens widget folders and editable sources with Windows desktop tools.</summary>
internal static class WidgetFiles
{
    /// <summary>Indicates whether a library entry points to an editable source file.</summary>
    internal static bool CanEdit(string path) => Path.GetExtension(path) is ".cs" or ".json";

    /// <summary>Opens the widgets directory, returning a user-facing message if Windows cannot open it.</summary>
    internal static string? OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return "No se pudo abrir la carpeta Widgets.";
        }
    }

    /// <summary>Opens a source in Notepad, passing the filename as a single argument.</summary>
    internal static string? OpenSource(string path)
    {
        try
        {
            var start = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return "No se pudo abrir el archivo de código.";
        }
    }
}
