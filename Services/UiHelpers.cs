using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace StickyNotes.Services;

public static partial class UiHelpers
{
    public static readonly SolidColorBrush Transparent = new(Colors.Transparent);

    /// <summary>
    /// Notes don't support coloured text. Removing explicit colours (e.g. from pasted text) lets every run use the
    /// editor's theme foreground, so text stays readable when switching between light and dark mode.
    /// </summary>
    public static string StripTextColors(string rtf) => ColorTableRegex().Replace(CfRegex().Replace(rtf, ""), "");

    [GeneratedRegex(@"\\cf\d+ ?")]
    private static partial Regex CfRegex();

    // With every \cf reference gone the colour table is unused; dropping it keeps the saved RTF identical whether or
    // not the editor applied an explicit theme colour (so unchanged notes aren't re-saved as "modified").
    [GeneratedRegex(@"\{\\colortbl[^{}]*\}\r?\n?")]
    private static partial Regex ColorTableRegex();

    /// <summary>RTF font size used by notes (half-points): 15px ≈ 11.5pt.</summary>
    public const string NoteFontSizeRtf = @"\fs23";

    /// <summary>
    /// Pasted RTF (Word, Outlook, other notes) keeps bold/italic/underline/strikethrough, bullets and pictures, but
    /// loses its fonts, sizes, colours, highlights and paragraph spacing so it matches the note.
    /// </summary>
    public static string CleanPastedRtf(string rtf)
    {
        rtf = FontRefRegex().Replace(rtf, "");                           // \f3 font switches (before the table is rebuilt)
        rtf = FontTableRegex().Replace(rtf, @"{\fonttbl{\f0\fnil Segoe UI Variable;}}");
        rtf = DropRegex().Replace(rtf, "");                              // colours, highlights, spacing, kerning
        rtf = FontSizeRegex().Replace(rtf, NoteFontSizeRtf);              // every explicit size -> note size
        rtf = PlainRegex().Replace(rtf, @"\plain" + NoteFontSizeRtf);     // \plain resets to 12pt otherwise
        rtf = HeaderRegex().Replace(rtf, @"{\rtf1" + NoteFontSizeRtf + " ", 1); // default size for runs with none
        return rtf;
    }

    [GeneratedRegex(@"\\f\d+ ?")]
    private static partial Regex FontRefRegex();

    // {\fonttbl ...} with up to two levels of nested groups (font entries, panose/alt names).
    [GeneratedRegex(@"\{\\fonttbl(?:[^{}]|\{(?:[^{}]|\{[^{}]*\})*\})*\}")]
    private static partial Regex FontTableRegex();

    [GeneratedRegex(@"\\(?:cf|cb|highlight|chcbpat|chshdng|cbpat|sa|sb|slmult|sl|expndtw|expnd|kerning|charscalex)-?\d+ ?")]
    private static partial Regex DropRegex();

    [GeneratedRegex(@"\\fs\d+")]
    private static partial Regex FontSizeRegex();

    [GeneratedRegex(@"\\plain(?![a-z])")]
    private static partial Regex PlainRegex();

    [GeneratedRegex(@"^\{\\rtf1")]
    private static partial Regex HeaderRegex();

    /// <summary>Lightweight styling for TextBox/RichEditBox: flat, no border or focus underline, given colours.</summary>
    public static void StyleTextControl(ResourceDictionary r, Brush background, Brush foreground, Brush placeholder)
    {
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            r["TextControlBackground" + state] = background;
            r["TextControlBorderBrush" + state] = Transparent;
            r["TextControlForeground" + state] = foreground;
            r["TextControlPlaceholderForeground" + state] = placeholder;
        }
        r["TextControlBorderThemeThickness"] = new Thickness(0);
        r["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
    }

