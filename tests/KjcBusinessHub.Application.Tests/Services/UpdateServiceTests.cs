using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KjcBusinessHub.UI;
using KjcBusinessHub.UI.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace KjcBusinessHub.Application.Tests.Services;

public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), $"kjcbh-updates-{Guid.NewGuid():N}");
    private readonly IAppUpdater _updater = Substitute.For<IAppUpdater>();

    public UpdateServiceTests()
    {
        _updater.IsInstalled.Returns(true);
        _updater.InstalledVersion.Returns("1.0.6-beta");
        _updater.InstalledChannel.Returns(UpdateChannel.Prerelease);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Default_check_uses_installed_channel_and_never_downgrades()
    {
        var sut = CreateSut();
        _updater.CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>())
            .Returns(new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, IsDowngrade: false));

        var result = await sut.CheckForUpdatesAsync();

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("1.0.7-beta", result.Update?.Version);
        Assert.Contains("1.0.7-beta", result.Message);
        await _updater.Received(1).CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unknown_installed_channel_falls_back_to_stable()
    {
        _updater.InstalledChannel.Returns((UpdateChannel?)null);
        var sut = CreateSut();

        Assert.Equal(UpdateChannel.Stable, sut.InstalledChannel);

        await sut.CheckForUpdatesAsync();

        await _updater.Received(1).CheckForUpdateAsync(UpdateChannel.Stable, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Channel_switch_allows_downgrade_and_explains_it()
    {
        var sut = CreateSut();
        _updater.CheckForUpdateAsync(UpdateChannel.Stable, true, Arg.Any<CancellationToken>())
            .Returns(new AvailableUpdate("1.0.0", UpdateChannel.Stable, IsDowngrade: true));

        var result = await sut.CheckForUpdatesAsync(UpdateChannel.Stable);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Contains("older than your current pre-release version 1.0.6-beta", result.Message);
        Assert.Contains("downgrades", result.Message);
        await _updater.Received(1).CheckForUpdateAsync(UpdateChannel.Stable, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task No_update_messages_distinguish_installed_channel_from_channel_switch()
    {
        var sut = CreateSut();
        _updater.CheckForUpdateAsync(Arg.Any<UpdateChannel>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns((AvailableUpdate?)null);

        var sameChannel = await sut.CheckForUpdatesAsync();
        var otherChannel = await sut.CheckForUpdatesAsync(UpdateChannel.Stable);

        Assert.Equal(UpdateCheckStatus.NoUpdateAvailable, sameChannel.Status);
        Assert.Contains("running version 1.0.6-beta (pre-release)", sameChannel.Message);
        Assert.Equal(UpdateCheckStatus.NoUpdateAvailable, otherChannel.Status);
        Assert.Contains("No stable release", otherChannel.Message);
    }

    [Fact]
    public async Task Check_failure_is_reported_not_thrown()
    {
        var sut = CreateSut();
        _updater.CheckForUpdateAsync(Arg.Any<UpdateChannel>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns<AvailableUpdate?>(_ => throw new InvalidOperationException("feed down"));

        var result = await sut.CheckForUpdatesAsync();

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("feed down", result.Message);
    }

    [Theory]
    [InlineData(RuntimeMode.Development, true)]
    [InlineData(RuntimeMode.Production, false)]
    public async Task Updates_are_unavailable_in_development_mode_or_when_not_installed(RuntimeMode mode, bool installed)
    {
        _updater.IsInstalled.Returns(installed);
        var sut = CreateSut(mode);

        var check = await sut.CheckForUpdatesAsync();
        var apply = await sut.DownloadAndApplyUpdateAsync(new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, false));

        Assert.False(sut.IsAvailable);
        Assert.Equal(UpdateCheckStatus.Unavailable, check.Status);
        Assert.Equal(UpdateCheckStatus.Unavailable, apply.Status);
        await _updater.DidNotReceiveWithAnyArgs().CheckForUpdateAsync(default, default, default);
    }

    [Fact]
    public async Task Apply_downloads_marks_pending_attempt_and_hands_over_to_updater()
    {
        var sut = CreateSut();
        var update = new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, false);
        _updater.CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>()).Returns(update);

        var result = await sut.DownloadAndApplyUpdateAsync(update);

        Assert.Equal(UpdateCheckStatus.UpdateApplied, result.Status);
        Received.InOrder(() =>
        {
            _updater.DownloadAsync(update, Arg.Any<CancellationToken>());
            _updater.ApplyAndRestart(update);
        });
        Assert.True(File.Exists(sut.PendingUpdateMarkerPath));
        Assert.Contains("\"1.0.7-beta\"", File.ReadAllText(sut.PendingUpdateMarkerPath));
    }

    [Fact]
    public async Task Apply_requires_a_fresh_confirmation_when_a_different_version_appeared()
    {
        var sut = CreateSut();
        var confirmed = new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, false);
        var newer = new AvailableUpdate("1.0.8-beta", UpdateChannel.Prerelease, false);
        _updater.CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>()).Returns(newer);

        var result = await sut.DownloadAndApplyUpdateAsync(confirmed);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(newer, result.Update);
        Assert.Contains("confirm the update again", result.Message);
        await _updater.DidNotReceiveWithAnyArgs().DownloadAsync(default!, default);
        _updater.DidNotReceiveWithAnyArgs().ApplyAndRestart(default!);
        Assert.False(File.Exists(sut.PendingUpdateMarkerPath));
    }

    [Fact]
    public async Task Apply_failure_is_reported_and_leaves_no_pending_marker()
    {
        var sut = CreateSut();
        var update = new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, false);
        _updater.CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>()).Returns(update);
        _updater.When(u => u.ApplyAndRestart(update)).Do(_ => throw new IOException("Update.exe missing"));

        var result = await sut.DownloadAndApplyUpdateAsync(update);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("Update.exe missing", result.Message);
        Assert.False(File.Exists(sut.PendingUpdateMarkerPath));
    }

    [Fact]
    public async Task Pending_attempt_is_silently_cleared_when_the_update_took_effect()
    {
        var sut = CreateSut();
        var update = new AvailableUpdate("1.0.7-beta", UpdateChannel.Prerelease, false);
        _updater.CheckForUpdateAsync(UpdateChannel.Prerelease, false, Arg.Any<CancellationToken>()).Returns(update);
        await sut.DownloadAndApplyUpdateAsync(update);
        _updater.InstalledVersion.Returns("1.0.7-beta");

        var notice = sut.ResolvePendingUpdateAttempt();

        Assert.Null(notice);
        Assert.False(File.Exists(sut.PendingUpdateMarkerPath));
        Assert.Null(sut.ResolvePendingUpdateAttempt());
    }

    [Fact]
    public async Task Pending_attempt_reports_failure_when_old_version_is_still_installed()
    {
        var sut = CreateSut();
        var update = new AvailableUpdate("1.0.0", UpdateChannel.Stable, IsDowngrade: true);
        _updater.CheckForUpdateAsync(UpdateChannel.Stable, true, Arg.Any<CancellationToken>()).Returns(update);
        await sut.DownloadAndApplyUpdateAsync(update);

        var notice = sut.ResolvePendingUpdateAttempt();

        Assert.NotNull(notice);
        Assert.Contains("update to version 1.0.0", notice);
        Assert.Contains("1.0.6-beta is still installed", notice);
        Assert.False(File.Exists(sut.PendingUpdateMarkerPath));
    }

    [Fact]
    public void Corrupt_pending_marker_is_removed_without_a_notice()
    {
        var sut = CreateSut();
        Directory.CreateDirectory(_storageRoot);
        File.WriteAllText(sut.PendingUpdateMarkerPath, "{ not json");

        Assert.Null(sut.ResolvePendingUpdateAttempt());
        Assert.False(File.Exists(sut.PendingUpdateMarkerPath));
    }

    private UpdateService CreateSut(RuntimeMode mode = RuntimeMode.Production) =>
        new(new RuntimeProfile(mode, _storageRoot), _updater, NullLogger<UpdateService>.Instance);
}
