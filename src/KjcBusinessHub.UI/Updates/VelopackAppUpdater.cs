using System;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Locators;

namespace KjcBusinessHub.UI.Updates;

/// <summary>
/// <see cref="IAppUpdater"/> backed by Velopack and the GitHub releases of this repository.
/// </summary>
public sealed class VelopackAppUpdater : IAppUpdater
{
    private const string RepositoryUrl = "https://github.com/krustur/KjcBusinessHub";

    private readonly object _gate = new();
    private PendingCheck? _pending;

    public bool IsInstalled => Locator?.CurrentlyInstalledVersion is not null;

    public string? InstalledVersion => Locator?.CurrentlyInstalledVersion?.ToString();

    public UpdateChannel? InstalledChannel => UpdateChannelExtensions.FromFeedName(Locator?.Channel);

    // VelopackLocator.Current throws until VelopackApp.Build().Run() has been called.
    private static IVelopackLocator? Locator => VelopackLocator.IsCurrentSet ? VelopackLocator.Current : null;

    public async Task<AvailableUpdate?> CheckForUpdateAsync(
        UpdateChannel channel,
        bool allowDowngrade,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var manager = new UpdateManager(
            new PagedGithubSource(RepositoryUrl, prerelease: channel == UpdateChannel.Prerelease),
            new UpdateOptions
            {
                ExplicitChannel = channel.ToFeedName(),
                AllowVersionDowngrade = allowDowngrade,
            });

        var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        var update = info is null
            ? null
            : new AvailableUpdate(info.TargetFullRelease.Version.ToString(), channel, info.IsDowngrade);

        lock (_gate)
        {
            _pending = update is null ? null : new PendingCheck(manager, info!, update);
        }

        return update;
    }

    public async Task DownloadAsync(AvailableUpdate update, CancellationToken cancellationToken = default)
    {
        var pending = GetPending(update);
        await pending.Manager.DownloadUpdatesAsync(pending.Info, cancelToken: cancellationToken).ConfigureAwait(false);
    }

    public void ApplyAndRestart(AvailableUpdate update)
    {
        var pending = GetPending(update);
        pending.Manager.ApplyUpdatesAndRestart(pending.Info.TargetFullRelease);
    }

    private PendingCheck GetPending(AvailableUpdate update)
    {
        lock (_gate)
        {
            if (_pending is null || _pending.Update != update)
            {
                throw new InvalidOperationException(
                    $"Version {update.Version} ({update.Channel.ToDisplayName()}) has not been checked. Check for updates again before applying it.");
            }

            return _pending;
        }
    }

    private sealed record PendingCheck(UpdateManager Manager, UpdateInfo Info, AvailableUpdate Update);
}
