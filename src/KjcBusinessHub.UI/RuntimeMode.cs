using System;
using System.Diagnostics;
using System.IO;

namespace KjcBusinessHub.UI;

public enum RuntimeMode
{
    Development,
    Production,
}

public sealed class RuntimeProfile
{
    public RuntimeProfile(RuntimeMode mode, string storageRoot)
    {
        Mode = mode;
        StorageRoot = storageRoot;
    }

    public RuntimeMode Mode { get; }
    public string StorageRoot { get; }
    public bool IsDevelopment => Mode == RuntimeMode.Development;
    public string DatabasePath => Path.Combine(StorageRoot, IsDevelopment ? "kjcbusinesshub.dev.db" : "kjcbusinesshub.db");
    public string SettingsPath => Path.Combine(StorageRoot, IsDevelopment ? "settings.dev.json" : "settings.json");
    public string LogsDirectory => Path.Combine(StorageRoot, "logs");
}

public static class RuntimeProfileDetector
{
    private const string RuntimeModeEnvironmentKey = "KJCBH_RUNTIME_MODE";

    public static RuntimeProfile Detect(string[] args)
    {
        var mode = ParseModeArgument(args)
            ?? ParseMode(Environment.GetEnvironmentVariable(RuntimeModeEnvironmentKey))
            ?? ParseMode(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"))
            ?? ParseMode(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"))
            ?? (Debugger.IsAttached ? RuntimeMode.Development : RuntimeMode.Production);

        // User data lives under %APPDATA% (roaming). It must never be placed under
        // %LOCALAPPDATA%\KjcBusinessHub: that is Velopack's install root for this package, and
        // Setup.exe renames/deletes that whole directory when updating, repairing or uninstalling.
        var storageRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            GetAppDirectoryName(mode));

        return new RuntimeProfile(mode, storageRoot);
    }

    /// <summary>
    /// Storage root used by versions up to 1.1.0. Kept only so existing data can be moved out of
    /// it on startup; see <see cref="LegacyStorageRelocation"/>.
    /// </summary>
    public static string GetLegacyStorageRoot(RuntimeMode mode) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            GetAppDirectoryName(mode));

    private static string GetAppDirectoryName(RuntimeMode mode) =>
        mode == RuntimeMode.Development ? "KjcBusinessHub.Dev" : "KjcBusinessHub";

    private static RuntimeMode? ParseModeArgument(string[] args)
    {
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--mode=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = arg.Substring("--mode=".Length);
            return ParseMode(value);
        }

        return null;
    }

    private static RuntimeMode? ParseMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "dev" or "development" => RuntimeMode.Development,
            "prod" or "production" => RuntimeMode.Production,
            _ => null,
        };
    }
}
