using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace KjcBusinessHub.UI.Updates;

/// <summary>
/// Orchestrates update checks and installs on top of <see cref="IAppUpdater"/>.
/// </summary>
/// <remarks>
/// Checks default to the channel the running build was installed from and never downgrade on
/// that channel. Downgrades are only allowed when the user explicitly switches channel, which
/// is what makes it safe to go from a pre-release build back to the latest stable build.
/// Nothing is ever applied without the caller asking for it.
/// </remarks>
public sealed class UpdateService
{
    internal const string PendingUpdateMarkerFileName = "pending-update.json";

    private readonly RuntimeProfile _runtimeProfile;
    private readonly IAppUpdater _updater;
    private readonly ILogger<UpdateService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public UpdateService(RuntimeProfile runtimeProfile, IAppUpdater updater, ILogger<UpdateService> logger)
    {
        _runtimeProfile = runtimeProfile;
        _updater = updater;
        _logger = logger;
    }

    /// <summary>True when the running build can be updated (installed, non-development build).</summary>
    public bool IsAvailable => !_runtimeProfile.IsDevelopment && _updater.IsInstalled;

    public string? InstalledVersion => _updater.InstalledVersion;

    /// <summary>Channel of the installed build. Falls back to stable when the package does not say.</summary>
    public UpdateChannel InstalledChannel => _updater.InstalledChannel ?? UpdateChannel.Stable;

    public string PendingUpdateMarkerPath => Path.Combine(_runtimeProfile.StorageRoot, PendingUpdateMarkerFileName);

