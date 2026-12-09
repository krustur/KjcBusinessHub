using System.Threading;
using System.Threading.Tasks;

namespace KjcBusinessHub.UI.Updates;

public enum UpdateChannel
{
    Stable,
    Prerelease,
}

public static class UpdateChannelExtensions
{
    public static string ToFeedName(this UpdateChannel channel) =>
        channel == UpdateChannel.Prerelease ? "prerelease" : "stable";

    public static string ToDisplayName(this UpdateChannel channel) =>
        channel == UpdateChannel.Prerelease ? "pre-release" : "stable";

    public static UpdateChannel Other(this UpdateChannel channel) =>
        channel == UpdateChannel.Prerelease ? UpdateChannel.Stable : UpdateChannel.Prerelease;

    public static UpdateChannel? FromFeedName(string? feedName) =>
        feedName?.Trim().ToLowerInvariant() switch
        {
            "stable" => UpdateChannel.Stable,
            "prerelease" => UpdateChannel.Prerelease,
            _ => null,
        };
}

/// <summary>
/// A release that can be installed. <see cref="Channel"/> is the feed it was found on and
/// <see cref="IsDowngrade"/> is true when it is older than (or the same as) the installed version.
/// </summary>
public sealed record AvailableUpdate(string Version, UpdateChannel Channel, bool IsDowngrade);

/// <summary>
/// Thin seam over the update framework so <see cref="UpdateService"/> can be unit tested.
/// Implementations are stateful: <see cref="DownloadAsync"/> and <see cref="ApplyAndRestart"/>
/// act on the result of the most recent <see cref="CheckForUpdateAsync"/>.
/// </summary>
public interface IAppUpdater
{
    bool IsInstalled { get; }

    string? InstalledVersion { get; }

    /// <summary>Channel the installed package was built for, or null when unknown.</summary>
    UpdateChannel? InstalledChannel { get; }

    Task<AvailableUpdate?> CheckForUpdateAsync(UpdateChannel channel, bool allowDowngrade, CancellationToken cancellationToken = default);

    Task DownloadAsync(AvailableUpdate update, CancellationToken cancellationToken = default);

    /// <summary>Hands over to the update framework and exits the current process.</summary>
    void ApplyAndRestart(AvailableUpdate update);
}
