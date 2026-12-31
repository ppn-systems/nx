// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates.Abstractions;

namespace Nx.UI.Core.Updates;

/// <summary>The update check every platform shares; a head adds how it downloads and applies what was found.</summary>
public abstract class ManifestUpdateService : IAppUpdateService
{
    private readonly Lock _gate = new();
    private readonly Queue<AppUpdateSnapshot> _unraised = new();
    private AppUpdateSnapshot _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);
    private bool _protocolMismatch;
    private bool _raising;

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
            bool started = false;
            this.Publish(current =>
            {
                started = ReferenceEquals(current, previous);
                return started ? previous with { Status = AppUpdateStatus.Checking, ErrorMessage = null } : current;
            });
            if (!started)
            {
                return;
            }
        }

        string? failure;
        bool nothingPublished = false;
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
                this.Publish(current =>
                {
                    // Publish holds the lock here, so a wire mismatch reported while the check ran is seen.
                    AppUpdateSnapshot found = ReleaseDecision.Evaluate(
                        manifest,
                        artifact,
                        ClientBrand.BuildVersion,
                        _protocolMismatch,
                        this.CanAutoInstall);
                    if (DownloadOvertook(current, previous))
                    {
                        return found.IsMandatory && !current.IsMandatory ? current with { IsMandatory = true } : current;
                    }

                    return found.Status == AppUpdateStatus.Available && artifact is not null
                        ? this.Adopt(manifest, artifact, previous, found)
                        : found;
                });
                return;
            }

            failure = error;
        }
        catch (OperationCanceledException)
        {
            if (mayReplace)
            {
                this.Publish(current => current.Status != AppUpdateStatus.Checking
                    ? current
                    : _protocolMismatch && previous.Status is AppUpdateStatus.Available or AppUpdateStatus.ReadyToInstall
                        ? previous with { IsMandatory = true }
                        : previous);
            }

            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // The newest official release has no app of this brand, or does not have it yet.
            nothingPublished = true;
            failure = ex.Message;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }

        if (mayReplace)
        {
            this.Publish(current =>
            {
                if (current.Status != AppUpdateStatus.Checking)
                {
                    return current;
                }

                // An app the server refuses is not up to date, whatever is published.
                AppUpdateStatus ended = !userInitiated ? AppUpdateStatus.Idle
                    : nothingPublished && !_protocolMismatch ? AppUpdateStatus.UpToDate
                    : AppUpdateStatus.Failed;
                return previous with { Status = ended, ErrorMessage = ended == AppUpdateStatus.Failed ? failure : null };
            });
        }
    }

    // A download the check did not start from keeps its place, whatever the check found.
    private static bool DownloadOvertook(AppUpdateSnapshot current, AppUpdateSnapshot previous) =>
        current.Status == AppUpdateStatus.Downloading
        || (current.Status == AppUpdateStatus.ReadyToInstall && previous.Status != AppUpdateStatus.ReadyToInstall);

    /// <inheritdoc />
    public abstract Task DownloadUpdateAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public void NotifyProtocolVersionMismatch()
    {
        lock (_gate)
        {
            _protocolMismatch = true;
        }

        bool offered = false;
        this.Publish(current =>
        {
            offered = current.Status is AppUpdateStatus.Available or AppUpdateStatus.Downloading or AppUpdateStatus.ReadyToInstall;
            return offered ? current with { IsMandatory = true } : current;
        });
        if (!offered)
        {
            _ = this.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None);
        }
    }

    /// <summary>The manifest's artifact for this device, or <see langword="null"/> when it has none.</summary>
    protected abstract ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest);

    /// <summary>
    /// Remembers an offered release and returns the snapshot to show for it. Called under the publishing lock, so it
    /// must not publish.
    /// </summary>
    protected abstract AppUpdateSnapshot Adopt(
        ReleaseChannelManifest manifest,
        ReleaseArtifactEntry artifact,
        AppUpdateSnapshot previous,
        AppUpdateSnapshot available);

    /// <summary>
    /// Makes what <paramref name="change"/> returns for the current snapshot current, and tells the subscribers.
    /// Nothing happens when it returns the snapshot it was given.
    /// </summary>
    /// <remarks>
    /// <paramref name="change"/> runs under the lock, so no other snapshot can come between what it reads and what it sets.
    /// <see cref="SnapshotChanged"/> is raised outside the lock, one snapshot at a time and in the order they were set:
    /// a call made while another is raising returns before its own snapshot is delivered.
    /// </remarks>
    protected void Publish(Func<AppUpdateSnapshot, AppUpdateSnapshot> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            AppUpdateSnapshot next = change(_current);
            if (ReferenceEquals(next, _current))
            {
                return;
            }

            _current = next;
            _unraised.Enqueue(next);
            if (_raising)
            {
                return;
            }

            _raising = true;
        }

        this.RaiseInOrder();
    }

    private void RaiseInOrder()
    {
        bool drained = false;
        try
        {
            while (true)
            {
                AppUpdateSnapshot? next;
                lock (_gate)
                {
                    if (!_unraised.TryDequeue(out next))
                    {
                        _raising = false;
                        drained = true;
                        return;
                    }
                }

                this.SnapshotChanged?.Invoke(next);
            }
        }
        finally
        {
            // A subscriber that throws must not stop every later snapshot.
            if (!drained)
            {
                lock (_gate)
                {
                    _raising = false;
                }
            }
        }
    }
}
