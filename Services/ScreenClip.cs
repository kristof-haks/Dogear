using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace StickyNotes.Services;

/// <summary>
/// Screenshot capture using Windows' own snipping overlay (the Win+Shift+S UI: rectangle, window, free-form, full
/// screen, every monitor and DPI). The snip arrives on the clipboard; we watch for it and return the image.
/// </summary>
public static class ScreenClip
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    // The wait in progress. Windows doesn't report a snip cancelled with Esc, so the previous wait may still be
    // running when the user clicks again; the new click takes over (the image goes to the note clicked last).
    private static CancellationTokenSource? _pending;

    /// <summary>Returns the snipped image, or null if the user cancelled (Esc), started another capture, or nothing
    /// arrived within the timeout.</summary>
    public static async Task<IRandomAccessStream?> CaptureAsync(TimeSpan? timeout = null)
    {
        _pending?.Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;
        try
        {
            uint before = GetClipboardSequenceNumber();
            if (!await Launcher.LaunchUriAsync(new Uri("ms-screenclip:"))) return null;

            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(45));
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(250);
                if (cts.IsCancellationRequested) return null;
                uint now = GetClipboardSequenceNumber();
                if (now == before) continue;
                try
                {
                    var data = Clipboard.GetContent();
                    if (!data.Contains(StandardDataFormats.Bitmap)) { before = now; continue; }
                    var reference = await data.GetBitmapAsync();
                    return await reference.OpenReadAsync();
                }
                catch (Exception ex)
                {
                    Log.Error("ScreenClip read", ex); // clipboard can be briefly locked by the snipping tool
                }
            }
            return null;
        }
        finally
        {
            if (_pending == cts) _pending = null;
        }
    }
}
