using System.Text.Json;
using Microsoft.Win32;

namespace BorisPeople.Services;

public sealed record AppConfig(string TenantId, string ClientId, string Source)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TenantId) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !TenantId.StartsWith('<') &&
        !ClientId.StartsWith('<');
}

/// <summary>Per-user preference names under HKCU\Software\BorisPeople.</summary>
public static class SettingNames
{
    public const string StatusFilter = "StatusFilter";          // Active | Disabled | All
    public const string HideGuests = "HideGuests";              // True (default) | False
    public const string LicensedOnly = "LicensedOnly";          // True (default) | False
    public const string DepartmentFilter = "DepartmentFilter";  // department name, or "All departments"
    public const string Theme = "Theme";                        // Light | Dark | System
    public const string SeasonalThemes = "SeasonalThemes";      // True (default) | False; also set by the MSI's SEASONALTHEMES
    public const string DefaultView = "DefaultView";            // Large | Compact
    public const string ShowPhotos = "ShowPhotos";              // True | False (default True)
    public const string AutoRefreshMinutes = "AutoRefreshMinutes"; // 15 | 60 | 0 = on launch only (default 60)
    public const string PhotoRefreshHours = "PhotoRefreshHours";   // 1 | 24 | 168 | 0 = on launch or Refresh only (default 24)
    public const string CloseAction = "CloseAction";            // Taskbar (default) | Tray | Exit: what the window's X does
    public const string GalleryShowAll = "GalleryShowAll";      // True | False (default False: the gallery shows only people with a photo)
    public const string AutoUpdate = "AutoUpdate";              // Automatic (default) | Notify | Off; also set by the MSI's AUTOUPDATE
    public const string NextUpdateCheck = "NextUpdateCheck";    // UTC time of the next daily update check (not shown in Settings)
}

public static class ConfigurationService
{
    public const string RegistryKeyPath = @"SOFTWARE\BorisPeople";

    public static AppConfig Load()
    {
        // 1. Installed copies read HKLM\SOFTWARE\BorisPeople (set by the MSI / Intune; managed, so it wins)
        // 2. Then HKCU\Software\BorisPeople (set from the app's Settings dialog)
        var registryConfig = ReadRegistryConfig(Registry.LocalMachine, ManagedSource)
                             ?? ReadRegistryConfig(Registry.CurrentUser, UserSource);
        if (registryConfig is not null)
        {
            return registryConfig;
        }

        // 3. Fall back to appsettings.json for developers running from source
        var candidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")
        };

        foreach (var path in candidatePaths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var stream = File.OpenRead(path);
                using var doc = JsonDocument.Parse(stream);

                if (doc.RootElement.TryGetProperty("AzureAd", out var azureAd))
                {
                    var tenantId = azureAd.TryGetProperty("TenantId", out var t) ? t.GetString() : null;
                    var clientId = azureAd.TryGetProperty("ClientId", out var c) ? c.GetString() : null;

                    if (!string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(clientId))
                    {
                        var config = new AppConfig(tenantId.Trim(), clientId.Trim(), "appsettings.json");
                        if (config.IsConfigured)
                        {
                            return config;
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed appsettings.json and treat as not configured
            }
        }

        // 4. Not configured if all are missing
        return new AppConfig(string.Empty, string.Empty, "Not configured");
    }

    public const string ManagedSource = @"HKLM\" + RegistryKeyPath;
    public const string UserSource = @"HKCU\" + UserSettingsKeyPath;

    private static AppConfig? ReadRegistryConfig(RegistryKey root, string source)
    {
        try
        {
            using var key = root.OpenSubKey(RegistryKeyPath);
            var tenantId = key?.GetValue("TenantId") as string;
            var clientId = key?.GetValue("ClientId") as string;

            return !string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(clientId)
                ? new AppConfig(tenantId.Trim(), clientId.Trim(), source)
                : null;
        }
        catch
        {
            // Ignore registry read issues and fall back to the next source
            return null;
        }
    }

    /// <summary>Saves the IDs entered in the Settings dialog for the current user.</summary>
    public static void SaveUserConfig(string tenantId, string clientId)
    {
        if (App.IsDemo) return;

        using var key = Registry.CurrentUser.CreateSubKey(UserSettingsKeyPath);
        key.SetValue("TenantId", tenantId.Trim());
        key.SetValue("ClientId", clientId.Trim());
    }

    // Per-user preferences (filter choices). A failed read or write only loses the preference.
    private const string UserSettingsKeyPath = @"Software\BorisPeople";

    public static string? GetUserSetting(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UserSettingsKeyPath);
            return key?.GetValue(name) as string;
        }
        catch
        {
            return null;
        }
    }

    public static void SetUserSetting(string name, string value)
    {
        if (App.IsDemo) return; // a demo session never changes the real user's preferences

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserSettingsKeyPath);
            key.SetValue(name, value);
        }
        catch
        {
            // Ignore: the choice just won't be remembered next time
        }
    }
}
