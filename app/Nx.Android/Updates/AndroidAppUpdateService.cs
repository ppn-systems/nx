// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Nx.Shell.Updates;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Android.Updates;

/// <summary>Android update checker that opens verified HTTPS APK downloads in the system browser.</summary>
public sealed class AndroidAppUpdateService : IAppUpdateService
{
    private readonly Context _context;
    private readonly ReleaseManifestClient _manifestClient = new();
    private readonly Lock _gate = new();

    private AppUpdateSnapshot _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);
    private string? _apkUrl;
    private bool _protocolMismatch;

    /// <summary>Initializes a new Android update service.</summary>
    public AndroidAppUpdateService(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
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

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Update check failures must surface as status snapshots without crashing the client.")]
    public async Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        AppUpdateSnapshot previous = this.Current;
        if (previous.Status is AppUpdateStatus.Checking or AppUpdateStatus.Downloading)
        {
            return;
        }

        if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
        {
            this.PublishSnapshot(previous with { Status = AppUpdateStatus.Checking, ErrorMessage = null });
        }

        try
        {
            (ReleaseChannelManifest? manifest, string? error) = await _manifestClient
                .FetchVerifiedManifestAsync(cancellationToken)
                .ConfigureAwait(false);
            if (manifest is null)
            {
                if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
                {
                    this.PublishSnapshot(previous with
                    {
                        Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                        ErrorMessage = userInitiated ? error : null,
                    });
                }

                return;
            }

            if (!manifest.Artifacts.TryGetValue("android-apk", out ReleaseArtifactEntry? artifact)
                || !ReleaseManifestVerifier.IsHttpsUrl(artifact.Url))
            {
                this.PublishSnapshot(this.Current with { Status = AppUpdateStatus.UpToDate, AvailableVersion = null });
                return;
            }

            bool isNewer = ReleaseVersion.TryParse(manifest.Version, out ReleaseVersion remoteVersion)
                && ReleaseVersion.TryParse(ClientBrand.BuildVersion, out ReleaseVersion currentVersion)
                && remoteVersion > currentVersion;

            if (!isNewer)
            {
                this.PublishSnapshot(new AppUpdateSnapshot(
                    AppUpdateStatus.UpToDate,
                    ClientBrand.BuildVersion,
                    AvailableVersion: null,
                    manifest.ReleaseNotesUrl,
                    0d,
                    IsMandatory: false,
                    CanAutoInstall: false,
                    ErrorMessage: null));
                return;
            }

            bool belowMinimum = !string.IsNullOrWhiteSpace(manifest.MinimumSupportedVersion)
                && ReleaseVersion.TryParse(manifest.MinimumSupportedVersion, out ReleaseVersion minVersion)
                && ReleaseVersion.TryParse(ClientBrand.BuildVersion, out ReleaseVersion localVersion)
                && localVersion < minVersion;

            lock (_gate)
            {
                _apkUrl = artifact.Url;
            }

            this.PublishSnapshot(new AppUpdateSnapshot(
                AppUpdateStatus.Available,
                ClientBrand.BuildVersion,
                manifest.Version,
                manifest.ReleaseNotesUrl,
                0d,
                IsMandatory: _protocolMismatch || belowMinimum,
                CanAutoInstall: false,
                ErrorMessage: null));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (userInitiated || previous.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed)
            {
                this.PublishSnapshot(previous with
                {
                    Status = userInitiated ? AppUpdateStatus.Failed : AppUpdateStatus.Idle,
                    ErrorMessage = userInitiated ? ex.Message : null,
                });
            }
        }
    }

    /// <inheritdoc />
    public Task DownloadUpdateAsync(CancellationToken cancellationToken)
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
    public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <inheritdoc />
    public void NotifyProtocolVersionMismatch()
    {
        lock (_gate)
        {
            _protocolMismatch = true;
            if (_current.Status == AppUpdateStatus.Available)
            {
                this.PublishSnapshot(_current with { IsMandatory = true });
                return;
            }
        }

        _ = this.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None);
    }

    private void PublishSnapshot(AppUpdateSnapshot snapshot)
    {
        lock (_gate)
        {
            _current = snapshot;
        }

        this.SnapshotChanged?.Invoke(snapshot);
    }
}
