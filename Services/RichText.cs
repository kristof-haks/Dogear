using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Dogear.Services;

/// <summary>Formatting, load/save, paste and image helpers shared by the note window and the list's inline editor.</summary>
public static partial class RichText
{
    /// <summary>
    /// Loads RTF into an editor. Pass <paramref name="textColor"/> for an editor that is already on screen: text
    /// loaded into a live editor gets the "automatic" colour, which the editor draws black regardless of theme.
    /// </summary>
    public static void Load(RichEditBox editor, string rtf, Windows.UI.Color? textColor = null)
    {
        LoadCore(editor, rtf);
        if (textColor is { } c) ApplyTextColor(editor, c);
        editor.Document.ClearUndoRedoHistory();
    }

    /// <summary>
    /// Gives every run, and text typed at the caret, an explicit colour (stripped again when saving). Only what
    /// doesn't have the colour yet is changed, so calling it again adds nothing to the undo history.
    /// </summary>
    public static void ApplyTextColor(RichEditBox editor, Windows.UI.Color color)
    {
        bool ro = editor.IsReadOnly;
        editor.IsReadOnly = false;
        UiHelpers.ForceTextColor(editor.Document, color);
        var sel = editor.Document.Selection;
        if (sel.Length == 0 && sel.CharacterFormat.ForegroundColor != color) sel.CharacterFormat.ForegroundColor = color;
        editor.IsReadOnly = ro;
    }

    /// <summary>
    /// The editor merges everything typed into one undo step until the caret moves, so one Ctrl+Z could take away
    /// minutes of typing. This ends the step after a short pause in typing, like Word and Notepad do.
    /// </summary>
    public static void UndoStepOnPause(RichEditBox editor)
    {
        var timer = editor.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => EndUndoStep(editor.Document);
        editor.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
    }

    private static void EndUndoStep(RichEditTextDocument doc)
    {
        doc.BeginUndoGroup();
        doc.EndUndoGroup();
    }

    private static void LoadCore(RichEditBox editor, string rtf)
    {
        bool ro = editor.IsReadOnly;
        editor.IsReadOnly = false;
        var doc = editor.Document;
        doc.SetText(TextSetOptions.FormatRtf, string.IsNullOrEmpty(rtf) ? "" : UiHelpers.StripTextColors(UiHelpers.RemoveLinks(rtf)));
        // The editor writes the document's final paragraph mark as a trailing \par; read back, that \par becomes an
        // extra empty line (one more per save/load cycle). Remove that line, but keep the paragraph formatting (e.g.
        // a bullet) of the line before it: it lives in the \par being removed, so it's copied onto the final mark.
        // (Dropping the \par from the RTF instead lost the last line's bullet.)
        doc.GetText(TextGetOptions.None, out var text);
        if (!string.IsNullOrEmpty(rtf) && text.EndsWith("\r\r"))
        {
            int mark = text.Length - 2; // the \r ending the real last line
            var format = doc.GetRange(mark, mark).ParagraphFormat.GetClone();
            doc.GetRange(mark, mark + 1).Delete(TextRangeUnit.Character, 1);
            doc.GetRange(mark, mark).ParagraphFormat.SetClone(format);
        }
        StyleBoxes(doc); // notes ticked before the box font was set
        doc.ClearUndoRedoHistory();
        editor.IsReadOnly = ro;
    }

    public static (string Rtf, string Plain) Read(RichEditBox editor)
    {
        editor.Document.GetText(TextGetOptions.FormatRtf, out var rtf);
        editor.Document.GetText(TextGetOptions.UseCrlf, out var plain);
        return (UiHelpers.StripTextColors(rtf), plain.TrimEnd('\r', '\n'));
    }

    // ---------- formatting ----------

    public static void ToggleBold(RichEditBox e) => e.Document.Selection.CharacterFormat.Bold = FormatEffect.Toggle;
    public static void ToggleItalic(RichEditBox e) => e.Document.Selection.CharacterFormat.Italic = FormatEffect.Toggle;
    public static void ToggleStrikethrough(RichEditBox e) => e.Document.Selection.CharacterFormat.Strikethrough = FormatEffect.Toggle;

    public static void ToggleUnderline(RichEditBox e)
    {
        var f = e.Document.Selection.CharacterFormat;
        f.Underline = f.Underline is UnderlineType.None or UnderlineType.Undefined ? UnderlineType.Single : UnderlineType.None;
    }

    public const string Placeholder = "Write something...";

    /// <summary>
    /// Hides the "Write something..." hint while the first line is a bullet: an empty note can start with one, and
    /// the hint would otherwise be drawn over the bullet.
    /// </summary>
    public static void SyncPlaceholder(RichEditBox e)
    {
        bool bullet = e.Document.GetRange(0, 0).ParagraphFormat.ListType is not (MarkerType.None or MarkerType.Undefined);
        e.PlaceholderText = bullet ? "" : Placeholder;
    }

