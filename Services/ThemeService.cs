using Microsoft.UI.Dispatching;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Dogear.Services;

/// <summary>Colors for one note in one theme.</summary>
public sealed record NoteColors(
    Color Header,      // focused header / unfocused strip / list card accent
    Color Body,        // note background
    Color Glyph,       // icons on the header
    Color Text,        // note text
    Color Placeholder, // empty-note hint text
    Color Swatch,      // colour shown in the colour picker
    Color Overlay,     // base colour for hover/pressed overlays on the body (black or white)
    Color Accent);     // saturated note colour: list card top strip

public static class Palette
{
    public static readonly string[] Names = { "Lemon", "Peach", "Rose", "Lilac", "Sky", "Mint", "Graphite" };

    /// <summary>The colour new notes get until one is picked.</summary>
    public const string Default = "Lemon";

    /// <summary>The dark note colour: light text and icons in light mode too.</summary>
    public const string DarkNote = "Graphite";

    // Colour names saved before the palette was redesigned, mapped to the closest current colour.
    private static readonly Dictionary<string, string> Renamed = new()
    {
        ["Yellow"] = "Lemon", ["Green"] = "Mint", ["Pink"] = "Rose", ["Purple"] = "Lilac",
        ["Blue"] = "Sky", ["Gray"] = "Graphite", ["Charcoal"] = "Graphite",
    };

    /// <summary>A current colour name for a stored one (older names are mapped; unknown ones become the default).</summary>
    public static string Normalize(string? name) =>
        name != null && Names.Contains(name) ? name : name != null && Renamed.TryGetValue(name, out var n) ? n : Default;

    // Dark mode: saturated note colours on a dark body (also the list cards' accent strip in light mode).
    private static readonly Dictionary<string, Color> DarkHeaders = new()
    {
        ["Lemon"] = Hex("#E9B824"),
        ["Peach"] = Hex("#EE8B4C"),
        ["Rose"] = Hex("#E5607A"),
        ["Lilac"] = Hex("#9877D9"),
        ["Sky"] = Hex("#3F9BDB"),
        ["Mint"] = Hex("#36B58A"),
        ["Graphite"] = Hex("#5B6270"),
    };

    // Light mode: soft palette (body, header).
    private static readonly Dictionary<string, (Color Body, Color Header)> Light = new()
    {
        ["Lemon"] = (Hex("#FDF3C4"), Hex("#F8E28A")),
        ["Peach"] = (Hex("#FDE6D3"), Hex("#F9CBA6")),
        ["Rose"] = (Hex("#FBE1E5"), Hex("#F5C1CA")),
        ["Lilac"] = (Hex("#ECE4F9"), Hex("#D8C9F2")),
        ["Sky"] = (Hex("#DCEEFA"), Hex("#B9DCF4")),
        ["Mint"] = (Hex("#DAF3E8"), Hex("#B3E6D0")),
        ["Graphite"] = (Hex("#4E545E"), Hex("#3A3F47")),
    };

    public static NoteColors Get(string name, bool dark)
    {
        name = Normalize(name);
        bool charcoal = name == DarkNote;
        if (dark)
        {
            return new NoteColors(
                Header: DarkHeaders[name],
                Body: Hex("#2D2F34"),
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
