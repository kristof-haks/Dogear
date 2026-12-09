using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Dogear.Services;

/// <summary>
/// Checklists: a checklist item is a line that starts with a box character (☐, or 🗹 once ticked) and a space, as
/// ordinary text. So it survives saving, sync, search, copy and paste and export without any special format. A
/// ticked item's text is struck through.
/// </summary>
public static partial class RichText
{
    /// <summary>An empty box (U+2610).</summary>
    public const char Box = (char)0x2610;

    /// <summary>
    /// A ticked box: U+1F5F9, two UTF-16 characters. Not ☑ (U+2611), which Windows draws as a coloured emoji (bigger
    /// and offset from the empty box) whatever the font.
    /// </summary>
    public static readonly string TickedBox = char.ConvertFromUtf32(0x1F5F9);

    /// <summary>The ticked box used by the first checklist build; turned into <see cref="TickedBox"/> on load.</summary>
    private const char OldTickedBox = (char)0x2611;

    /// <summary>Both boxes are drawn in this font (Segoe UI has no box characters), so they match.</summary>
    private const string BoxFont = "Segoe UI Symbol";

    /// <summary>How many characters the box at the start of <paramref name="line"/> takes: 0 when it isn't a checklist item.</summary>
    public static int BoxLength(string line) =>
        line.StartsWith(TickedBox, StringComparison.Ordinal) ? TickedBox.Length
        : line.Length > 0 && line[0] is Box or OldTickedBox ? 1 : 0;

    /// <summary>True when <paramref name="line"/> starts with a ticked box.</summary>
    public static bool IsTicked(string line) =>
        line.StartsWith(TickedBox, StringComparison.Ordinal) || (line.Length > 0 && line[0] == OldTickedBox);

    /// <summary>Removes a leading box (and the space after it) from <paramref name="line"/>.</summary>
    public static string WithoutBox(string line)
    {
        int n = BoxLength(line);
        return n == 0 ? line : line[(n < line.Length && line[n] == ' ' ? n + 1 : n)..];
    }

