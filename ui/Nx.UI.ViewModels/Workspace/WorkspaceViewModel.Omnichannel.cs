// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;
    private bool _activeRoomOffersMarkers;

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

    /// <summary>Neutral localized error of the last failed omnichannel action; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelError))]
    public partial string OmnichannelErrorText { get; set; } = string.Empty;

    /// <summary>True when <see cref="OmnichannelErrorText"/> is non-empty.</summary>
    public bool HasOmnichannelError => !string.IsNullOrEmpty(this.OmnichannelErrorText);

    /// <summary>True when the member may tag and edit conversations (handle permission).</summary>
    public bool CanHandleOmnichannel => _channelPermissions.CanHandle;

    /// <summary>True when the platform of the active room supports pin, mute and manual-unread markers.</summary>
    public bool ActiveRoomOffersMarkers
    {
        get => _activeRoomOffersMarkers;
        private set
        {
            if (_activeRoomOffersMarkers != value)
            {
                _activeRoomOffersMarkers = value;
                this.OnPropertyChanged();
            }
        }
    }

    /// <summary>True when the member may set markers on the active room (assign right, or read right as the account manager).</summary>
    public bool CanSetActiveRoomMarkers
        => _cache.FindRoom(this.ActiveRoomId) is { } room
            && ThreadMarkerPolicy.Allows(room, _channelPermissions, _session.IsChannelAccountManager(room.ChannelAccountId));

    /// <summary>Pins or unpins an omnichannel conversation for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationPinAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        OpStatus status = await _session
            .SetRoomPreferenceAsync(room.RoomId, !room.IsPinned, RoomMuteState.ToWireUnixMs(room, _time.GetUtcNow()), room.IsHidden)
            .ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            this.FailOmnichannelAction(status, OmnichannelErrorKind.General);
        }
    }

    /// <summary>Marks an omnichannel conversation unread, or read again, for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationUnreadAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        OpStatus status = await _session.SetOmnichannelManualUnreadAsync(room.RoomId, !room.IsMarkedUnread).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            this.FailOmnichannelAction(status, OmnichannelErrorKind.General);
        }
    }

    private bool TryGetMarkerRoom(Guid roomId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConversationRoomItem? room)
    {
        room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return false;
        }

        if (!ThreadMarkerPolicy.Allows(room, _channelPermissions, _session.IsChannelAccountManager(room.ChannelAccountId)))
        {
            this.FailOmnichannelAction(OpStatus.Forbidden, OmnichannelErrorKind.General);
            return false;
        }

        return true;
    }

    /// <summary>Clears the shared manual-unread marker of a room the member just opened, when the member may.</summary>
    private async Task ClearManualUnreadOnOpenAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.IsMarkedUnread && ThreadMarkerPolicy.Allows(room, _channelPermissions, _session.IsChannelAccountManager(room.ChannelAccountId)))
        {
            _ = await _session.SetOmnichannelManualUnreadAsync(room.RoomId, false, ct).ConfigureAwait(true);
        }
    }

    private void RefreshActiveRoomMarkerState(ConversationRoomItem? room)
    {
        this.ActiveRoomOffersMarkers = room is not null && ThreadMarkerPolicy.Offers(room);
        this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));
    }

    /// <summary>True when the member may manage the organization tag catalog.</summary>
    public bool CanAssignOmnichannel => _channelPermissions.CanAssign;

    /// <summary>True when the member may manage organization-shared quick replies.</summary>
    public bool CanManageSharedQuickReplies => _channelPermissions.CanManageSharedQuickReplies;

    /// <summary>True when the member may edit the customer name and phone.</summary>
    public bool CanEditCustomerInfo => _channelPermissions.CanHandle;

    /// <summary>True when the inline customer info editor can be saved.</summary>
    public bool CanSaveCustomerInfo
        => this.CanEditCustomerInfo && !string.IsNullOrWhiteSpace(this.EditCustomerNameInput);

    partial void OnEditCustomerNameInputChanged(string value)
    {
        _ = value;
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
    }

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

        this.Navigation.IsDetailsPaneOpen = true;
        this.DetailsDrawer.SubPane = DetailsSubPane.Overview;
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
                this.RefreshActiveRoomMarkerState(room);
                this.RoomActions.IsPinned = room.IsPinned;
                this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));
                this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
                if (!this.IsEditingCustomerInfo)
                {
                    this.ActiveRoomTitle = room.Title;
                    this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
                    this.DetailsCustomerHandle = room.CustomerHandle;
                }

                this.OmnichannelAssignment.Apply(room);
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
        this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));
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
        this.OnPropertyChanged(nameof(this.CanSetActiveRoomMarkers));
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
        this.QuickReplyLibrary.NotifyPermissionsChanged();
        this.QuickReplyLibrary.Rebuild(_cache.QuickReplies);
        if (_cache.FindRoom(this.ActiveRoomId) is { Section: WorkspaceSection.Omnichannel } activeRoom)
        {
            this.RebuildTimeline(activeRoom);
        }

        this.CustomerChannels.Refresh();
        _friendRequestModal?.NotifyAvailabilityChanged();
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
