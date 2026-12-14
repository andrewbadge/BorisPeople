using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace BorisPeople.Services;

/// <summary>A release newer than this copy: its version, its MSI and the MSI's SHA-256 (if GitHub gave one).</summary>
public sealed record AvailableUpdate(Version Version, string MsiUrl, string? Sha256);

/// <summary>
/// Checks GitHub Releases for a newer version and installs its MSI over this copy.
/// The mode is the AutoUpdate setting (Automatic, Notify or Off); MainWindow decides when to check
/// and when installing won't interrupt anyone.
/// </summary>
public static class UpdateService
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();

    // Pre-releases and drafts are never "latest", so only full releases are offered.
    private const string LatestReleaseUrl = "https://api.github.com/repos/andrewbadge/BorisPeople/releases/latest";

    /// <summary>This copy's version, as major.minor.patch (the form release tags use).</summary>
    public static Version CurrentVersion { get; } = typeof(App).Assembly.GetName().Version is { } v
        ? new Version(v.Major, v.Minor, v.Build)
        : new Version(0, 0, 0);

    // After CurrentVersion: static fields initialise in order, and the client's User-Agent uses it.
    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// True when running from the MSI's folder (%LocalAppData%\Programs\BorisPeople). A copy built
    /// from source never updates itself, or the MSI would install beside it.
    /// </summary>
    public static bool IsInstalled { get; } = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\').Equals(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BorisPeople"),
        StringComparison.OrdinalIgnoreCase);

    /// <summary>Automatic (default), Notify or Off.</summary>
    public static string Mode => ConfigurationService.GetUserSetting(SettingNames.AutoUpdate) switch
    {
        "Notify" => "Notify",
        "Off" => "Off",
        _ => "Automatic"
    };

    /// <summary>True when the next daily check is due, or none has ever run.</summary>
    public static bool IsCheckDue() =>
        !DateTime.TryParse(ConfigurationService.GetUserSetting(SettingNames.NextUpdateCheck), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var next) || DateTime.UtcNow >= next;

    /// <summary>
    /// Sets the next check for a day from now, give or take up to two hours, so copies started at the
    /// same time (everyone signing in at 9) drift apart instead of all checking together.
    /// </summary>
    public static void ScheduleNextCheck() =>
        ConfigurationService.SetUserSetting(SettingNames.NextUpdateCheck,
            DateTime.UtcNow.AddDays(1).AddMinutes(Random.Shared.Next(-120, 121)).ToString("o", CultureInfo.InvariantCulture));

    /// <summary>The latest release if it is newer than this copy and has an MSI, otherwise null.</summary>
    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        var release = await Http.GetFromJsonAsync<Release>(LatestReleaseUrl, cancellationToken);
        if (release?.TagName is not { } tag || !Version.TryParse(tag.TrimStart('v'), out var latest) || latest <= CurrentVersion)
        {
            return null;
        }

        var msi = release.Assets?.FirstOrDefault(a => a.Name?.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) == true);
        if (msi?.BrowserDownloadUrl is null)
        {
            Log.Warn("Release {Tag} has no MSI attached", tag);
            return null;
        }

        // GitHub reports each asset's digest as "sha256:<hex>".
        var sha256 = msi.Digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? msi.Digest[7..] : null;
        return new AvailableUpdate(latest, msi.BrowserDownloadUrl, sha256);
    }

    /// <summary>Downloads the MSI to %TEMP% and checks it against GitHub's digest. Returns its path.</summary>
    public static async Task<string> DownloadAsync(AvailableUpdate update, CancellationToken cancellationToken = default)
    {
        var bytes = await Http.GetByteArrayAsync(update.MsiUrl, cancellationToken);
        if (update.Sha256 is { } expected && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The download of version {update.Version} didn't match its checksum.");
        }

        var path = Path.Combine(Path.GetTempPath(), $"BorisPeople-{update.Version}.msi");
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        Log.Info("Downloaded version {Version} to {Path}", update.Version, path);
        return path;
    }

    /// <summary>
    /// Starts a silent install of the MSI that runs once this process has quit, then starts the new
    /// version minimised. The caller must quit straight after, so the installer can replace the files.
    /// </summary>
    public static void StartInstall(string msiPath)
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BorisPeople.exe");
        var log = Path.Combine(Path.GetTempPath(), "BorisPeople-update.log");

        // The MSI's AUTOSTART defaults to 1: pass what the user has now, so an update never turns
        // start-at-sign-in back on for someone who installed without it.
        var autostart = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "BorisPeople", null) is null ? "0" : "1";

        // cmd /s strips the outer quotes and runs the rest as written. "&" starts the app again
        // whether or not the install worked (if it failed, the old version, and the log says why).
        var command = $"msiexec /i \"{msiPath}\" /qn /norestart /l*v \"{log}\" AUTOSTART={autostart} & start \"\" \"{exe}\" --updated";
        Process.Start(new ProcessStartInfo("cmd.exe", $"/s /c \"{command}\"") { UseShellExecute = false, CreateNoWindow = true });
        Log.Info("Started the update install from {Path}", msiPath);
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"BorisPeople/{CurrentVersion}"); // GitHub's API rejects requests without one
        return client;
    }

    /// <summary>The parts of GitHub's release JSON that matter here.</summary>
    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("assets")] List<ReleaseAsset>? Assets);

    /// <summary>One file attached to a release.</summary>
    private sealed record ReleaseAsset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl,
        [property: JsonPropertyName("digest")] string? Digest);
}
