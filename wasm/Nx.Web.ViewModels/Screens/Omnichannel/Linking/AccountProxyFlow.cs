// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>State of the "change proxy" dialog of one channel account.</summary>
public sealed class AccountProxyFlow
{
    private readonly ScreenCommand _command = new();
    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly Func<Task> _onChanged;
    // Counts the openings and closings: an answer belongs to the one it was sent from.
    private int _dialog;

    /// <summary>Initializes the flow.</summary>
    /// <param name="client">Accessor of the live channel-account client.</param>
    /// <param name="proxies">The organization's proxies.</param>
    /// <param name="onChanged">Called after the assignment was changed, to reload the account list.</param>
    public AccountProxyFlow(Func<IChannelAccountSocketClient?> client, ProxyDirectory proxies, Func<Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(onChanged);
        _client = client;
        this.Proxies = proxies;
        _onChanged = onChanged;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the choices.</summary>
    public ProxyDirectory Proxies { get; }

    /// <summary>Gets the account being changed, or null while the dialog is closed.</summary>
    public ChannelAccountSnapshot? Account { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Account is not null;

    /// <summary>Gets or sets the chosen proxy; <see cref="Guid.Empty"/> is none.</summary>
    public Guid Selected { get; set; }

    /// <summary>Gets a value indicating whether the change is being sent.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether there is something to send.</summary>
    public bool CanSave => this.Account is { } account && !this.IsBusy && this.Proxies.IsRead && this.Selected != account.EgressProxyId;

    /// <summary>Returns whether the platform of the account takes a proxy.</summary>
    public static bool Supports(ChannelAccountSnapshot account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return ChannelCapabilitiesTable.For(account.Kind).EgressProxy;
    }

    /// <summary>Opens the dialog; an account of a platform without proxies is ignored.</summary>
    public Task OpenAsync(ChannelAccountSnapshot account)
    {
        if (!Supports(account))
        {
            return Task.CompletedTask;
        }

        _dialog++;
        this.Account = account;
        this.Selected = account.EgressProxyId;
        this.ErrorKey = null;
        this.Changed?.Invoke();
        return this.Proxies.LoadAsync();
    }

    /// <summary>Closes the dialog.</summary>
    public void Close()
    {
        if (this.Account is null)
        {
            return;
        }

        _dialog++;
        this.Account = null;
        this.ErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>
    /// Assigns or removes the proxy; on failure the dialog stays open. An answer that arrives after the dialog was closed
    /// or opened again changes nothing in it.
    /// </summary>
    public async Task<bool> SaveAsync()
    {
        IChannelAccountSocketClient? client = _client();
        ChannelAccountSnapshot? account = this.Account;
        if (client is null || account is null || !this.CanSave)
        {
            return false;
        }

        Guid proxyId = this.Selected;
        int dialog = _dialog;
        OpStatus refused = OpStatus.Ok;
        bool saved = await _command.RunAsync(
            () => client.SetChannelAccountProxyAsync(account.ChannelAccountId, proxyId, CancellationToken.None),
            k =>
            {
                if (dialog == _dialog)
                {
                    this.ErrorKey = k;
                }
            },
            CancellationToken.None,
            status =>
            {
                refused = status;
                return status == OpStatus.NotFound ? "Channels_Proxy_Gone" : ScreenErrors.ForStatus(status);
            },
            () => this.Changed?.Invoke()).ConfigureAwait(false);
        if (!saved)
        {
            if (refused == OpStatus.NotFound)
            {
                await this.Proxies.LoadAsync().ConfigureAwait(false);
            }

            this.Changed?.Invoke();
            return false;
        }

        if (dialog == _dialog)
        {
            this.Close();
        }
        else
        {
            // The newer dialog waited for this command: its button can be used again.
            this.Changed?.Invoke();
        }

        await _onChanged().ConfigureAwait(false);
        return true;
    }
}
