using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;

namespace Dogear.Services;

/// <summary>
/// Looks for a newer Dogear on GitHub (once a day, unless turned off in Settings) and installs it when the user asks.
/// The only request is for the latest release's public details; nothing about the user or their notes is sent.
/// </summary>
public static class Updater
{
    private const string DefaultUrl = "https://api.github.com/repos/kristof-haks/Dogear/releases/latest";
    // Written by the installer (Inno Setup, from its AppId): where this PC's installed copy lives.
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{305247FD-F005-4AEC-8F0D-D311876FC7C3}_is1";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    // DOGEAR_UPDATE_URL points the check at a test server instead of GitHub (and checks soon after start).
    private static readonly string? TestUrl = Environment.GetEnvironmentVariable("DOGEAR_UPDATE_URL") is { Length: > 0 } u ? u : null;

    // (Before Http, which uses it: static fields are set in order.)
    public static Version Current { get; } = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
    public static string CurrentName => Current.ToString(3);
    private static readonly HttpClient Http = CreateClient();
    private static DispatcherQueue? _ui;
    private static DispatcherQueueTimer? _timer;

    public sealed record Release(Version Version, string Page, string? Setup, string? Sums)
    {
        public string Name => Version.ToString(3);
    }

    /// <summary>The newer release, if one was found (null when this copy is up to date).</summary>
    public static Release? Latest { get; private set; }

    /// <summary>For the banner and the settings page: what the last check or download did.</summary>
    public static string Status { get; private set; } = "";

    /// <summary>True while the update is downloading.</summary>
    public static bool Busy { get; private set; }

    /// <summary>Raised (on the UI thread) when <see cref="Latest"/>, <see cref="Status"/> or <see cref="Busy"/> change.</summary>
    public static event Action? Changed;

    /// <summary>
    /// True when this copy is the one the installer put on this PC, so the installer can update it in place. A copy
    /// from the portable zip (or built from source) gets a link to the download page instead.
    /// </summary>
    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string folder && folder.Length > 0
                && string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetDirectoryName(Environment.ProcessPath),
                    StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The user closed the banner for this version (it comes back for a newer one; the tray menu still offers it).</summary>
    public static bool BannerDismissed => Latest is { } r && NoteStore.Instance.GetSetting("updateDismissed") == r.Name;

    public static void DismissBanner()
    {
        if (Latest is { } r) NoteStore.Instance.SetSetting("updateDismissed", r.Name);
        Changed?.Invoke();
    }

