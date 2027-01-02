// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Releases;

namespace Nx.UI.Core.Updates;

/// <summary>
/// The update check of Android and iOS: it tells which newer version is out and nothing else. Members update by
/// themselves, so there is no download, no link and nothing to apply (owner decision, prompt 835).
/// </summary>
public sealed class PhoneAppUpdateService : ManifestUpdateService
{
    /// <summary>Initializes the check.</summary>
    /// <param name="httpClient">The client to use, or <see langword="null"/> for one of its own.</param>
    public PhoneAppUpdateService(HttpClient? httpClient = null)
        : base(httpClient)
    {
    }

    /// <inheritdoc />
    protected override bool AnnouncesOnly => true;

    /// <inheritdoc />
    public override Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public override Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <inheritdoc />
    protected override ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest) => null;

    // Never called: there is no artifact to remember.
    /// <inheritdoc />
    protected override AppUpdateSnapshot Adopt(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry artifact,
        AppUpdateSnapshot previous,
        AppUpdateSnapshot available) => available;
}
