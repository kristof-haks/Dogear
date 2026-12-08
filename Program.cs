using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Dogear;

/// <summary>Custom entry point: single-instance redirection and startup error logging.</summary>
public static class Program
{
    // A separate data folder (DOGEAR_DATA, for testing) gets its own instance, so it never redirects into the real app.
    // (string.GetHashCode is randomised per process, so use the path text itself.)
    private static readonly string InstanceKey = "Dogear.Main." +
        new string((Environment.GetEnvironmentVariable("DOGEAR_DATA") ?? "").Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("AppDomain", e.ExceptionObject as Exception);
        try
        {
            XamlCheckProcessRequirements();
            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (RedirectToRunningInstance()) return;

            Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
        catch (Exception ex)
        {
            Log.Error("Main", ex);
            throw;
        }
    }

    /// <summary>If the app is already running, hand this launch to it (it shows the notes) and exit.</summary>
    private static bool RedirectToRunningInstance()
    {
        var main = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (main.IsCurrent) return false;

        AllowSetForegroundWindow(main.ProcessId); // let the running instance bring its windows to the front
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        // Redirect off the STA thread, as recommended, and wait for it to finish.
        Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait(TimeSpan.FromSeconds(5));
        return true;
    }
}
