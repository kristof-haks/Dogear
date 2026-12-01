using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace StickyNotes.Interop;

/// <summary>
/// Makes one XAML element the window's drag area (caption region) without using WinUI's custom-title-bar mode.
/// That mode pushes the window content 1px down, which shows up as a black line along the top edge.
/// Call <see cref="Detach"/> when the window closes.
/// </summary>
internal sealed class DragRegion
{
    private readonly InputNonClientPointerSource _source; // looked up once, while the window certainly exists
    private FrameworkElement? _element;
    private RectInt32 _last;
    private bool _detached;

    public DragRegion(AppWindow appWindow) => _source = InputNonClientPointerSource.GetForWindowId(appWindow.Id);

    /// <summary>Switches the drag area to <paramref name="element"/> (e.g. when the list shows its settings page).</summary>
    public void Set(FrameworkElement element)
    {
        if (_detached) return;
        Unsubscribe();
        _element = element;
        _element.SizeChanged += OnChanged;
        _element.LayoutUpdated += OnLayoutUpdated; // also catches moves (e.g. a header button appearing)
        Update();
    }

    /// <summary>Stops tracking. Layout can still run while a window is closing, after its non-client source is gone.</summary>
    public void Detach()
    {
        _detached = true;
        Unsubscribe();
        _element = null;
    }

    private void Unsubscribe()
    {
        if (_element == null) return;
        _element.SizeChanged -= OnChanged;
        _element.LayoutUpdated -= OnLayoutUpdated;
    }

    private void OnChanged(object sender, SizeChangedEventArgs e) => Update();
    private void OnLayoutUpdated(object? sender, object e) => Update();

    private void Update()
    {
        if (_detached || _element?.XamlRoot == null) return;
        double scale = _element.XamlRoot.RasterizationScale;
        RectInt32 rect;
        if (_element.Visibility != Visibility.Visible || _element.ActualWidth <= 0)
        {
            rect = new RectInt32(0, 0, 0, 0);
        }
        else
        {
            var origin = _element.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            rect = new RectInt32((int)Math.Round(origin.X * scale), (int)Math.Round(origin.Y * scale),
                (int)Math.Round(_element.ActualWidth * scale), (int)Math.Round(_element.ActualHeight * scale));
        }
        if (rect.Equals(_last)) return;
        _last = rect;
        try
        {
            _source.SetRegionRects(NonClientRegionKind.Caption, rect.Width > 0 ? new[] { rect } : Array.Empty<RectInt32>());
        }
        catch (Exception ex)
        {
            // The window is going away; a drag area no longer matters and must never take the app down.
            Log.Error("Updating the drag area", ex);
            Detach();
        }
    }
}
