// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>State of the logo on the <c>/settings</c> page: shown, changed and removed.</summary>
public sealed class OrganizationLogoScreen
{
    /// <summary>The largest logo the server takes.</summary>
    public const long MaxBytes = 10 * 1024 * 1024;

    private static readonly string[] s_types = ["image/png", "image/jpeg", "image/gif", "image/webp"];

    private readonly Func<IOrganizationSettingsSocketClient?> _settings;
    private readonly Func<IStorageSocketClient?> _storage;
    private readonly IFileTransfer _transfer;
    private readonly StorageOptions _options;
    private readonly Action<Guid> _changed;
    private readonly LoadSequence _pictures = new();
    private int _stops;

    /// <summary>Initializes the screen.</summary>
    /// <param name="settings">The settings client of the current session.</param>
    /// <param name="storage">The storage client of the current session.</param>
    /// <param name="transfer">Moves the bytes.</param>
    /// <param name="options">The configured storage address.</param>
    /// <param name="changed">Receives the new logo once the server has accepted it.</param>
    public OrganizationLogoScreen(
        Func<IOrganizationSettingsSocketClient?> settings,
        Func<IStorageSocketClient?> storage,
        IFileTransfer transfer,
        StorageOptions options,
        Action<Guid> changed)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(changed);
        _settings = settings;
        _storage = storage;
        _transfer = transfer;
        _options = options;
        _changed = changed;
    }

    /// <summary>Gets a value indicating whether this portal moves files.</summary>
    public bool IsSetUp => !_options.IsUnavailable && _options.Origin.Length > 0;

    /// <summary>Gets a value indicating whether it is known that this portal was deployed without a storage address.</summary>
    public bool IsNotSetUp => !_options.IsUnavailable && _options.Origin.Length == 0;

    /// <summary>Gets the logo asked to be shown; empty for none.</summary>
    public Guid LogoId { get; private set; }

    /// <summary>Gets the picture as a <c>data:</c> URL, or null while there is none to show.</summary>
    public string? Picture { get; private set; }

    /// <summary>Gets a value indicating whether a change or a removal is running.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether the removal waits for its confirmation.</summary>
    public bool IsConfirmingRemoval { get; private set; }

    /// <summary>Gets the localization key of why the last thing did not happen, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Shows <paramref name="logoId"/>; an answer for a logo that is no longer asked for is dropped.</summary>
    public async Task ShowAsync(Guid logoId, CancellationToken ct = default)
    {
        this.LogoId = logoId;
        this.Picture = null;
        if (logoId == Guid.Empty || !this.IsSetUp || _storage() is not { } storage)
        {
            return;
        }

        int stops = _stops;
        await _pictures.RunAsync(
            static _ => { },
            k => this.ErrorKey = k,
            async ticket =>
            {
                ObjectDownloadLinkOutcome link = await storage.RequestObjectDownloadLinkAsync(logoId, ct).ConfigureAwait(false);
                if (!_pictures.IsCurrent(ticket) || _stops != stops)
                {
                    return;
                }

                if (link.Status != OpStatus.Ok)
                {
                    this.ErrorKey = KeyFor(link.Status);
                    return;
                }

                (TransferResult result, string? dataUrl) = await _transfer.ReadImageAsync(link.Url, ct).ConfigureAwait(false);
                if (!_pictures.IsCurrent(ticket))
                {
                    return;
                }

                if (result == TransferResult.Done)
                {
                    this.Picture = dataUrl;
                    this.ErrorKey = null;
                }
                else
                {
                    this.ErrorKey = KeyFor(result);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes the file chosen in <paramref name="inputId"/> the logo. Returns <see langword="true"/> when the server
    /// now holds it.
    /// </summary>
    public async Task<bool> ChangeAsync(string inputId, CancellationToken ct = default)
    {
        if (this.IsBusy || !this.IsSetUp)
        {
            return false;
        }

        this.IsBusy = true;
        this.ErrorKey = null;
        int stops = _stops;
        try
        {
            ChosenFile? file = await _transfer.InspectAsync(inputId, ct).ConfigureAwait(false);
            if (file is null)
            {
                return false;
            }

            if (!s_types.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            {
                this.ErrorKey = KeyFor(TransferResult.WrongType);
                return false;
            }

            if (file.Size > MaxBytes)
            {
                this.ErrorKey = KeyFor(TransferResult.TooLarge);
                return false;
            }

            if (_storage() is not { } storage || _settings() is not { } settings)
            {
                this.ErrorKey = ScreenErrors.Network;
                return false;
            }

            ObjectUploadLinkOutcome link = await storage
                .RequestObjectUploadLinkAsync(StorageObjectPurpose.OrganizationLogo, file.Name, file.ContentType, file.Size, ct)
                .ConfigureAwait(false);
            if (_stops != stops)
            {
                return false;
            }

            if (link.Status != OpStatus.Ok)
            {
                this.ErrorKey = KeyFor(link.Status);
                return false;
            }

            TransferResult result = await _transfer
                .UploadAsync(inputId, link.Url, link.ContentType, link.Headers, ct: ct)
                .ConfigureAwait(false);
            if (result != TransferResult.Done || _stops != stops)
            {
                this.ErrorKey = result == TransferResult.Stopped || _stops != stops ? null : KeyFor(result);
                return false;
            }

            OpStatus status = await storage.CompleteObjectUploadAsync(link.ObjectId, ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                status = await settings.SetOrganizationLogoAsync(link.ObjectId, ct).ConfigureAwait(false);
            }

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = KeyFor(status);
                return false;
            }

            _changed(link.ObjectId);
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ErrorKey = ScreenErrors.ForException(ex);
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Asks for the confirmation of a removal.</summary>
    public void AskRemoval()
    {
        if (!this.IsBusy)
        {
            this.ErrorKey = null;
            this.IsConfirmingRemoval = true;
        }
    }

    /// <summary>Leaves the logo as it is.</summary>
    public void CancelRemoval() => this.IsConfirmingRemoval = false;

    /// <summary>Removes the logo. Returns <see langword="true"/> when the server now holds none.</summary>
    public async Task<bool> RemoveAsync(CancellationToken ct = default)
    {
        if (this.IsBusy || !this.IsConfirmingRemoval)
        {
            return false;
        }

        if (_settings() is not { } settings)
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }

        this.IsBusy = true;
        try
        {
            OpStatus status = await settings.SetOrganizationLogoAsync(Guid.Empty, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = KeyFor(status);
                return false;
            }

            this.IsConfirmingRemoval = false;
            _changed(Guid.Empty);
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ErrorKey = ScreenErrors.ForException(ex);
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Stops every transfer: the page is left or the member signed out.</summary>
    public async Task StopAsync()
    {
        // A step that was waiting for the server's reply sees this and starts no transfer.
        _stops++;
        await _transfer.StopAsync().ConfigureAwait(false);
    }

    private static string KeyFor(TransferResult result)
        => result switch
        {
            TransferResult.ForeignOrigin => "Settings_Logo_OtherServer",
            TransferResult.TooLarge => "Settings_Logo_TooLarge",
            TransferResult.WrongType => "Settings_Logo_WrongType",
            TransferResult.Done or TransferResult.Failed or TransferResult.Stopped => "Settings_Logo_Failed",
            _ => "Settings_Logo_Failed",
        };

    private static string KeyFor(OpStatus status)
        => status is OpStatus.Unavailable or OpStatus.Fault ? "Settings_Logo_Failed" : "Settings_Logo_Refused";
}
