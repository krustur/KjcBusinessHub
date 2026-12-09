using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace KjcBusinessHub.UI.Updates;

/// <summary>
/// GitHub release source that pages through the release list instead of looking at the
/// first ten releases only, and that reads the channel index from the newest releases only.
/// </summary>
/// <remarks>
/// Velopack's <see cref="GithubSource"/> requests <c>/releases?per_page=10</c> and then filters
/// pre-releases client side. Once more than ten pre-releases have been published, a stable-channel
/// check no longer sees any stable release at all. It also downloads <c>releases.{channel}.json</c>
/// from every release in the list, which gets slower with every release that is published.
/// </remarks>
public class PagedGithubSource : GithubSource
{
    private const int PageSize = 100;
    private const int MaxPages = 3;
    private const int MaxIndexesToRead = 5;

    public PagedGithubSource(string repoUrl, bool prerelease, IFileDownloader? downloader = null)
        : base(repoUrl, accessToken: null, prerelease, downloader)
    {
    }

    protected override async Task<GithubRelease[]> GetReleases(bool includePrereleases)
    {
        var baseUri = GetApiBaseUrl(RepoUri);
        var headers = GetRequestHeaders("application/vnd.github.v3+json");
        var releases = new List<GithubRelease>();

        for (var page = 1; page <= MaxPages; page++)
        {
            var uri = new Uri(baseUri, $"repos{RepoUri.AbsolutePath}/releases?per_page={PageSize}&page={page}");
            var json = await Downloader.DownloadString(uri.ToString(), headers).ConfigureAwait(false);
            var pageReleases = JsonSerializer.Deserialize(json, GithubJsonContext.Default.GithubReleaseArray)
                ?? Array.Empty<GithubRelease>();

            releases.AddRange(pageReleases);
            if (pageReleases.Length < PageSize)
            {
                break;
            }
        }

        return releases
            .Where(r => includePrereleases || !r.Prerelease)
            .OrderByDescending(r => r.PublishedAt)
            .ToArray();
    }

    public override async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger,
        string? appId,
        string channel,
        Guid? stagingId = null,
        VelopackAsset? latestLocalRelease = null)
    {
        var releases = await GetReleases(Prerelease).ConfigureAwait(false);
        var indexName = $"releases.{channel}.json";
        var entries = new List<VelopackAsset>();
        var indexesRead = 0;

        // Releases are newest first and each index only lists the packages uploaded with that
        // release, so the newest few indexes are enough to find the latest version.
        foreach (var release in releases)
        {
            if (release.Assets?.Any(a => string.Equals(a.Name, indexName, StringComparison.OrdinalIgnoreCase)) != true)
            {
                continue;
            }

            var url = GetAssetUrlFromName(release, indexName);
            var bytes = await Downloader.DownloadBytes(url, GetRequestHeaders("application/octet-stream")).ConfigureAwait(false);
            var feed = VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));

            foreach (var asset in feed.Assets)
            {
                entries.Add(new GitBaseAsset(asset, release));
            }

            if (++indexesRead >= MaxIndexesToRead)
            {
                break;
            }
        }

        if (indexesRead == 0)
        {
            logger.LogWarning($"No releases with a '{indexName}' index found at '{RepoUri}'.");
        }

        return new VelopackAssetFeed { Assets = entries.ToArray() };
    }
}

[JsonSerializable(typeof(GithubRelease[]))]
internal partial class GithubJsonContext : JsonSerializerContext;
