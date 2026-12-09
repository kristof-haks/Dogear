using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Dogear.Services;

/// <summary>
/// Checklists: a checklist item is a line that starts with a box character (☐, or ☑ once ticked) and a space, as
/// ordinary text. So it survives saving, sync, search, copy and paste and export without any special format. A
/// ticked item's text is struck through.
/// </summary>
public static partial class RichText
{
    public const char Box = '☐', TickedBox = '☑';

    /// <summary>True when the paragraph containing <paramref name="position"/> starts with a box.</summary>
    public static bool IsChecklistItem(RichEditTextDocument doc, int position) =>
        ParagraphText(doc, ParagraphStart(doc, position)) is { Length: > 0 } t && t[0] is Box or TickedBox;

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
            if (sel.StartPosition - start > 1 || !IsChecklistItem(doc, start)) return;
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
        if (!IsChecklistItem(doc, start)) return false;
        doc.BeginUndoGroup();
        if (ParagraphText(doc, start)[1..].Trim().Length == 0)
        {
            RemoveBox(doc, start);
        }
        else
        {
            sel.TypeText("\r" + Box + " ");
            var box = doc.GetRange(sel.StartPosition - 2, sel.StartPosition);
            box.CharacterFormat.Strikethrough = FormatEffect.Off;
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
        var box = doc.GetRange(start, start + 1);
        box.GetText(TextGetOptions.None, out var c);
        bool tick = c == Box.ToString();
        doc.BeginUndoGroup();
        box.SetText(TextSetOptions.None, (tick ? TickedBox : Box).ToString());
        box.CharacterFormat.Strikethrough = FormatEffect.Off;
        var text = ItemText(doc, start);
        if (text.Length > 0) text.CharacterFormat.Strikethrough = tick ? FormatEffect.On : FormatEffect.Off;
        doc.EndUndoGroup();
        int after = Math.Min(start + 2, ParagraphEnd(doc, start));
        doc.Selection.SetRange(after, after);
    }

    /// <summary>Removes the box (and the space after it) from the line at <paramref name="start"/>, and its strikethrough.</summary>
    private static void RemoveBox(RichEditTextDocument doc, int start)
    {
        var text = ParagraphText(doc, start);
        if (text.Length == 0 || text[0] is not (Box or TickedBox)) return;
        var item = ItemText(doc, start);
        if (item.Length > 0) item.CharacterFormat.Strikethrough = FormatEffect.Off;
        doc.GetRange(start, start + (text.Length > 1 && text[1] == ' ' ? 2 : 1)).SetText(TextSetOptions.None, "");
    }

    /// <summary>The item's text after "☐ ", without the paragraph mark.</summary>
    private static ITextRange ItemText(RichEditTextDocument doc, int start) =>
        doc.GetRange(Math.Min(start + 2, ParagraphEnd(doc, start)), ParagraphEnd(doc, start));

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
