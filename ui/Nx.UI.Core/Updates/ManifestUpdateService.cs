// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;

namespace Nx.UI.Core.Updates;

/// <summary>The update check every platform shares; a head adds how it downloads and applies what was found.</summary>
public abstract class ManifestUpdateService : IAppUpdateService
{
    private readonly Lock _gate = new();
    private AppUpdateSnapshot _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);
    private bool _protocolMismatch;

    /// <summary>Initializes the shared check.</summary>
    protected ManifestUpdateService(HttpClient? httpClient) =>
        this.HttpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

    /// <inheritdoc />
    public AppUpdateSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public event Action<AppUpdateSnapshot>? SnapshotChanged;

    /// <summary>The client that fetches the manifest and the artifacts.</summary>
    protected HttpClient HttpClient { get; }

    /// <summary>Whether this platform installs a downloaded release by itself.</summary>
    protected virtual bool CanAutoInstall => false;

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Update check failures must surface as status snapshots without crashing the client.")]
    public async Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        AppUpdateSnapshot previous = this.Current;
        if (previous.Status is AppUpdateStatus.Checking or AppUpdateStatus.Downloading)
        {
            return;
        }

        // A check in the background leaves an offered or downloaded release on screen.
        bool mayReplace = userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed;
        if (mayReplace)
        {
            this.Publish(previous with { Status = AppUpdateStatus.Checking, ErrorMessage = null });
        }

        string? failure;
        try
        {
            (ReleaseChannelManifest? manifest, string? error) = await ReleaseManifestClient
                .FetchVerifiedManifestAsync(
                    this.HttpClient,
                    ClientBrand.ReleaseBaseUrl,
                    ClientBrand.Slug,
                    ClientBrand.ReleasePublicKeySpkiBase64,
                    cancellationToken)
                .ConfigureAwait(false);
            if (manifest is not null)
            {
                ReleaseArtifactEntry? artifact = this.SelectArtifact(manifest);
                bool protocolMismatch;
                lock (_gate)
                {
                    protocolMismatch = _protocolMismatch;
                }

                AppUpdateSnapshot found = ReleaseDecision.Evaluate(
                    manifest,
                    artifact,
                    ClientBrand.BuildVersion,
                    protocolMismatch,
                    this.CanAutoInstall);
                this.Publish(found.Status == AppUpdateStatus.Available && artifact is not null
                    ? this.Adopt(manifest, artifact, previous, found)
                    : found);
                return;
            }

            failure = error;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }

        if (mayReplace)
        {
            this.Publish(previous with
            {
                Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                ErrorMessage = userInitiated ? failure : null,
            });
        }
    }

    /// <inheritdoc />
    public abstract Task DownloadUpdateAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public void NotifyProtocolVersionMismatch()
    {
        AppUpdateSnapshot current;
        lock (_gate)
        {
            _protocolMismatch = true;
            current = _current;
        }

        if (current.Status is AppUpdateStatus.Available or AppUpdateStatus.ReadyToInstall)
        {
            this.Publish(current with { IsMandatory = true });
            return;
        }

        _ = this.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None);
    }

    /// <summary>The manifest's artifact for this device, or <see langword="null"/> when it has none.</summary>
    protected abstract ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest);

    /// <summary>Remembers an offered release and returns the snapshot to show for it.</summary>
    protected abstract AppUpdateSnapshot Adopt(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry artifact,
        AppUpdateSnapshot previous,
        AppUpdateSnapshot available);

    /// <summary>Makes <paramref name="snapshot"/> current and tells the subscribers.</summary>
    protected void Publish(AppUpdateSnapshot snapshot)
    {
        lock (_gate)
        {
            _current = snapshot;
        }

        this.SnapshotChanged?.Invoke(snapshot);
    }
}