    public static void Init(DispatcherQueue ui)
    {
        _ui = ui;
        Latest = Load(); // found by an earlier check, so the offer survives a restart
        if (Latest != null) Set(status: $"Dogear {Latest.Name} is available.");
        // First check shortly after start (not during it), then hourly: each one only asks GitHub once a day is up.
        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(TestUrl != null ? 3 : 60);
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            if (IsDue()) _ = CheckAsync(manual: false);
        };
        _timer.Start();
    }

    private static bool IsDue() =>
        !DateTime.TryParse(NoteStore.Instance.GetSetting("lastUpdateCheck"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
        || DateTime.UtcNow - last >= CheckEvery;

    /// <summary>Asks GitHub for the latest release. Automatic checks do nothing while the setting is off.</summary>
    public static async Task CheckAsync(bool manual)
    {
        if (!manual && !NoteStore.Instance.AutoUpdate) return;
        if (manual) Set(status: "Checking…");
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(TestUrl ?? DefaultUrl));
            var release = Parse(doc.RootElement);
            NoteStore.Instance.SetSetting("lastUpdateCheck", DateTime.UtcNow.ToString("O"));
            bool newer = release != null && release.Version > Current;
            NoteStore.Instance.SetSetting("updateLatest", newer ? Serialize(release!) : "");
            Latest = newer ? release : null;
            Set(status: newer ? $"Dogear {release!.Name} is available." : "You're up to date.");
        }
        catch (Exception)
        {
            // Offline, or GitHub didn't answer: try again at the next check. Not logged (being offline is normal).
            Set(status: manual ? "Couldn't reach GitHub. Check your internet connection and try again." : Status);
        }
    }

    /// <summary>
    /// Installed copy: downloads the new installer, checks it against the release's SHA-256 list, starts it and quits
    /// (the installer opens Dogear again with the same notes open). Portable copy: opens the download page.
    /// </summary>
    public static async Task InstallAsync()
    {
        if (Latest is not { } release || Busy) return;
        if (!IsInstalled || release.Setup == null || release.Sums == null) { OpenPage(); return; }

        Busy = true;
        Set(status: "Downloading the update…");
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "Dogear-Update");
            Directory.CreateDirectory(folder);
            var fileName = $"Dogear-Setup-{release.Name}.exe";
            var file = Path.Combine(folder, fileName);
            var sums = await Http.GetStringAsync(release.Sums);
            var expected = sums.Split('\n')
                .Select(l => l.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(p => p.Length == 2 && p[1].Trim().TrimStart('*') == fileName)?[0]
                ?? throw new InvalidDataException($"{fileName} isn't listed in SHA256SUMS.txt");
            await using (var download = await Http.GetStreamAsync(release.Setup))
            await using (var output = File.Create(file))
                await download.CopyToAsync(output);
            string actual;
            await using (var input = File.OpenRead(file))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(input));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(file);
                throw new InvalidDataException($"{fileName} doesn't match its SHA-256 (got {actual}, expected {expected})");
            }

            // /FROMAPP: the installer opens Dogear again when it's done (see installer\Dogear.iss).
            Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /FROMAPP") { UseShellExecute = true });
            WindowManager.Quit();
        }
        catch (Exception ex)
        {
            Log.Error("Update", ex);
            Busy = false;
            Set(status: "Couldn't download the update. Try again later.");
        }
    }

    /// <summary>Opens the release page (what's new, and the downloads).</summary>
    public static void OpenPage()
    {
        if (Latest is { } r && IsWebAddress(r.Page)) Process.Start(new ProcessStartInfo(r.Page) { UseShellExecute = true });
    }

    private static void Set(string status)
    {
        Status = status;
        if (_ui == null || _ui.HasThreadAccess) Changed?.Invoke();
        else _ui.TryEnqueue(() => Changed?.Invoke());
    }

    private static Release? Parse(JsonElement json)
    {
        if (!json.TryGetProperty("tag_name", out var tag) || !Version.TryParse(tag.GetString()?.TrimStart('v'), out var version)) return null;
        var page = json.TryGetProperty("html_url", out var p) ? p.GetString() : null;
        if (page == null || !IsWebAddress(page)) return null;
        string? Asset(string name)
        {
            if (!json.TryGetProperty("assets", out var assets)) return null;
            foreach (var a in assets.EnumerateArray())
                if (a.GetProperty("name").GetString() == name && a.GetProperty("browser_download_url").GetString() is { } url && IsWebAddress(url))
                    return url;
            return null;
        }
        var v = new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
        return new Release(v, page, Asset($"Dogear-Setup-{v.ToString(3)}.exe"), Asset("SHA256SUMS.txt"));
    }

    // Only https (plain http only to this PC, for the tests' local server).
    private static bool IsWebAddress(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    private static string Serialize(Release r) => string.Join('\n', r.Name, r.Page, r.Setup ?? "", r.Sums ?? "");

    private static Release? Load()
    {
        var parts = NoteStore.Instance.GetSetting("updateLatest")?.Split('\n');
        if (parts is not { Length: 4 } || !Version.TryParse(parts[0], out var v) || v <= Current) return null;
        return new Release(v, parts[1], parts[2] is { Length: > 0 } s ? s : null, parts[3] is { Length: > 0 } h ? h : null);
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Dogear/{CurrentName}");
        return client;
    }
}