    /// <summary>Reflects the formatting at the caret in toolbar toggles (bold, italic, underline, strike, bullets/checklist).</summary>
    public static void SyncToggles(RichEditBox e, ToggleButton bold, ToggleButton italic, ToggleButton underline, ToggleButton strike, ToggleButton bullets)
    {
        SyncPlaceholder(e);
        var sel = e.Document.Selection;
        var f = sel.CharacterFormat;
        bold.IsChecked = f.Bold == FormatEffect.On;
        italic.IsChecked = f.Italic == FormatEffect.On;
        underline.IsChecked = f.Underline is not (UnderlineType.None or UnderlineType.Undefined);
        strike.IsChecked = f.Strikethrough == FormatEffect.On;
        bullets.IsChecked = sel.ParagraphFormat.ListType == MarkerType.Bullet || IsChecklistItem(e.Document, sel.StartPosition);
    }

    // ---------- images ----------

    /// <summary>
    /// Inserts an image at the caret as PNG, scaled down to <paramref name="maxWidth"/> DIPs. An image that can't be
    /// read or inserted is logged and skipped (callers are async void button handlers, where a throw ends the app).
    /// </summary>
    public static async Task InsertImageAsync(RichEditBox editor, IRandomAccessStream stream, double maxWidth)
    {
        try
        {
            await InsertImageCoreAsync(editor, stream, maxWidth);
        }
        catch (Exception ex)
        {
            Log.Error("Insert image", ex);
        }
    }

    private static async Task InsertImageCoreAsync(RichEditBox editor, IRandomAccessStream stream, double maxWidth)
    {
        // Re-encode as PNG: the editor silently drops some formats (e.g. clipboard DIBs), and PNG keeps RTF lossless.
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var png = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        png.Seek(0);

        double w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        double max = Math.Max(60, maxWidth);
        if (w > max) { h = h * max / w; w = max; }
        var sel = editor.Document.Selection;
        sel.InsertImage((int)w, (int)h, (int)h, VerticalCharacterAlignment.Baseline, "Image", png);
        sel.Collapse(false);
    }

    // ---------- paste ----------

    /// <summary>
    /// Paste keeps basic formatting, bullets and pictures but adopts the note's font, size and theme colour.
    /// A bitmap on the clipboard (e.g. from Win+Shift+S) is inserted as an image. Calls <paramref name="changed"/> afterwards.
    /// </summary>
    public static async void HandlePaste(RichEditBox editor, TextControlPasteEventArgs e, Func<double> maxImageWidth, Action changed)
    {
        var data = Clipboard.GetContent();
        bool hasRtf = data.Contains(StandardDataFormats.Rtf);
        bool hasBitmap = data.Contains(StandardDataFormats.Bitmap);
        bool hasText = data.Contains(StandardDataFormats.Text);
        if (!hasRtf && !hasBitmap && !hasText) return; // let the editor do whatever it can
        e.Handled = true; // must be set before the first await

        try
        {
            var sel = editor.Document.Selection;
            if (hasRtf)
            {
                sel.SetText(TextSetOptions.FormatRtf, UiHelpers.CleanPastedRtf(await data.GetRtfAsync()));
                sel.Collapse(false);
            }
            else if (hasBitmap)
            {
                var reference = await data.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                await InsertImageAsync(editor, stream, maxImageWidth());
            }
            else
            {
                var text = await data.GetTextAsync();
                sel.SetText(TextSetOptions.None, text.Replace("\r\n", "\r").Replace('\n', '\r'));
                sel.Collapse(false);
            }
            StyleBoxes(editor.Document); // pasted checklist items
            changed();
        }
        catch (Exception ex)
        {
            Log.Error("Paste", ex);
        }
    }

    // ---------- search highlight ----------

    /// <summary>Gives every occurrence of <paramref name="query"/> a highlight background (read-only previews only).</summary>
    public static void Highlight(RichEditBox editor, string query, Windows.UI.Color background, Windows.UI.Color foreground)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        query = query.Trim();
        bool ro = editor.IsReadOnly;
        editor.IsReadOnly = false;
        var doc = editor.Document;
        doc.GetText(TextGetOptions.None, out var all);
        var range = doc.GetRange(0, 0);
        int guard = 0;
        while (guard++ < 500 && range.FindText(query, all.Length, FindOptions.None) > 0)
        {
            range.CharacterFormat.BackgroundColor = background;
            range.CharacterFormat.ForegroundColor = foreground;
            range.Collapse(false);
        }
        editor.IsReadOnly = ro;
    }
}
