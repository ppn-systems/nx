// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// The export of the open customer's personal data: the menu entry, the confirmation and what the server answered. The
/// file is made in the background and collected in the admin portal; nothing of it reaches this client.
/// </summary>
public sealed partial class CustomerExportViewModel : ObservableObject, IDisposable
{
    private const string Permission = "compliance.export";

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<ConversationRoomItem?> _activeRoom;

    // The customers whose request is on its way, so that no second one is sent.
    private readonly HashSet<Guid> _sending = [];

    private Guid _contactId;
    private OpStatus? _answer;

    internal CustomerExportViewModel(IWorkspaceSession session, LocalizationService loc, Func<ConversationRoomItem?> activeRoom)
    {
        _session = session;
        _loc = loc;
        _activeRoom = activeRoom;
        _loc.PropertyChanged += this.OnLocaleChanged;
    }

    /// <summary>Gets a value indicating whether the confirmation is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>
    /// Gets a value indicating whether the open conversation offers the export to this member. The server asks for the
    /// right and for an administrator's rank, so a role that holds only the right is not offered what it would be refused.
    /// </summary>
    public bool CanOffer
        => _session is ICustomerExportSource
            && _session.Account.IsOrganizationAdmin
            && _session.Account.EffectivePermissions.Contains(Permission)
            && this.CustomerOfActiveRoom() != Guid.Empty;

    /// <summary>Gets a value indicating whether this customer's request is on its way.</summary>
    public bool IsSending => _sending.Contains(_contactId);

    /// <summary>Gets a value indicating whether the server accepted the request.</summary>
    public bool IsRequested => _answer == OpStatus.Ok;

    /// <summary>Gets a value indicating whether there is something to say about the last answer.</summary>
    public bool HasStatusText => this.IsSending || _answer is not null;

    /// <summary>Gets what happened to the request: on its way, accepted, or why it was refused.</summary>
    public string StatusText => this.IsSending
        ? _loc.Get("CustomerExportSending")
        : _answer switch
        {
            null => string.Empty,
            OpStatus.Ok => _loc.Get("CustomerExportRequested"),
            OpStatus.Forbidden => _loc.Get("CustomerExportForbidden"),
            OpStatus.NotFound => _loc.Get("CustomerExportNotFound"),
            OpStatus.Conflict => _loc.Get("CustomerExportErased"),
            OpStatus.RateLimited => _loc.RateLimitedNotice,
            OpStatus.Unauthorized or OpStatus.Invalid or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale => _loc.Get("CustomerExportFailed"),
            _ => _loc.Get("CustomerExportFailed"),
        };

    /// <summary>Gets the text of the menu button.</summary>
    public string MenuText => _loc.Get("CustomerExportMenu");

    /// <summary>Gets the text of the menu entry, which is also the title of the confirmation.</summary>
    public string EntryText => _loc.Get("CustomerExportEntry");

    /// <summary>Gets what the confirmation says will happen.</summary>
    public string ExplanationText => _loc.Get("CustomerExportExplanation");

    /// <summary>Gets the text of the confirm button.</summary>
    public string ConfirmText => _loc.Get("CustomerExportConfirm");

    /// <summary>Gets the text of the button that closes the confirmation.</summary>
    public string CloseText => _loc.Get("CustomerExportClose");

    /// <inheritdoc />
    public void Dispose() => _loc.PropertyChanged -= this.OnLocaleChanged;

    /// <summary>Re-reads what is offered after the conversation or the member's rights changed; another customer or a lost right closes the confirmation.</summary>
    internal void Refresh()
    {
        if (this.IsOpen && (!this.CanOffer || this.CustomerOfActiveRoom() != _contactId))
        {
            this.IsOpen = false;
        }

        this.OnPropertyChanged(nameof(this.CanOffer));
    }

    [RelayCommand]
    private void Open()
    {
        if (!this.CanOffer)
        {
            return;
        }

        _contactId = this.CustomerOfActiveRoom();
        _answer = null;
        this.IsOpen = true;
        this.RaiseState();
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    private bool CanConfirm() => this.IsOpen && !this.IsSending && !this.IsRequested;

    // One command serves every customer, so it does not refuse to run while another customer's request is out.
    [RelayCommand(CanExecute = nameof(CanConfirm), AllowConcurrentExecutions = true)]
    private async Task ConfirmAsync()
    {
        Guid contactId = _contactId;
        if (!this.CanConfirm() || _session is not ICustomerExportSource source || !_sending.Add(contactId))
        {
            return;
        }

        _answer = null;
        this.RaiseState();
        OpStatus status = OpStatus.Fault;
        try
        {
            status = await source.RequestCustomerExportAsync(contactId).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A call that failed is told as a failure; the member decides whether to ask again.
        }
        finally
        {
            _ = _sending.Remove(contactId);
        }

        // An answer about a customer who is no longer the one asked about is not shown.
        if (contactId == _contactId)
        {
            _answer = status;
        }

        this.RaiseState();
    }

    private Guid CustomerOfActiveRoom()
        => _activeRoom() is { Kind: ConversationKind.ExternalCustomer, IsGroup: false } room ? room.ChannelContactId : Guid.Empty;

    private void RaiseState()
    {
        this.OnPropertyChanged(nameof(this.IsSending));
        this.OnPropertyChanged(nameof(this.IsRequested));
        this.OnPropertyChanged(nameof(this.HasStatusText));
        this.OnPropertyChanged(nameof(this.StatusText));
        this.ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void OnLocaleChanged(object? sender, PropertyChangedEventArgs e) => this.OnPropertyChanged(string.Empty);
}
