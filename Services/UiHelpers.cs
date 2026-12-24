using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dogear.Services;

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

    /// <summary>
    /// Turns links into plain text. A link can show one address and open another, so only what it shows is kept.
    /// \fldinst holds the hidden address: renamed to a group RTF readers don't know, marked \* so they skip it.
    /// </summary>
    public static string RemoveLinks(string rtf) =>
        LinkRegex().Replace(rtf, m => m.Value == @"\\" ? m.Value : @"\*\dogearnolink");

    // An escaped backslash is matched too (and kept), so text that reads "\fldinst" isn't taken for the real thing.
    [GeneratedRegex(@"\\\\|(?:\\\*\s*)?\\fldinst(?![a-z])")]
    private static partial Regex LinkRegex();

    /// <summary>RTF font size used by notes (half-points): 15px ≈ 11.5pt.</summary>
    public const string NoteFontSizeRtf = @"\fs23";

    /// <summary>
    /// Pasted RTF (Word, Outlook, other notes) keeps bold/italic/underline/strikethrough, bullets and pictures, but
    /// loses its links, fonts, sizes, colours, highlights and paragraph spacing so it matches the note.
    /// </summary>
    public static string CleanPastedRtf(string rtf)
    {
        rtf = RemoveLinks(rtf);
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
    /// Runs that already have the colour are left alone: in an editor every change is an undo step, and this runs
    /// after each autosave, so re-setting them would fill Ctrl+Z with invisible steps.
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
            if (run.CharacterFormat.ForegroundColor != color) run.CharacterFormat.ForegroundColor = color;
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
    public static void FadeOnShowHide(UIElement element, int showMs = 150, int hideMs = 100) =>
        SlideOnShowHide(element, 0, 0, showMs, hideMs);

    /// <summary>
    /// Like <see cref="FadeOnShowHide"/>, and also slides in from (<paramref name="dx"/>, <paramref name="dy"/>)
    /// DIPs away when shown, and back out that way when hidden. <paramref name="showDelayMs"/> holds the element
    /// hidden for a moment first, e.g. until the page it replaces has faded out.
    /// </summary>
    public static void SlideOnShowHide(UIElement element, float dx, float dy, int showMs = 150, int hideMs = 100, int showDelayMs = 0)
    {
        var compositor = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element).Compositor;
        var show = compositor.CreateAnimationGroup();
        var hide = compositor.CreateAnimationGroup();
        show.Add(Fade(compositor, 0, 1, showMs, Decelerate(compositor), showDelayMs));
        hide.Add(Fade(compositor, 1, 0, hideMs, SoftExit(compositor)));
        if (dx != 0 || dy != 0)
        {
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var offset = new System.Numerics.Vector3(dx, dy, 0);
            show.Add(Move(compositor, offset, System.Numerics.Vector3.Zero, showMs, Decelerate(compositor), showDelayMs));
            hide.Add(Move(compositor, System.Numerics.Vector3.Zero, offset, hideMs, SoftExit(compositor)));
        }
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitShowAnimation(element, show);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitHideAnimation(element, hide);
    }

    /// <summary>
    /// Pops an element in: it grows from slightly small with a little overshoot while fading in. Hidden until
    /// <paramref name="delayMs"/> has passed (e.g. while the cards around it fall into place).
    /// </summary>
    public static void PlayPop(FrameworkElement element, int delayMs = 0, int ms = 300)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        visual.CenterPoint = new System.Numerics.Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        visual.StartAnimation("Opacity", Fade(c, 0, 1, ms / 2, Decelerate(c), delayMs));
        var scale = c.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0, new System.Numerics.Vector3(0.85f, 0.85f, 1));
        scale.InsertKeyFrame(1, System.Numerics.Vector3.One, c.CreateCubicBezierEasingFunction(new(0.34f, 1.56f), new(0.64f, 1f)));
        scale.Duration = TimeSpan.FromMilliseconds(ms);
        Delay(scale, delayMs);
        visual.StartAnimation("Scale", scale);
    }

    /// <summary>How long a block falling <paramref name="distance"/> DIPs takes (longer for further, like gravity).</summary>
    public static int FallMs(double distance) => (int)Math.Clamp(170 + Math.Sqrt(Math.Abs(distance)) * 13, 200, 420);

    /// <summary>
    /// Animates an element from where it was drawn (<paramref name="dy"/> DIPs from its new layout position) to its
    /// new place, like a block: moving down it falls (speeding up) and lands with a small bounce; moving up it does
    /// the same upwards, so opening and closing look alike. Starts from wherever the element is
    /// currently drawn, so a move that interrupts another carries on smoothly.
    /// </summary>
    public static void PlayMove(UIElement element, double dy)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(element, true);

        // The whole trip is from where the element is drawn now, which includes what's left of a move still running
        // (a card's height often settles over two layout passes: the first starts a fall, the second adjusts it).
        // Choosing fall or rise from this pass's dy alone would give a mid-fall correction the rise curve, starting
        // the move over and bouncing the wrong way.
        // Several layout passes can also land in one frame (one card closing as another opens). The compositor
        // hasn't drawn the first of those moves yet, so StartingValue is still where the element was before this
        // frame: replace it with one move covering all of this frame's passes, or the earlier ones would be lost
        // and the element would jump.
        double left = 0;
        if (Moves.TryGetValue(element, out var running))
        {
            if (running.Frame == _frame)
            {
                left = running.Left;
                dy += running.Dy;
            }
            else
            {
                double p = (DateTime.UtcNow - running.Start).TotalMilliseconds / running.Ms;
                if (p < 1) left = running.From * (1 - p); // rough, but only its sign and size are needed
            }
        }
        double trip = left + dy;
        Moves.AddOrUpdate(element, new MoveState(DateTime.UtcNow, trip, FallMs(trip), _frame, left, dy));
        if (!_countingFrames)
        {
            _countingFrames = true;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += NextFrame;
        }

        var a = c.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertExpressionKeyFrame(0, $"this.StartingValue + Vector3(0, {dy.ToString(System.Globalization.CultureInfo.InvariantCulture)}, 0)");
        float bump = (float)Math.Min(4, Math.Abs(trip) * 0.04);
        if (trip < 0) // drawn above its place: falls down
        {
            a.InsertKeyFrame(0.72f, System.Numerics.Vector3.Zero, c.CreateCubicBezierEasingFunction(new(0.5f, 0f), new(0.9f, 0.6f)));
            a.InsertKeyFrame(0.86f, new System.Numerics.Vector3(0, -bump, 0), c.CreateCubicBezierEasingFunction(new(0.2f, 0.6f), new(0.4f, 1f)));
            a.InsertKeyFrame(1, System.Numerics.Vector3.Zero, c.CreateCubicBezierEasingFunction(new(0.6f, 0f), new(0.8f, 0.6f)));
        }
        else // drawn below its place: the fall mirrored, rising (speeding up) and settling with a small bounce
        {
            a.InsertKeyFrame(0.72f, System.Numerics.Vector3.Zero, c.CreateCubicBezierEasingFunction(new(0.5f, 0f), new(0.9f, 0.6f)));
            a.InsertKeyFrame(0.86f, new System.Numerics.Vector3(0, bump, 0), c.CreateCubicBezierEasingFunction(new(0.2f, 0.6f), new(0.4f, 1f)));
            a.InsertKeyFrame(1, System.Numerics.Vector3.Zero, c.CreateCubicBezierEasingFunction(new(0.6f, 0f), new(0.8f, 0.6f)));
        }
        a.Duration = TimeSpan.FromMilliseconds(FallMs(trip));
        visual.StartAnimation("Translation", a);
    }

    /// <summary>
    /// When an element grows from <paramref name="from"/> to <paramref name="to"/> DIPs tall, reveals it from the
    /// top down with the same timing and bounce as the fall of the cards below it (<see cref="PlayMove"/> of the
    /// same distance), so the two stay edge to edge. Shrinking slides its bottom edge up instead (see
    /// <see cref="PlayShrink"/>).
    /// </summary>
    public static void PlayGrow(UIElement element, double from, double to, Windows.UI.Color? fill, Action? shrunk)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        // Reopened while still closing: the editor shows, not the fill over it. (Not on a shrink: a closing card's
        // height can settle over two passes, and the second carries on the same slide.)
        if (to > from) RemoveShrinkFill(element);
        Grows.TryGetValue(element, out var running);
        bool revealing = running != null && visual.Clip == running.Clip;
        // A small shrink while a reveal is going is the height settling (a long note first measures a little too
        // tall, then corrects itself a few milliseconds later): keep revealing, towards the corrected height.
        // Dropping the reveal there drew the whole note at once, over the cards below. A shrink back towards where
        // the reveal started is the note closing again before it finished opening (quick clicking): slide shut
        // from wherever the edge has got to.
        bool settling = revealing && to > running!.Origin + (from - running.Origin) / 2;
        if (to < from && !settling)
        {
            Grows.Remove(element);
            PlayShrink(element, from, to, fill, shrunk, revealing ? running!.Clip : null);
            return;
        }
        var clip = running?.Clip;
        if (clip == null || visual.Clip != clip)
        {
            // Absolute edges, generous on every side but the bottom (the element's composition size isn't reliable).
            clip = c.CreateRectangleClip(-10000, -10000, 10000, (float)from);
            visual.Clip = clip;
        }
        // Timed by the whole growth, like the merged fall of the cards below when the height settles over two passes.
        double origin = clip == running?.Clip ? running!.Origin : from;
        float d = (float)Math.Max(0, to - origin), end = (float)to, bump = (float)Math.Min(4, d * 0.04);
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertExpressionKeyFrame(0, "this.StartingValue"); // from wherever an earlier reveal has got to
        a.InsertKeyFrame(0.72f, end, c.CreateCubicBezierEasingFunction(new(0.5f, 0f), new(0.9f, 0.6f)));
        a.InsertKeyFrame(0.86f, end - bump, c.CreateCubicBezierEasingFunction(new(0.2f, 0.6f), new(0.4f, 1f)));
        a.InsertKeyFrame(1, end, c.CreateCubicBezierEasingFunction(new(0.6f, 0f), new(0.8f, 0.6f)));
        a.Duration = TimeSpan.FromMilliseconds(FallMs(d));
        var state = new GrowState(clip, origin);
        Grows.AddOrUpdate(element, state);
        var batch = c.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        clip.StartAnimation("Bottom", a);
        batch.End();
        batch.Completed += (_, _) =>
        {
            // Done: unclip, unless a newer reveal took over meanwhile.
            if (Grows.TryGetValue(element, out var now) && ReferenceEquals(now, state))
            {
                if (visual.Clip == clip) visual.Clip = null;
                Grows.Remove(element);
            }
        };
    }

    /// <summary>
    /// When an element shrinks from <paramref name="from"/> to <paramref name="to"/> DIPs tall (a note closing),
    /// slides its bottom edge up with the same timing as the rise of the cards below it (<see cref="PlayMove"/> of
    /// the same distance), so the two stay edge to edge. The element is already its new size, so the space it gave
    /// up is drawn in <paramref name="fill"/> (its background) until the edge has passed it, or, with no fill, by
    /// the element itself (e.g. a picture of how it looked, reaching past its new size). <paramref name="done"/>
    /// runs when the edge has arrived or a regrow takes over, in the same compositor commit as the clip going.
    /// </summary>
    /// <param name="openingClip">The clip of a reveal still going (closed before it finished opening): the slide
    /// carries on from where that edge is.</param>
    private static void PlayShrink(UIElement element, double from, double to, Windows.UI.Color? fill, Action? done,
        Microsoft.UI.Composition.RectangleClip? openingClip = null)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        // A card's height can settle over two layout passes: carry on from where the edge is, down to the new height.
        bool running = Shrinks.TryGetValue(element, out var state) && visual.Clip == state!.Clip;
        float top = running ? state!.Top : (float)from, d = top - (float)to, bump = Math.Min(4, d * 0.04f);
        if (!running)
        {
            Microsoft.UI.Composition.SpriteVisual? filler = null;
            if (fill is { } color)
            {
                filler = c.CreateSpriteVisual();
                filler.Brush = c.CreateColorBrush(color);
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(element, filler);
            }
            state = new ShrinkState(openingClip ?? c.CreateRectangleClip(-10000, -10000, 10000, top), filler, top, done);
            visual.Clip = state.Clip;
        }
        if (state!.Filler is { } f)
        {
            f.Offset = new(0, (float)to, 0);
            f.Size = new(element.ActualSize.X, d + bump);
        }
        state = state with { }; // a new identity, so only the latest animation cleans up
        Shrinks.AddOrUpdate(element, state);

        // The rise of PlayMove: speeding up, then settling with a small bounce.
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertExpressionKeyFrame(0, "this.StartingValue");
        a.InsertKeyFrame(0.72f, (float)to, c.CreateCubicBezierEasingFunction(new(0.5f, 0f), new(0.9f, 0.6f)));
        a.InsertKeyFrame(0.86f, (float)to + bump, c.CreateCubicBezierEasingFunction(new(0.2f, 0.6f), new(0.4f, 1f)));
        a.InsertKeyFrame(1, (float)to, c.CreateCubicBezierEasingFunction(new(0.6f, 0f), new(0.8f, 0.6f)));
        a.Duration = TimeSpan.FromMilliseconds(FallMs(d));
        var clip = state.Clip;
        var batch = c.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        clip.StartAnimation("Bottom", a);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (!Shrinks.TryGetValue(element, out var now) || !ReferenceEquals(now, state)) return; // a newer one took over
            RemoveShrinkFill(element);
            if (visual.Clip == clip) visual.Clip = null;
        };
    }

    private static void RemoveShrinkFill(UIElement element)
    {
        if (!Shrinks.TryGetValue(element, out var state)) return;
        Shrinks.Remove(element);
        // Hidden in the compositor right away, with the clip: detaching it only takes effect a frame later, and
        // for that frame it showed between the cards below.
        if (state.Filler != null)
        {
            state.Filler.IsVisible = false;
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(element, null);
        }
        state.Done?.Invoke();
    }

    private sealed record ShrinkState(Microsoft.UI.Composition.RectangleClip Clip, Microsoft.UI.Composition.SpriteVisual? Filler, float Top, Action? Done);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, ShrinkState> Shrinks = new();

    private sealed record GrowState(Microsoft.UI.Composition.RectangleClip Clip, double Origin);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, GrowState> Grows = new();

    private sealed record MoveState(DateTime Start, double From, int Ms, int Frame, double Left, double Dy);

    // Frame counter for PlayMove, ticking only on the frame after a move (no per-frame work while nothing moves).
    private static int _frame;
    private static bool _countingFrames;

    private static void NextFrame(object? sender, object e)
    {
        _frame++;
        _countingFrames = false;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= NextFrame;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, MoveState> Moves = new();

    /// <summary>
    /// Makes a menu slide up out of view and fade when it closes (it already slides in when it opens), instead of
    /// vanishing. Covers its open submenus too.
    /// </summary>
    public static void SlideOutOnClose(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase menu)
    {
        bool animating = false, finished = false;
        menu.Closing += (_, e) =>
        {
            if (finished) { finished = false; return; }
            if (menu.XamlRoot is not { } root) return;
            var presenters = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .Select(p => p.Child).OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutPresenter>().ToList();
            if (presenters.Count == 0) return;
            e.Cancel = true;
            if (animating) return;
            animating = true;
            var c = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(presenters[0]).Compositor;
            var batch = c.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
            foreach (var p in presenters)
            {
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(p, true);
                var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(p);
                v.StartAnimation("Opacity", Fade(c, 1, 0, 220, SoftExit(c)));
                v.StartAnimation("Translation", Move(c, System.Numerics.Vector3.Zero, new System.Numerics.Vector3(0, -16, 0), 220, SoftExit(c)));
            }
            batch.End();
            batch.Completed += (_, _) =>
            {
                animating = false;
                finished = true;
                menu.Hide();
            };
        };
    }

    /// <summary>Fades an element out while shrinking it slightly, then calls <paramref name="done"/>.</summary>
    public static void PlayExit(UIElement element, Action done, int ms = 150)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        if (element is FrameworkElement fe)
            visual.CenterPoint = new System.Numerics.Vector3((float)fe.ActualWidth / 2, (float)fe.ActualHeight / 2, 0);
        var batch = c.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", Fade(c, 1, 0, ms, Accelerate(c)));
        var scale = c.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(1, new System.Numerics.Vector3(0.96f, 0.96f, 1), Accelerate(c));
        scale.Duration = TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Scale", scale);
        batch.End();
        batch.Completed += (_, _) => done();
    }

    // Fluent motion curves: things arriving decelerate into place, things leaving accelerate away.
    private static Microsoft.UI.Composition.CompositionEasingFunction Decelerate(Microsoft.UI.Composition.Compositor c) =>
        c.CreateCubicBezierEasingFunction(new(0.1f, 0.9f), new(0.2f, 1f));

    private static Microsoft.UI.Composition.CompositionEasingFunction Accelerate(Microsoft.UI.Composition.Compositor c) =>
        c.CreateCubicBezierEasingFunction(new(0.7f, 0f), new(1f, 0.5f));

    // For menus and pages sliding away: Accelerate bunches the movement into the last few frames, so they seemed to
    // vanish; this spreads it out so leaving looks as deliberate as arriving.
    private static Microsoft.UI.Composition.CompositionEasingFunction SoftExit(Microsoft.UI.Composition.Compositor c) =>
        c.CreateCubicBezierEasingFunction(new(0.4f, 0f), new(0.6f, 1f));

    private static Microsoft.UI.Composition.ScalarKeyFrameAnimation Fade(Microsoft.UI.Composition.Compositor c,
        float from, float to, int ms, Microsoft.UI.Composition.CompositionEasingFunction ease, int delayMs = 0)
    {
        var a = c.CreateScalarKeyFrameAnimation();
        a.Target = "Opacity";
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, ease);
        a.Duration = TimeSpan.FromMilliseconds(ms);
        Delay(a, delayMs);
        return a;
    }

    private static void Delay(Microsoft.UI.Composition.KeyFrameAnimation a, int delayMs)
    {
        if (delayMs <= 0) return;
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = Microsoft.UI.Composition.AnimationDelayBehavior.SetInitialValueBeforeDelay;
    }

    private static Microsoft.UI.Composition.Vector3KeyFrameAnimation Move(Microsoft.UI.Composition.Compositor c,
        System.Numerics.Vector3 from, System.Numerics.Vector3 to, int ms, Microsoft.UI.Composition.CompositionEasingFunction ease, int delayMs = 0)
    {
        var a = c.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, ease);
        a.Duration = TimeSpan.FromMilliseconds(ms);
        Delay(a, delayMs);
        return a;
    }

    public static Windows.UI.Color Darken(Windows.UI.Color c, double amount) => Windows.UI.Color.FromArgb(c.A,
        (byte)(c.R * (1 - amount)), (byte)(c.G * (1 - amount)), (byte)(c.B * (1 - amount)));

    public static string FormatTimestamp(DateTime utc)
    {
        var t = utc.ToLocalTime();
        return t.Date == DateTime.Today ? t.ToString("t") : t.ToString("d");
    }
}
