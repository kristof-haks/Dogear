using Microsoft.UI.Xaml;
using StickyNotes.Services;

namespace StickyNotes;

public partial class App : Application
{
    /// <summary>Window/taskbar icon, copied next to the exe.</summary>
    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "StickyNotes.ico");

    public App()
    {
        try { InitializeComponent(); }
        catch (Exception ex) { Log.Error("App.InitializeComponent", ex); throw; }
        UnhandledException += (_, e) => Log.Error("Unhandled", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Log.Trace("OnLaunched: store");
            NoteStore.Instance.Init();
            Log.Trace("OnLaunched: theme");
            ThemeService.Init();
            Log.Trace("OnLaunched: windows");
            WindowManager.RestoreAtStartup();

            // Later launches are redirected here by Program.RedirectToRunningInstance.
            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().Activated +=
                (_, _) => dispatcher.TryEnqueue(WindowManager.OnRelaunched);
            Log.Trace("OnLaunched: done");
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            throw;
        }
    }
}

/// <summary>Appends errors to error.log in the data folder (%LOCALAPPDATA%\StickyNotes).</summary>
public static class Log
{
    /// <summary>Startup breadcrumbs (Debug builds only) in trace.log.</summary>
    public static void Trace(string message)
    {
#if !DEBUG
        return;
#endif
        try
        {
            Directory.CreateDirectory(NoteStore.DataFolder);
            File.AppendAllText(Path.Combine(NoteStore.DataFolder, "trace.log"), $"[{DateTime.Now:HH:mm:ss.fff}] {message}\r\n");
        }
        catch { }
    }

    public static void Error(string context, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(NoteStore.DataFolder);
            File.AppendAllText(Path.Combine(NoteStore.DataFolder, "error.log"),
                $"[{DateTime.Now:O}] {context}: {ex}\r\n\r\n");
        }
        catch { /* logging must never throw */ }
    }
}
