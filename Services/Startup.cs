using Microsoft.Win32;

namespace StickyNotes.Services;

/// <summary>"Run when I sign in to Windows": a value under the current user's Run key pointing at this exe.</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "StickyNotes";
    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>True when Windows will start this copy of the app at sign-in (an entry for a moved or older copy doesn't count).</summary>
    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error("Startup setting", ex);
        }
    }
}
