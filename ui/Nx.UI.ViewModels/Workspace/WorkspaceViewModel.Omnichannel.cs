// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;

    private enum OmnichannelErrorKind
    {
        General,
        QuickReply,
        Tag,
        Contact,
    }

    /// <summary>True immediately after copying the customer contact handle.</summary>
    [ObservableProperty]
    public partial bool IsCustomerHandleCopied { get; set; }

    /// <summary>True while inline editing the omnichannel customer display name and handle.</summary>
    [ObservableProperty]
    public partial bool IsEditingCustomerInfo { get; set; }

    /// <summary>Inline customer display name input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveCustomerInfo))]
    public partial string EditCustomerNameInput { get; set; } = string.Empty;

    /// <summary>Inline customer contact handle input.</summary>
    [ObservableProperty]
    public partial string EditCustomerHandleInput { get; set; } = string.Empty;

    /// <summary>True when the omnichannel Merged Profile overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsMergedProfileSectionExpanded { get; set; } = true;

    /// <summary>True when the omnichannel Assigned Staff overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsAssigneeSectionExpanded { get; set; } = true;

    /// <summary>Neutral localized error of the last failed omnichannel action; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelError))]
    public partial string OmnichannelErrorText { get; set; } = string.Empty;

    /// <summary>True when <see cref="OmnichannelErrorText"/> is non-empty.</summary>
    public bool HasOmnichannelError => !string.IsNullOrEmpty(this.OmnichannelErrorText);

    /// <summary>True when the member may tag and edit conversations (handle permission).</summary>
    public bool CanHandleOmnichannel => _channelPermissions.CanHandle;

    /// <summary>True when the member may manage the organization tag catalog.</summary>
    public bool CanAssignOmnichannel => _channelPermissions.CanAssign;

    /// <summary>True when the member may manage organization-shared quick replies.</summary>
    public bool CanManageSharedQuickReplies => _channelPermissions.CanManageSharedQuickReplies;

    /// <summary>True when the member may edit the customer name and phone.</summary>
    public bool CanEditCustomerInfo => _channelPermissions.CanHandle;

    /// <summary>Localized open/pending/resolved state of the active omnichannel room, or empty.</summary>
    public string ActiveOmnichannelStateText
    {
        get
        {
            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            if (room is null || room.Section != WorkspaceSection.Omnichannel)
            {
                return string.Empty;
            }

            return room.ChannelState switch
            {
                ConversationState.Open => _loc.OmnichannelStatusOpen,
                ConversationState.Pending => _loc.OmnichannelStatusPending,
                ConversationState.Resolved => _loc.OmnichannelStatusResolved,
                _ => string.Empty,
            };
        }
    }

    /// <summary>True when the inline customer info editor can be saved.</summary>
    public bool CanSaveCustomerInfo
        => this.CanEditCustomerInfo && !string.IsNullOrWhiteSpace(this.EditCustomerNameInput);

    partial void OnEditCustomerNameInputChanged(string value)
    {
        _ = value;
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ToggleMergedProfileSection()
        => this.IsMergedProfileSectionExpanded = !this.IsMergedProfileSectionExpanded;

    [RelayCommand]
    private void ToggleAssigneeSection()
        => this.IsAssigneeSectionExpanded = !this.IsAssigneeSectionExpanded;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CopyCustomerHandleAsync()
    {
        if (string.IsNullOrWhiteSpace(this.DetailsCustomerHandle) || _clipboardTextWriter is null)
        {
            return;
        }

        await _clipboardTextWriter(this.DetailsCustomerHandle).ConfigureAwait(true);
        this.IsCustomerHandleCopied = true;
    }

    [RelayCommand]
    private void BeginEditCustomerInfo()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanEditCustomerInfo)
        {
            return;
        }

        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Overview;
        this.EditCustomerNameInput = room.Title;
        this.EditCustomerHandleInput = room.CustomerHandle;
        this.OmnichannelErrorText = string.Empty;
        this.IsEditingCustomerInfo = true;
    }

    [RelayCommand]
    private void CancelEditCustomerInfo()
    {
        this.OmnichannelErrorText = string.Empty;
        this.IsEditingCustomerInfo = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSaveCustomerInfo))]
    private async Task SaveCustomerInfoAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.CanSaveCustomerInfo)
        {
            return;
        }

        string nextName = this.EditCustomerNameInput.Trim();
        string nextPhone = (this.EditCustomerHandleInput ?? string.Empty).Trim();
        string previousTitle = this.ActiveRoomTitle;
        string previousInitials = this.ActiveRoomInitials;
        string previousHandle = this.DetailsCustomerHandle;

        // Optimistic: header, cache and details show the new values while the server call is in flight.
        this.OmnichannelErrorText = string.Empty;
        _cache.UpdateRoom(room with { Title = nextName, CustomerHandle = nextPhone });
        this.ActiveRoomTitle = nextName;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(nextName);
        this.DetailsCustomerHandle = nextPhone;
        this.RefreshConversationList();

        OpStatus status = await _session
            .UpdateOmnichannelCustomerInfoAsync(room.RoomId, nextName, nextPhone)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.IsEditingCustomerInfo = false;
            this.IsCustomerHandleCopied = false;
            return;
        }

        _cache.UpdateRoom(room);
        this.ActiveRoomTitle = previousTitle;
        this.ActiveRoomInitials = previousInitials;
        this.DetailsCustomerHandle = previousHandle;
        this.RefreshConversationList();
        this.FailOmnichannelAction(status, OmnichannelErrorKind.Contact);
    }

    private async Task RefreshOmnichannelDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            this.OmnichannelAssignment.Reset();
            return;
        }

        await this.OmnichannelAssignment.LoadDirectoryAsync(ct).ConfigureAwait(true);

        (OpStatus contactStatus, string? phone) = await _session
            .LoadOmnichannelContactAsync(room.RoomId, ct)
            .ConfigureAwait(true);
        if (contactStatus == OpStatus.Ok && phone is not null)
        {
            ConversationRoomItem withPhone = _cache.FindRoom(room.RoomId) ?? room;
            if (!string.Equals(withPhone.CustomerHandle, phone, StringComparison.Ordinal))
            {
                _cache.UpdateRoom(withPhone with { CustomerHandle = phone });
            }

            if (this.ActiveRoomId == room.RoomId && !this.IsEditingCustomerInfo)
            {
                this.DetailsCustomerHandle = phone;
            }
        }

        this.OmnichannelAssignment.Show(room);
    }

    private bool CanSetOmnichannelState()
        => _cache.FindRoom(this.ActiveRoomId)?.Section == WorkspaceSection.Omnichannel;

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStateOpenAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Open);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStatePendingAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Pending);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStateResolvedAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Resolved);

    private async Task ApplyOmnichannelStateAsync(ConversationState state)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        OpStatus status = await _session.SetOmnichannelStateAsync(room.RoomId, state).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        ConversationRoomItem current = _cache.FindRoom(room.RoomId) ?? room;
        _cache.UpdateRoom(current with { ChannelState = state });
        this.OnPropertyChanged(nameof(this.ActiveOmnichannelStateText));
        this.RefreshConversationList();
    }

    private void OnSessionOmnichannelConversationChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _cache.UpsertRoom(room);
            this.RefreshConversationList();
            if (room.RoomId == this.ActiveRoomId)
            {
                this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
                if (!this.IsEditingCustomerInfo)
                {
                    this.ActiveRoomTitle = room.Title;
                    this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
                    this.DetailsCustomerHandle = room.CustomerHandle;
                }

                this.OmnichannelAssignment.Apply(room);
                this.OnPropertyChanged(nameof(this.ActiveOmnichannelStateText));
            }
        });

    private void OnSessionChannelAccountNoticesChanged(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyChannelAccountNotices(notices);
            }
        });

    private void ApplyChannelAccountNotices(IReadOnlyList<ChannelAccountNoticeItem> notices)
    {
        _channelAccountNotices = notices ?? [];
        this.OmnichannelAssignment.NotifyAssignRightsChanged();
        this.OnPropertyChanged(nameof(this.HasChannelAccountNotice));
        this.OnPropertyChanged(nameof(this.ChannelAccountNoticeText));
    }

    private void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.DrawerQuickReplies.ReplaceAll(updated);
        this.QuickReplyLibrary.Rebuild(updated);
        this.UpdateSuggestions(this.ComposerText);
    }

    private void OnSessionQuickRepliesChanged(IReadOnlyList<QuickReplyTemplate> replies)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyUpdatedQuickReplies(replies);
            }
        });

    private void OnSessionOmnichannelPermissionsChanged(OmnichannelPermissionSet permissions)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyOmnichannelPermissions(permissions);
            }
        });

    private void ApplyOmnichannelPermissions(OmnichannelPermissionSet permissions)
    {
        _channelPermissions = permissions ?? OmnichannelPermissionSet.Empty;
        this.OmnichannelAssignment.NotifyAssignRightsChanged();
        this.OmnichannelLabels.CanManage = _channelPermissions.CanAssign;
        this.OnPropertyChanged(nameof(this.CanHandleOmnichannel));
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannel));
        this.OnPropertyChanged(nameof(this.CanManageSharedQuickReplies));
        this.OnPropertyChanged(nameof(this.CanEditCustomerInfo));
        this.OnPropertyChanged(nameof(this.CanSaveCustomerInfo));
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
        this.QuickReplyLibrary.NotifyPermissionsChanged();
        this.QuickReplyLibrary.Rebuild(_cache.QuickReplies);
    }

    /// <summary>Records a neutral error line; a refusal also re-reads the permissions from the session.</summary>
    private void FailOmnichannelAction(OpStatus status, OmnichannelErrorKind kind)
    {
        this.OmnichannelErrorText = this.OmnichannelErrorFor(status, kind);
        if (status == OpStatus.Forbidden)
        {
            this.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        }
    }

    private string OmnichannelErrorFor(OpStatus status, OmnichannelErrorKind kind)
    {
        if (status == OpStatus.Forbidden)
        {
            return _loc.OmnichannelErrorNoPermission;
        }

        return (status, kind) switch
        {
            (OpStatus.Conflict, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyDuplicate,
            (OpStatus.Conflict, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagDuplicate,
            (OpStatus.Invalid, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorPhoneInvalid,
            (OpStatus.NotFound, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorContactNotFound,
            _ => _loc.OmnichannelErrorGeneric,
        };
    }
}