    /// <summary>Maps Button lightweight-styling keys to the given brushes.</summary>
    public static void StyleButton(ResourceDictionary r, Brush fg, Brush bg, Brush hover, Brush pressed)
    {
        r["ButtonBackground"] = bg;
        r["ButtonBackgroundPointerOver"] = hover;
        r["ButtonBackgroundPressed"] = pressed;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            r["ButtonForeground" + state] = fg;
            r["ButtonBorderBrush" + state] = Transparent;
        }
    }

    /// <summary>
    /// Sets the text colour run by run (each run has uniform formatting, so nothing else changes).
    /// Used for read-only previews, where the editor's automatic colour isn't reliably the theme foreground.
    /// </summary>
    public static void ForceTextColor(Microsoft.UI.Text.RichEditTextDocument doc, Windows.UI.Color color)
    {
        doc.GetText(Microsoft.UI.Text.TextGetOptions.None, out var all);
        int length = all.Length, pos = 0;
        while (pos < length)
        {
            var run = doc.GetRange(pos, pos);
            run.Expand(Microsoft.UI.Text.TextRangeUnit.CharacterFormat);
            if (run.EndPosition <= pos) run.SetRange(pos, pos + 1);
            run.CharacterFormat.ForegroundColor = color;
            pos = run.EndPosition;
        }
    }

    /// <summary>Gives icon-only buttons an accessible name (for Narrator and UI automation) taken from their tooltip.</summary>
    public static void NameButtonsFromTooltips(DependencyObject root)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase b
                && string.IsNullOrEmpty(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b))
                && Microsoft.UI.Xaml.Controls.ToolTipService.GetToolTip(b) is string tip)
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tip);
            NameButtonsFromTooltips(child);
        }
    }

    /// <summary>
    /// Fits a row of formatting buttons into <paramref name="available"/> DIPs: full spacing when there's room, then
    /// tighter gaps, then narrower buttons (32 down to 28).
    /// </summary>
    public static void FitToolbar(Microsoft.UI.Xaml.Controls.StackPanel bar, double available, double maxSpacing)
    {
        var buttons = bar.Children.OfType<FrameworkElement>().ToList();
        int n = buttons.Count;
        if (n < 2 || available <= 0) return;
        double spacing = Math.Clamp((available - n * 32) / (n - 1), 0, maxSpacing);
        double width = spacing > 0 ? 32 : Math.Clamp(available / n, 28, 32);
        bar.Spacing = spacing;
        foreach (var b in buttons) b.Width = width;
    }

    /// <summary>Fades the element in when it becomes Visible and out when it's Collapsed, instead of popping.</summary>
    public static void FadeOnShowHide(UIElement element, int showMs = 150, int hideMs = 100)
    {
        var compositor = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element).Compositor;
        Microsoft.UI.Composition.ScalarKeyFrameAnimation Fade(float from, float to, int ms)
        {
            var a = compositor.CreateScalarKeyFrameAnimation();
            a.Target = "Opacity";
            a.InsertKeyFrame(0, from);
            a.InsertKeyFrame(1, to);
            a.Duration = TimeSpan.FromMilliseconds(ms);
            return a;
        }
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitShowAnimation(element, Fade(0, 1, showMs));
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitHideAnimation(element, Fade(1, 0, hideMs));
    }

    /// <summary>Eases a layout property (e.g. Height) from its current value to <paramref name="to"/>.</summary>
    public static Microsoft.UI.Xaml.Media.Animation.Storyboard AnimateTo(DependencyObject target, string property, double to, int ms)
    {
        var anim = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EnableDependentAnimation = true,
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut },
        };
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, target);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
        sb.Begin();
        return sb;
    }

    public static Windows.UI.Color Darken(Windows.UI.Color c, double amount) => Windows.UI.Color.FromArgb(c.A,
        (byte)(c.R * (1 - amount)), (byte)(c.G * (1 - amount)), (byte)(c.B * (1 - amount)));

    public static string FormatTimestamp(DateTime utc)
    {
        var t = utc.ToLocalTime();
        return t.Date == DateTime.Today ? t.ToString("t") : t.ToString("d");
    }
}
