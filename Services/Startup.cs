using Microsoft.Win32;

namespace Dogear.Services;

/// <summary>"Run when I sign in to Windows": a value under the current user's Run key pointing at this exe.</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Dogear";
    private const string OldValueName = "StickyNotes"; // used before the app was renamed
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

    /// <summary>
    /// Moves a sign-in entry made before the app was renamed (value "StickyNotes", starting StickyNotes.exe from this
    /// same folder) over to this copy, so updating doesn't turn the setting off.
    /// </summary>
    public static void MigrateOldEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(OldValueName) is not string old) return;
            var oldExe = Path.Combine(AppContext.BaseDirectory, "StickyNotes.exe");
            if (!string.Equals(old.Trim('"'), oldExe, StringComparison.OrdinalIgnoreCase)) return;
            key.DeleteValue(OldValueName, throwOnMissingValue: false);
            key.SetValue(ValueName, Command);
        }
        catch (Exception ex)
        {
            Log.Error("Startup setting", ex);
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
