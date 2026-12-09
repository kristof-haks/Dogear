using Microsoft.UI.Xaml;
using Dogear.Services;

namespace Dogear;

public partial class App : Application
{
    /// <summary>Window/taskbar icon, copied next to the exe.</summary>
    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "Dogear.ico");

    public App()
    {
        try { InitializeComponent(); }
        catch (Exception ex) { Log.Error("App.InitializeComponent", ex); throw; }
        UnhandledException += (_, e) => Log.Error("Unhandled", e.Exception);
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _purgeTimer;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            NoteStore.Instance.Init();
            NoteStore.Instance.PurgeOldTrash();
            Startup.MigrateOldEntry();
            ThemeService.Init();
            WindowManager.RestoreAtStartup(Environment.GetCommandLineArgs().Contains(Startup.SignInArgument));
            WindowManager.InitTray();
            Sync.Init(dispatcher);
            Updater.Init(dispatcher);

            // Notes left in the trash for 7 days are deleted for good (checked hourly while the app runs).
            _purgeTimer = dispatcher.CreateTimer();
            _purgeTimer.Interval = TimeSpan.FromHours(1);
            _purgeTimer.Tick += (_, _) => NoteStore.Instance.PurgeOldTrash();
            _purgeTimer.Start();

            // Later launches are redirected here by Program.RedirectToRunningInstance.
            Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().Activated +=
                (_, _) => dispatcher.TryEnqueue(WindowManager.OnRelaunched);
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            throw;
        }
    }
}

/// <summary>Appends errors to error.log in the data folder (%LOCALAPPDATA%\Dogear).</summary>
public static class Log
{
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
