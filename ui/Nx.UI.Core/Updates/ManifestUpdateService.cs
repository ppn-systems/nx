// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Releases;
using Nx.Releases.Branding;
using Nx.UI.Core.Updates.Abstractions;

namespace Nx.UI.Core.Updates;

/// <summary>The update check every platform shares; a subclass adds how it downloads and applies what was found.</summary>
public abstract class ManifestUpdateService : IAppUpdateService
{
    // How long a press waits for the channel before it takes the release already offered.
    private static readonly TimeSpan s_questionLimit = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private readonly Queue<AppUpdateSnapshot> _unraised = new();
    private readonly TimeProvider _clock;
    private readonly string _publicKey;
    private AppUpdateSnapshot _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);
    private int _presses;
    private bool _protocolMismatch;
    private bool _raising;

    /// <summary>Initializes the shared check.</summary>
    /// <param name="httpClient">The client to use, or <see langword="null"/> for one of its own.</param>
    /// <param name="timeProvider">The clock that limits the question a press asks.</param>
    /// <param name="releasePublicKeyOverride">Another key than the brand's; it cannot switch verification off.</param>
    protected ManifestUpdateService(HttpClient? httpClient, TimeProvider? timeProvider = null, string? releasePublicKeyOverride = null)
    {
        this.HttpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _clock = timeProvider ?? TimeProvider.System;
        _publicKey = string.IsNullOrWhiteSpace(releasePublicKeyOverride)
            ? ClientBrand.ReleasePublicKeySpkiBase64
            : releasePublicKeyOverride;
    }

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

    /// <summary>
    /// Whether this platform only tells that a newer version is out. It then needs no artifact, keeps an offered version
    /// on screen while it checks again, and shows no reason for a failed check, which can name an address.
    /// </summary>
    protected virtual bool AnnouncesOnly => false;

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Update check failures must surface as status snapshots without crashing the client.")]
    public async Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        AppUpdateSnapshot previous;
        int presses;
        lock (_gate)
        {
            previous = _current;
            presses = _presses;
        }

        if (previous.Status is AppUpdateStatus.Checking or AppUpdateStatus.Downloading)
        {
            return;
        }

        // A check in the background leaves an offered or downloaded release on screen.
        bool mayReplace = (userInitiated && !this.AnnouncesOnly)
            || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed;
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
            (ReleaseChannelManifest? manifest, string? error) = await this.FetchManifestAsync(cancellationToken)
                .ConfigureAwait(false);
            if (manifest is not null)
            {
                ReleaseArtifactEntry? artifact = this.SelectArtifact(manifest);
                this.Publish(current =>
                {
                    // Publish holds the lock here, so a wire mismatch reported while the check ran is seen.
                    AppUpdateSnapshot found = ReleaseOffer.Evaluate(
                        manifest,
                        this.AnnouncesOnly || artifact is not null,
                        ClientBrand.BuildVersion,
                        _protocolMismatch,
                        this.CanAutoInstall);
                    // The member pressed while this check ran: what the press took keeps its place.
                    if (presses != _presses)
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
                string? reason = ended == AppUpdateStatus.Failed && !this.AnnouncesOnly ? failure : null;
                return previous with { Status = ended, ErrorMessage = reason };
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

    /// <summary>
    /// Downloads with <paramref name="download"/> after asking the channel once more: the offer can be hours old, so a
    /// newer release is adopted first. Nothing happens without an offer, or while a download is running.
    /// </summary>
    /// <param name="download">
    /// Takes the adopted release. The snapshot is <see cref="AppUpdateStatus.Downloading"/> when it is called, and it
    /// publishes how it ended.
    /// </param>
    /// <param name="cancellationToken">Ends the press; the release is offered again.</param>
    protected async Task DownloadNewestAsync(Func<CancellationToken, Task> download, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(download);
        bool started = false;
        try
        {
            // Inside the try: publishing raises SnapshotChanged, and a subscriber can throw.
            this.Publish(current =>
            {
                if (current.AvailableVersion is null || current.Status == AppUpdateStatus.Downloading)
                {
                    return current;
                }

                started = true;
                _presses++;
                return current with { Status = AppUpdateStatus.Downloading, DownloadProgress = 0d, ErrorMessage = null };
            });
            if (!started)
            {
                return;
            }

            await this.AskForANewerOfferAsync(cancellationToken).ConfigureAwait(false);
            await download(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            this.Publish(current => current.Status == AppUpdateStatus.Downloading
                ? current with { Status = AppUpdateStatus.Available, DownloadProgress = 0d }
                : current);
            throw;
        }
        catch (Exception ex)
        {
            this.Publish(current => current.Status == AppUpdateStatus.Downloading
                ? current with { Status = AppUpdateStatus.Failed, DownloadProgress = 0d, ErrorMessage = ex.Message }
                : current);
            throw;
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

    private Task<(ReleaseChannelManifest? Manifest, string? Error)> FetchManifestAsync(CancellationToken cancellationToken) =>
        ReleaseManifestClient.FetchVerifiedManifestAsync(
            this.HttpClient,
            ClientBrand.ReleaseBaseUrl,
            ClientBrand.Slug,
            _publicKey,
            cancellationToken);

    // Adopts the channel's release when it is newer than the offered one. Anything else, a failure too, leaves the offer
    // as it is and says nothing.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Without an answer the offered release is taken; only the caller's cancellation ends the press.")]
    private async Task AskForANewerOfferAsync(CancellationToken cancellationToken)
    {
        ReleaseChannelManifest? manifest;
        ReleaseArtifactEntry? artifact;
        try
        {
            using CancellationTokenSource limit = new(s_questionLimit, _clock);
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
            (manifest, _) = await this.FetchManifestAsync(either.Token).ConfigureAwait(false);
            artifact = manifest is null ? null : this.SelectArtifact(manifest);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (manifest is null || artifact is null || !ReleaseVersion.TryParse(manifest.Version, out ReleaseVersion asked))
        {
            return;
        }

        this.Publish(current =>
        {
            if (!ReleaseVersion.TryParse(current.AvailableVersion, out ReleaseVersion offered) || !(asked > offered))
            {
                return current;
            }

            AppUpdateSnapshot found = ReleaseOffer.Evaluate(
                manifest,
                isForThisDevice: true,
                ClientBrand.BuildVersion,
                _protocolMismatch,
                this.CanAutoInstall);
            AppUpdateSnapshot adopted = this.Adopt(manifest, artifact, current, found);
            return adopted with { Status = current.Status, IsMandatory = current.IsMandatory || adopted.IsMandatory };
        });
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
