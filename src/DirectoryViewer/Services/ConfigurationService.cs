using System.Text.Json;
using Microsoft.Win32;

namespace DirectoryViewer.Services;

public sealed record AppConfig(string TenantId, string ClientId, string Source)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TenantId) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !TenantId.StartsWith('<') &&
        !ClientId.StartsWith('<');
}

public static class ConfigurationService
{
    public const string RegistryKeyPath = @"SOFTWARE\DirectoryViewer";

    public static AppConfig Load()
    {
        // 1. Installed copies read HKLM\SOFTWARE\DirectoryViewer
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryKeyPath);
            var regTenantId = key?.GetValue("TenantId") as string;
            var regClientId = key?.GetValue("ClientId") as string;

            if (!string.IsNullOrWhiteSpace(regTenantId) && !string.IsNullOrWhiteSpace(regClientId))
            {
                return new AppConfig(regTenantId.Trim(), regClientId.Trim(), $@"HKLM\{RegistryKeyPath}");
            }
        }
        catch
        {
            // Ignore registry read issues and fall back to appsettings.json
        }

        // 2. Fall back to appsettings.json for developers running from source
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

        // 3. Not configured if both are missing
        return new AppConfig(string.Empty, string.Empty, "Not configured");
    }
}
