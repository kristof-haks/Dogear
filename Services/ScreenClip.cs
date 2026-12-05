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
            int failures = 0;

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
                    // The clipboard's stream is served by the snipping tool's process, which can let go of it at any
                    // moment (reading it later failed with "RPC call failed"), so copy it into our memory right away.
                    using var source = await reference.OpenReadAsync();
                    var copy = new InMemoryRandomAccessStream();
                    await RandomAccessStream.CopyAsync(source, copy);
                    copy.Seek(0);
                    return copy;
                }
                catch (Exception ex)
                {
                    // The clipboard can be briefly locked by the snipping tool: try again, but not forever.
                    Log.Error("ScreenClip read", ex);
                    if (++failures >= 8) return null;
                }
            }
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("ScreenClip", ex);
            return null;
        }
        finally
        {
            if (_pending == cts) _pending = null;
        }
    }
}
