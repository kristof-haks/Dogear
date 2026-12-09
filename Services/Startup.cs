using Microsoft.Win32;

namespace Dogear.Services;

/// <summary>"Run when I sign in to Windows": a value under the current user's Run key pointing at this exe.</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Dogear";
    private const string OldValueName = "StickyNotes"; // used before the app was renamed
    /// <summary>Added to the sign-in command, so the app can tell it was started by Windows (and start quietly in the tray).</summary>
    public const string SignInArgument = "--startup";
    private static string ExePath => $"\"{Environment.ProcessPath}\"";
    private static string Command => $"{ExePath} {SignInArgument}";

    /// <summary>True when Windows will start this copy of the app at sign-in (an entry for a moved or older copy doesn't count).</summary>
    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var value = key?.GetValue(ValueName) as string;
            // Versions before 1.1 wrote the exe path without the argument.
            return string.Equals(value, Command, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, ExePath, StringComparison.OrdinalIgnoreCase);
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
            // An entry from before 1.1 (exe path only): add the sign-in argument.
            if (string.Equals(key?.GetValue(ValueName) as string, ExePath, StringComparison.OrdinalIgnoreCase))
                key!.SetValue(ValueName, Command);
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
