// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Nx.UI.Core.Updates;

namespace Nx.Android.Updates;

/// <summary>Android update checker that opens verified HTTPS APK downloads in the system browser.</summary>
public sealed class AndroidAppUpdateService : ManifestUpdateService
{
    private readonly Context _context;
    private readonly Lock _gate = new();

    private string? _apkUrl;

    /// <summary>Initializes a new Android update service.</summary>
    public AndroidAppUpdateService(Context context)
        : base(httpClient: null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
    }

    /// <inheritdoc />
    protected override ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.Artifacts.TryGetValue("android-apk", out ReleaseArtifactEntry? artifact)
            && ReleaseManifestVerifier.IsHttpsUrl(artifact.Url)
                ? artifact
                : null;
    }

    /// <inheritdoc />
    protected override AppUpdateSnapshot Adopt(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry artifact,
        AppUpdateSnapshot previous,
        AppUpdateSnapshot available)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        lock (_gate)
        {
            _apkUrl = artifact.Url;
        }

        return available;
    }

    /// <inheritdoc />
    public override Task DownloadUpdateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? url;
        lock (_gate)
        {
            url = _apkUrl;
        }

        if (!string.IsNullOrWhiteSpace(url) && ReleaseManifestVerifier.IsHttpsUrl(url))
        {
            using global::Android.Net.Uri? uri = global::Android.Net.Uri.Parse(url);
            if (uri is not null)
            {
                using Intent intent = new(Intent.ActionView, uri);
                _ = intent.AddFlags(ActivityFlags.NewTask);
                try
                {
                    _context.StartActivity(intent);
                }
                catch (ActivityNotFoundException)
                {
                }
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}
