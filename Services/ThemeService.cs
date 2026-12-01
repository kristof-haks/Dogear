using Microsoft.UI.Dispatching;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace StickyNotes.Services;

/// <summary>Colors for one note in one theme.</summary>
public sealed record NoteColors(
    Color Header,      // focused header / unfocused strip / list card accent
    Color Body,        // note background
    Color Glyph,       // icons on the header
    Color Text,        // note text
    Color Placeholder, // "Take a note..."
    Color Swatch,      // colour shown in the colour picker
    Color Overlay,     // base colour for hover/pressed overlays on the body (black or white)
    Color Accent);     // saturated note colour: list card top strip

public static class Palette
{
    public static readonly string[] Names = { "Yellow", "Green", "Pink", "Purple", "Blue", "Gray", "Charcoal" };

    // Dark mode: saturated note colours on a dark body.
    private static readonly Dictionary<string, Color> DarkHeaders = new()
    {
        ["Yellow"] = Hex("#E0C20C"),
        ["Green"] = Hex("#6CCA5C"),
        ["Pink"] = Hex("#E278C0"),
        ["Purple"] = Hex("#AC73DC"),
        ["Blue"] = Hex("#61C9E2"),
        ["Gray"] = Hex("#8E8E8E"),
        ["Charcoal"] = Hex("#444444"),
    };

    // Light mode: pastel palette (body, header).
    private static readonly Dictionary<string, (Color Body, Color Header)> Light = new()
    {
        ["Yellow"] = (Hex("#FFF7D1"), Hex("#FFF2AB")),
        ["Green"] = (Hex("#E4F9E0"), Hex("#CBF1C4")),
        ["Pink"] = (Hex("#FFE4F1"), Hex("#FFCCE5")),
        ["Purple"] = (Hex("#F2E6FF"), Hex("#E7CFFF")),
        ["Blue"] = (Hex("#E2F1FF"), Hex("#CDE9FF")),
        ["Gray"] = (Hex("#F3F2F1"), Hex("#E0E0E0")),
        ["Charcoal"] = (Hex("#696969"), Hex("#454545")),
    };

    public static NoteColors Get(string name, bool dark)
    {
        if (!DarkHeaders.ContainsKey(name)) name = "Yellow";
        bool charcoal = name == "Charcoal";
        if (dark)
        {
            return new NoteColors(
                Header: DarkHeaders[name],
                Body: Hex("#333333"),
                Glyph: charcoal ? Hex("#E6E6E6") : Hex("#202020"),
                Text: Hex("#F2F2F2"),
                Placeholder: Hex("#9E9E9E"),
                Swatch: DarkHeaders[name],
                Overlay: Colors.White,
                Accent: DarkHeaders[name]);
        }
        var (body, header) = Light[name];
        return new NoteColors(
            Header: header,
            Body: body,
            Glyph: charcoal ? Hex("#F2F2F2") : Hex("#202020"),
            Text: charcoal ? Hex("#FFFFFF") : Hex("#202020"),
            Placeholder: charcoal ? Hex("#D0D0D0") : Hex("#767676"),
            Swatch: header,
            Overlay: charcoal ? Colors.White : Colors.Black,
            Accent: DarkHeaders[name]);
    }

    /// <summary>Colours for the notes list window.</summary>
    public static (Color Background, Color Search, Color Text, Color SubtleText) List(bool dark) => dark
        ? (Hex("#1F1F1F"), Hex("#404040"), Hex("#FFFFFF"), Hex("#A8A8A8"))
        : (Hex("#F7F7F7"), Hex("#E6E6E6"), Hex("#1A1A1A"), Hex("#5C5C5C"));

    public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    public static Color Hex(string hex)
    {
        hex = hex.TrimStart('#');
        byte a = 255;
        int i = 0;
        if (hex.Length == 8) { a = Convert.ToByte(hex[..2], 16); i = 2; }
        return Color.FromArgb(a,
            Convert.ToByte(hex.Substring(i, 2), 16),
            Convert.ToByte(hex.Substring(i + 2, 2), 16),
            Convert.ToByte(hex.Substring(i + 4, 2), 16));
    }

    private static class Colors
    {
        public static readonly Color White = Color.FromArgb(255, 255, 255, 255);
        public static readonly Color Black = Color.FromArgb(255, 0, 0, 0);
    }
}

/// <summary>Tracks the effective light/dark mode ("system", "light" or "dark" setting).</summary>
public static class ThemeService
{
    private static UISettings? _ui;
    private static DispatcherQueue? _dispatcher;

    public static event Action? ThemeChanged;

    /// <summary>"system", "light" or "dark".</summary>
    public static string Mode { get; private set; } = "system";

    public static bool IsDark { get; private set; }

    public static void Init()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _ui = new UISettings();
        _ui.ColorValuesChanged += (_, _) => _dispatcher?.TryEnqueue(Recompute);
        Mode = NoteStore.Instance.GetSetting("theme") ?? "system";
        Recompute();
    }

    public static void SetMode(string mode)
    {
        Mode = mode;
        NoteStore.Instance.SetSetting("theme", mode);
        Recompute();
    }

    private static void Recompute()
    {
        bool dark = Mode switch
        {
            "dark" => true,
            "light" => false,
            _ => SystemIsDark(),
        };
        bool changed = dark != IsDark;
        IsDark = dark;
        if (changed) ThemeChanged?.Invoke();
    }

    private static bool SystemIsDark()
    {
        // Apps use a light foreground colour when the system app mode is dark.
        var fg = _ui!.GetColorValue(UIColorType.Foreground);
        return fg.R > 128;
    }
}