    /// <summary>
    /// Gives every box in the document the box font, after loading or pasting text that has boxes, and swaps the
    /// old ticked box for the new one.
    /// </summary>
    public static void StyleBoxes(RichEditTextDocument doc)
    {
        doc.GetText(TextGetOptions.None, out var text);
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == OldTickedBox)
            {
                doc.GetRange(i, i + 1).SetText(TextSetOptions.None, TickedBox);
                StyleBox(doc, i, TickedBox.Length);
            }
            else if (text[i] == Box || (char.IsHighSurrogate(text[i]) && text.AsSpan(i).StartsWith(TickedBox)))
            {
                int n = text[i] == Box ? 1 : TickedBox.Length;
                if (doc.GetRange(i, i + n).CharacterFormat.Name != BoxFont) StyleBox(doc, i, n);
            }
        }
    }

    private static void StyleBox(RichEditTextDocument doc, int position, int length) =>
        doc.GetRange(position, position + length).CharacterFormat.Name = BoxFont;

    /// <summary>True when the paragraph containing <paramref name="position"/> starts with a box.</summary>
    public static bool IsChecklistItem(RichEditTextDocument doc, int position) =>
        BoxLength(ParagraphText(doc, ParagraphStart(doc, position))) > 0;

    /// <summary>
    /// The bullet button (and Ctrl+Shift+L): plain lines become bullets, bullets become checklist items, and checklist
    /// items go back to plain lines. Acts on every line in the selection, as one undo step.
    /// </summary>
    public static void CycleList(RichEditBox e)
    {
        var doc = e.Document;
        var sel = doc.Selection;
        var starts = SelectedParagraphStarts(doc);
        bool checklist = IsChecklistItem(doc, starts[0]);
        bool bullets = !checklist && sel.ParagraphFormat.ListType == MarkerType.Bullet;

        doc.BeginUndoGroup();
        if (checklist)
        {
            for (int i = starts.Count - 1; i >= 0; i--) RemoveBox(doc, starts[i]);
        }
        else if (bullets)
        {
            sel.ParagraphFormat.ListType = MarkerType.None;
            // From the last line up, so earlier positions don't move.
            for (int i = starts.Count - 1; i >= 0; i--)
            {
                var at = doc.GetRange(starts[i], starts[i]);
                at.SetText(TextSetOptions.None, Box + " ");
                at.CharacterFormat.Strikethrough = FormatEffect.Off;
                StyleBox(doc, starts[i], 1);
            }
        }
        else
        {
            sel.ParagraphFormat.ListType = MarkerType.Bullet;
        }
        doc.EndUndoGroup();
    }

    /// <summary>Lets the user tick boxes with a click, and continues (or ends) a checklist on Enter.</summary>
    public static void EnableChecklists(RichEditBox e)
    {
        e.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, args) =>
        {
            if (e.IsReadOnly || args.GetCurrentPoint(e).Properties.PointerUpdateKind != Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased) return;
            var doc = e.Document;
            var sel = doc.Selection;
            if (sel.Length != 0) return; // a drag that selected text
            // A click on the box puts the caret just before or just after it.
            int start = ParagraphStart(doc, sel.StartPosition);
            int box = BoxLength(ParagraphText(doc, start));
            if (box == 0 || sel.StartPosition - start > box) return;
            ToggleBox(doc, start);
        }), handledEventsToo: true);

        e.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter && !IsDown(VirtualKey.Shift) && !IsDown(VirtualKey.Control))
                args.Handled = ChecklistEnter(e.Document);
        };
    }

    /// <summary>
    /// Enter on a checklist item starts a new item; Enter on an empty item ends the checklist, like it does for bullets.
    /// Returns false (letting the editor handle Enter) when the caret isn't in a checklist item.
    /// </summary>
    internal static bool ChecklistEnter(RichEditTextDocument doc)
    {
        var sel = doc.Selection;
        if (sel.Length != 0) return false;
        int start = ParagraphStart(doc, sel.StartPosition);
        var line = ParagraphText(doc, start);
        if (BoxLength(line) == 0) return false;
        doc.BeginUndoGroup();
        if (WithoutBox(line).Trim().Length == 0)
        {
            RemoveBox(doc, start);
        }
        else
        {
            sel.TypeText("\r" + Box + " ");
            var box = doc.GetRange(sel.StartPosition - 2, sel.StartPosition);
            box.CharacterFormat.Strikethrough = FormatEffect.Off;
            StyleBox(doc, sel.StartPosition - 2, 1);
            sel.CharacterFormat.Strikethrough = FormatEffect.Off; // what's typed next isn't ticked
        }
        doc.EndUndoGroup();
        return true;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>Ticks or unticks the box at <paramref name="start"/>, striking the item's text through when ticked.</summary>
    internal static void ToggleBox(RichEditTextDocument doc, int start)
    {
        var line = ParagraphText(doc, start);
        bool tick = !IsTicked(line);
        string next = tick ? TickedBox : Box.ToString();
        doc.BeginUndoGroup();
        var box = doc.GetRange(start, start + BoxLength(line));
        box.SetText(TextSetOptions.None, next);
        box.CharacterFormat.Strikethrough = FormatEffect.Off;
        StyleBox(doc, start, next.Length);
        var text = ItemText(doc, start, next.Length);
        if (text.Length > 0) text.CharacterFormat.Strikethrough = tick ? FormatEffect.On : FormatEffect.Off;
        doc.EndUndoGroup();
        int after = Math.Min(start + next.Length + 1, ParagraphEnd(doc, start));
        doc.Selection.SetRange(after, after);
    }

    /// <summary>Removes the box (and the space after it) from the line at <paramref name="start"/>, and its strikethrough.</summary>
    private static void RemoveBox(RichEditTextDocument doc, int start)
    {
        var line = ParagraphText(doc, start);
        int n = BoxLength(line);
        if (n == 0) return;
        var item = ItemText(doc, start, n);
        if (item.Length > 0) item.CharacterFormat.Strikethrough = FormatEffect.Off;
        doc.GetRange(start, start + (line.Length > n && line[n] == ' ' ? n + 1 : n)).SetText(TextSetOptions.None, "");
    }

    /// <summary>The item's text after the box and its space, without the paragraph mark.</summary>
    private static ITextRange ItemText(RichEditTextDocument doc, int start, int boxLength) =>
        doc.GetRange(Math.Min(start + boxLength + 1, ParagraphEnd(doc, start)), ParagraphEnd(doc, start));

    private static int ParagraphStart(RichEditTextDocument doc, int position)
    {
        var r = doc.GetRange(position, position);
        r.StartOf(TextRangeUnit.Paragraph, false);
        return r.StartPosition;
    }

    /// <summary>End of the paragraph's text, before its paragraph mark.</summary>
    private static int ParagraphEnd(RichEditTextDocument doc, int start)
    {
        var r = doc.GetRange(start, start);
        r.Expand(TextRangeUnit.Paragraph);
        r.GetText(TextGetOptions.None, out var t);
        return t.EndsWith('\r') ? r.EndPosition - 1 : r.EndPosition;
    }

    private static string ParagraphText(RichEditTextDocument doc, int start)
    {
        doc.GetRange(start, ParagraphEnd(doc, start)).GetText(TextGetOptions.None, out var t);
        return t;
    }

    /// <summary>Start positions of every paragraph the selection touches.</summary>
    private static List<int> SelectedParagraphStarts(RichEditTextDocument doc)
    {
        var sel = doc.Selection;
        var starts = new List<int>();
        int pos = ParagraphStart(doc, sel.StartPosition);
        while (true)
        {
            starts.Add(pos);
            var r = doc.GetRange(pos, pos);
            r.Expand(TextRangeUnit.Paragraph);
            if (r.EndPosition >= sel.EndPosition || r.EndPosition <= pos) break;
            pos = r.EndPosition;
            r.GetText(TextGetOptions.None, out var t);
            if (!t.EndsWith('\r')) break; // the last paragraph
        }
        return starts;
    }
}
