using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Dogear.Models;

namespace Dogear.Services;

/// <summary>Exports notes as Markdown files: one .md per note, named after its first line.</summary>
public static class Export
{
    /// <summary>
    /// Asks for a folder (owned by <paramref name="owner"/>), writes the notes there and opens it in Explorer.
    /// Returns false if the user cancelled or writing failed (logged).
    /// </summary>
    public static async Task<bool> PickFolderAndExportAsync(IReadOnlyList<Note> notes, IntPtr owner)
    {
        if (notes.Count == 0) return false;
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        if ((await picker.PickSingleFolderAsync())?.Path is not { } folder) return false;
        try
        {
            ToFolder(notes, folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Export", ex);
            return false;
        }
    }

    /// <summary>Writes each note to <paramref name="folder"/>; returns the files written.</summary>
    public static List<string> ToFolder(IEnumerable<Note> notes, string folder)
    {
        var written = new List<string>();
        var editor = new RichEditBox(); // never shown: only used to read the notes' formatting
        foreach (var note in notes)
        {
            var path = UniquePath(folder, FileName(note));
            File.WriteAllText(path, ToMarkdown(editor, note), new UTF8Encoding(false));
            File.SetLastWriteTime(path, note.Modified.ToLocalTime());
            written.Add(path);
        }
        return written;
    }

    /// <summary>
    /// The note as Markdown: bullets become "- ", checklist items "- [ ] " or "- [x] ", and bold, italic and
    /// strikethrough are kept. Underline and pictures have no Markdown form and are left out.
    /// </summary>
    public static string ToMarkdown(RichEditBox editor, Note note)
    {
        RichText.Load(editor, note.Rtf);
        var doc = editor.Document;
        doc.GetText(TextGetOptions.None, out var all);
        var md = new StringBuilder();
        int pos = 0;
        while (pos < all.Length)
        {
            var para = doc.GetRange(pos, pos);
            para.Expand(TextRangeUnit.Paragraph);
            int end = para.EndPosition;
            if (end <= pos) break;
            md.Append(Paragraph(doc, pos, end, all)).Append('\n');
            pos = end;
        }
        return md.ToString().TrimEnd('\n') + "\n";
    }

    private static string Paragraph(RichEditTextDocument doc, int start, int end, string all)
    {
        if (end > start && all[end - 1] == '\r') end--;
        string prefix = "";
        bool ticked = false;
        var paragraph = all[start..end];
        if (RichText.BoxLength(paragraph) > 0)
        {
            ticked = RichText.IsTicked(paragraph);
            prefix = ticked ? "- [x] " : "- [ ] ";
            start = end - RichText.WithoutBox(paragraph).Length;
        }
        else if (doc.GetRange(start, start).ParagraphFormat.ListType == MarkerType.Bullet)
        {
            prefix = "- ";
        }

        var text = new StringBuilder();
        int pos = start;
        while (pos < end)
        {
            // One run of text with the same formatting at a time.
            var run = doc.GetRange(pos, pos);
            run.Expand(TextRangeUnit.CharacterFormat);
            int runEnd = Math.Min(Math.Max(run.EndPosition, pos + 1), end);
            var f = doc.GetRange(pos, runEnd).CharacterFormat;
            string chunk = Escape(all[pos..runEnd].Replace("￼", "")); // ￼: an embedded picture
            if (chunk.Trim().Length > 0)
            {
                string mark = (f.Bold == FormatEffect.On ? "**" : "") + (f.Italic == FormatEffect.On ? "*" : "")
                    + (f.Strikethrough == FormatEffect.On && !ticked ? "~~" : "");
                // Markdown markers must hug the text, so spaces at either end go outside them.
                string lead = chunk[..(chunk.Length - chunk.TrimStart().Length)], trail = chunk[chunk.TrimEnd().Length..];
                text.Append(lead).Append(mark).Append(chunk.Trim()).Append(Reverse(mark)).Append(trail);
            }
            else text.Append(chunk);
            pos = runEnd;
        }
        string line = text.ToString().Replace('\v', ' ');
        // A line that would read as a Markdown heading, quote or list is escaped.
        if (prefix.Length == 0 && line.Length > 0 && line.TrimStart() is { Length: > 0 } t && t[0] is '#' or '>' or '-' or '+')
            line = "\\" + line.TrimStart();
        return prefix + line;
    }

    private static string Reverse(string mark) => new(mark.Reverse().ToArray());

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace("~", "\\~").Replace("`", "\\`");

    /// <summary>The note's first line, without characters Windows doesn't allow in file names; dated when blank.</summary>
    private static string FileName(Note note)
    {
        var first = note.PlainText.Split('\r', '\n').Select(l => RichText.WithoutBox(l.Trim()).Trim())
            .FirstOrDefault(l => l.Length > 0) ?? "";
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(first.Where(c => !invalid.Contains(c)).ToArray()).Trim(' ', '.');
        if (name.Length > 60) name = name[..60].TrimEnd(' ', '.');
        return name.Length > 0 ? name : $"Note {note.Modified.ToLocalTime():yyyy-MM-dd}";
    }

    private static string UniquePath(string folder, string name)
    {
        var path = Path.Combine(folder, name + ".md");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).md");
        return path;
    }
}