    public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
        CheckForUpdatesAsync(InstalledChannel, cancellationToken);

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(UpdateChannel channel, CancellationToken cancellationToken = default)
    {
        if (GetUnavailableResult() is { } unavailable)
        {
            return unavailable;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var update = await _updater.CheckForUpdateAsync(channel, IsChannelSwitch(channel), cancellationToken).ConfigureAwait(false);
            return update is null
                ? new(UpdateCheckStatus.NoUpdateAvailable, BuildNoUpdateMessage(channel))
                : new(UpdateCheckStatus.UpdateAvailable, BuildUpdateAvailableMessage(update), update);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Update check on channel {Channel} failed.", channel);
            return new(UpdateCheckStatus.Failed, BuildFailureMessage("check for updates", ex));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Downloads and applies <paramref name="confirmedUpdate"/>. The feed is checked again first;
    /// if a different version has appeared in the meantime it is returned as
    /// <see cref="UpdateCheckStatus.UpdateAvailable"/> so the caller can ask the user again.
    /// On success the process is restarted and this method does not return.
    /// </summary>
    public async Task<UpdateCheckResult> DownloadAndApplyUpdateAsync(AvailableUpdate confirmedUpdate, CancellationToken cancellationToken = default)
    {
        if (GetUnavailableResult() is { } unavailable)
        {
            return unavailable;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var markerWritten = false;
        try
        {
            var channel = confirmedUpdate.Channel;
            var latest = await _updater.CheckForUpdateAsync(channel, IsChannelSwitch(channel), cancellationToken).ConfigureAwait(false);
            if (latest is null)
            {
                return new(UpdateCheckStatus.NoUpdateAvailable, $"Version {confirmedUpdate.Version} is no longer available.");
            }

            if (!VersionEquals(latest.Version, confirmedUpdate.Version))
            {
                return new(
                    UpdateCheckStatus.UpdateAvailable,
                    $"Version {latest.Version} is now available instead of {confirmedUpdate.Version}. Please confirm the update again.",
                    latest);
            }

            await _updater.DownloadAsync(latest, cancellationToken).ConfigureAwait(false);

            WritePendingUpdateMarker(latest);
            markerWritten = true;
            _logger.LogInformation("Applying update {Version} ({Channel}) from {Installed}.", latest.Version, channel, InstalledVersion);
            _updater.ApplyAndRestart(latest);

            return new(UpdateCheckStatus.UpdateApplied, $"Version {latest.Version} downloaded. Restarting to apply it.", latest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (markerWritten)
            {
                TryDeletePendingUpdateMarker();
            }

            _logger.LogWarning(ex, "Applying update {Version} failed.", confirmedUpdate.Version);
            return new(UpdateCheckStatus.Failed, BuildFailureMessage("apply the update", ex));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Call once at startup. If the previous run handed an update over to the installer and the
    /// installed version did not change, returns a message describing the failed attempt.
    /// </summary>
    public string? ResolvePendingUpdateAttempt()
    {
        var path = PendingUpdateMarkerPath;
        if (!File.Exists(path))
        {
            return null;
        }

        PendingUpdateMarker? marker;
        try
        {
            marker = JsonSerializer.Deserialize(File.ReadAllText(path), UpdateJsonContext.Default.PendingUpdateMarker);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read pending update marker {Path}.", path);
            marker = null;
        }
        finally
        {
            TryDeletePendingUpdateMarker();
        }

        if (marker is null)
        {
            return null;
        }

        var installed = InstalledVersion;
        if (VersionEquals(installed, marker.TargetVersion))
        {
            _logger.LogInformation("Update to {Version} completed.", marker.TargetVersion);
            return null;
        }

        _logger.LogWarning(
            "Update to {Target} started {StartedAt:u} did not complete; {Installed} is still installed.",
            marker.TargetVersion,
            marker.StartedAtUtc,
            installed);

        var velopackLogDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "velopack");
        return $"The update to version {marker.TargetVersion} started {marker.StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} did not complete. " +
               $"Version {installed ?? "unknown"} is still installed.{Environment.NewLine}{Environment.NewLine}" +
               $"You can try again from the tray menu. Details may be available in the Velopack log files in {velopackLogDirectory}.";
    }

    private bool IsChannelSwitch(UpdateChannel channel) => channel != InstalledChannel;

    private UpdateCheckResult? GetUnavailableResult()
    {
        if (_runtimeProfile.IsDevelopment)
        {
            return new(UpdateCheckStatus.Unavailable, "Update checks are unavailable in development mode.");
        }

        if (!_updater.IsInstalled)
        {
            return new(UpdateCheckStatus.Unavailable, "Update checks are only available in installed builds.");
        }

        return null;
    }

    private string BuildNoUpdateMessage(UpdateChannel channel) =>
        IsChannelSwitch(channel)
            ? $"No {channel.ToDisplayName()} release is currently available."
            : $"No update is currently available. You are running version {InstalledVersion} ({InstalledChannel.ToDisplayName()}).";

    private string BuildUpdateAvailableMessage(AvailableUpdate update)
    {
        var installed = InstalledVersion;
        var target = update.Channel.ToDisplayName();
        var current = InstalledChannel.ToDisplayName();

        if (!IsChannelSwitch(update.Channel))
        {
            return $"Version {update.Version} is available (you are running {installed}).";
        }

        return update.IsDowngrade
            ? $"The latest {target} version is {update.Version}, which is older than your current {current} version {installed}. " +
              $"Installing it downgrades the application and switches you to the {target} channel."
            : $"Version {update.Version} is available on the {target} channel. " +
              $"Installing it switches you from the {current} channel (version {installed}) to the {target} channel.";
    }

    private static string BuildFailureMessage(string operation, Exception ex)
    {
        var detail = ex.GetBaseException().Message;
        return string.IsNullOrWhiteSpace(detail)
            ? $"Update failed while trying to {operation}."
            : $"Update failed while trying to {operation}.{Environment.NewLine}{Environment.NewLine}Details:{Environment.NewLine}{detail}";
    }

    private static bool VersionEquals(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    private void WritePendingUpdateMarker(AvailableUpdate update)
    {
        var marker = new PendingUpdateMarker(update.Version, update.Channel.ToFeedName(), InstalledVersion, DateTimeOffset.UtcNow);
        Directory.CreateDirectory(_runtimeProfile.StorageRoot);
        File.WriteAllText(PendingUpdateMarkerPath, JsonSerializer.Serialize(marker, UpdateJsonContext.Default.PendingUpdateMarker));
    }

    private void TryDeletePendingUpdateMarker()
    {
        try
        {
            File.Delete(PendingUpdateMarkerPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete pending update marker {Path}.", PendingUpdateMarkerPath);
        }
    }
}

public enum UpdateCheckStatus
{
    UpdateAvailable,
    UpdateApplied,
    NoUpdateAvailable,
    Unavailable,
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, string Message, AvailableUpdate? Update = null);

internal sealed record PendingUpdateMarker(
    string TargetVersion,
    string Channel,
    string? FromVersion,
    DateTimeOffset StartedAtUtc);

[JsonSerializable(typeof(PendingUpdateMarker))]
internal partial class UpdateJsonContext : JsonSerializerContext;
