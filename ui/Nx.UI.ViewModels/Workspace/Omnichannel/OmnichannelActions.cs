// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// The member's omnichannel rights and the error line of the omnichannel actions, by action and conversation, with the
/// places that show it.
/// </summary>
internal sealed partial class OmnichannelActions : ObservableObject, IOmnichannelActions, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;

    private OmnichannelPermissionSet _permissions;

    private (OmnichannelAction Action, Guid RoomId, string Message)? _error;

    private Guid _lastOpenRoomId;

    // False while the latest error has had no place on screen; opening a conversation then keeps it.
    private bool _errorSeen;

    public OmnichannelActions(
        IWorkspaceSession session,
        LocalizationService loc,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room)
    {
        _session = session;
        _permissions = this.SessionPermissions();
        _loc = loc;
        _navigation = navigation;
        _room = room;
        room.PropertyChanged += this.OnRoomPropertyChanged;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
    }

    /// <summary>Raised after the omnichannel rights were taken again, also when they are the same as before.</summary>
    public event Action? RightsChanged;

    /// <inheritdoc />
    public event Action? ErrorShown;

    /// <inheritdoc />
    public OmnichannelPermissionSet Permissions => _permissions;

    /// <summary>Neutral localized error of the last failed omnichannel action; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelError))]
    public partial string OmnichannelErrorText { get; private set; } = string.Empty;

    /// <summary>True when <see cref="OmnichannelErrorText"/> is non-empty.</summary>
    public bool HasOmnichannelError => !string.IsNullOrEmpty(this.OmnichannelErrorText);

    /// <summary>True when the conversation list shows the error: the compact layout with no conversation on screen.</summary>
    public bool IsListErrorVisible
        => this.HasOmnichannelError && _navigation.IsCompactLayout && !_navigation.IsMobileConversationOpen;

    /// <summary>The error of saving the customer, for its editor; empty when there is none.</summary>
    public string ContactErrorText => this.OwnError(OmnichannelAction.Contact, _room.ActiveRoomId);

    /// <summary>True when <see cref="ContactErrorText"/> is non-empty.</summary>
    public bool HasContactError => this.ContactErrorText.Length > 0;

    /// <summary>The error of saving a quick reply, for its editor; empty when there is none.</summary>
    public string QuickReplyErrorText => this.OwnError(OmnichannelAction.QuickReplySave, Guid.Empty);

    /// <summary>True when <see cref="QuickReplyErrorText"/> is non-empty.</summary>
    public bool HasQuickReplyError => this.QuickReplyErrorText.Length > 0;

    /// <summary>The assignment error for the compact details screen, which covers the conversation.</summary>
    public string CompactAssignmentErrorText
        => _navigation.IsCompactLayout ? this.OwnError(OmnichannelAction.Assignment, _room.ActiveRoomId) : string.Empty;

    /// <summary>True when <see cref="CompactAssignmentErrorText"/> is non-empty.</summary>
    public bool HasCompactAssignmentError => this.CompactAssignmentErrorText.Length > 0;

    /// <summary>Stops listening to the open conversation and the navigation.</summary>
    public void Dispose()
    {
        _room.PropertyChanged -= this.OnRoomPropertyChanged;
        _navigation.PropertyChanged -= this.OnNavigationPropertyChanged;
    }

    /// <summary>Takes these rights and tells everyone who shows or offers something by a right.</summary>
    public void ApplyPermissions(OmnichannelPermissionSet permissions)
    {
        _permissions = permissions;
        this.RightsChanged?.Invoke();
    }

    /// <summary>Takes the rights the session holds now.</summary>
    public void ReadPermissions() => this.ApplyPermissions(this.SessionPermissions());

    /// <inheritdoc />
    public void ClearError(OmnichannelAction action, Guid roomId)
    {
        if (_error is { } error && error.Action == action && error.RoomId == roomId)
        {
            this.DismissOmnichannelError();
        }
    }

    /// <inheritdoc />
    public void ShowError(OmnichannelAction action, Guid roomId, string message)
    {
        // Cleared first, so the same text failing again is announced again.
        this.OmnichannelErrorText = string.Empty;
        _error = (action, roomId, message);
        this.OmnichannelErrorText = this.ErrorTextHere(roomId, message);
        _errorSeen = this.IsErrorOnScreen();
        this.NotifyErrorPlaces();
        this.ErrorShown?.Invoke();
    }

    /// <inheritdoc />
    public void Fail(OmnichannelAction action, Guid roomId, OpStatus status)
    {
        this.ShowError(action, roomId, action switch
        {
            _ when status == OpStatus.Forbidden => _loc.OmnichannelErrorNoPermission,
            OmnichannelAction.Pin => _loc.OmnichannelErrorPin,
            OmnichannelAction.Unread => _loc.OmnichannelErrorUnread,
            OmnichannelAction.Assignment => _loc.OmnichannelErrorAssignment,
            OmnichannelAction.QuickReplyDelete => _loc.OmnichannelErrorQuickReplyDelete,
            OmnichannelAction.QuickReplySave => this.OmnichannelErrorFor(status, OmnichannelErrorKind.QuickReply),
            OmnichannelAction.Contact => this.OmnichannelErrorFor(status, OmnichannelErrorKind.Contact),
            OmnichannelAction.Tag or OmnichannelAction.Attachment or OmnichannelAction.Load or _ => this.OmnichannelErrorFor(status, OmnichannelErrorKind.Tag),
        });
        if (status == OpStatus.Forbidden)
        {
            this.ReadPermissions();
        }
    }

    /// <summary>The text of a refusal, for an error shown here or in a place of its own.</summary>
    public string OmnichannelErrorFor(OpStatus status, OmnichannelErrorKind kind)
    {
        if (status == OpStatus.Forbidden)
        {
            return _loc.OmnichannelErrorNoPermission;
        }

        if (status == OpStatus.RateLimited)
        {
            return _loc.RateLimitedNotice;
        }

        return (status, kind) switch
        {
            (OpStatus.Conflict, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorContactMerged,
            (OpStatus.Conflict, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyDuplicate,
            (OpStatus.Conflict, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagDuplicate,
            (OpStatus.Invalid, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorPhoneInvalid,
            (OpStatus.NotFound, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorContactNotFound,
            _ => _loc.OmnichannelErrorGeneric,
        };
    }

    private OmnichannelPermissionSet SessionPermissions() => _session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty;

    [RelayCommand]
    private void DismissOmnichannelError()
    {
        _error = null;
        this.OmnichannelErrorText = string.Empty;
        this.NotifyErrorPlaces();
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsCompactLayout)
            or nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen)
            or nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen)
            or nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            _errorSeen |= this.IsErrorOnScreen();
            this.NotifyErrorPlaces();
        }
    }

    // Leaving for the list keeps the error; only another conversation ends it.
    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ActiveRoomViewModel.ActiveRoomId)
            || _room.ActiveRoomId == Guid.Empty
            || _room.ActiveRoomId == _lastOpenRoomId)
        {
            return;
        }

        if (_lastOpenRoomId != Guid.Empty)
        {
            if (_errorSeen || _error is not { } unseen)
            {
                this.DismissOmnichannelError();
            }
            else
            {
                this.OmnichannelErrorText = this.ErrorTextHere(unseen.RoomId, unseen.Message);
                this.NotifyErrorPlaces();
            }
        }

        _lastOpenRoomId = _room.ActiveRoomId;
    }

    // The strip of the conversation or of the list; on the compact details screen only the errors shown inline there.
    private bool IsErrorOnScreen()
        => _error is { } error
            && !_navigation.IsContactsSection
            && !_navigation.IsPersonalMeSection
            && (!_navigation.IsCompactLayout
                || !_navigation.IsMobileDetailsOpen
                || error.Action is OmnichannelAction.Assignment or OmnichannelAction.Contact);

    private string ErrorTextHere(Guid roomId, string message)
        => roomId == Guid.Empty || roomId == _room.ActiveRoomId
            ? message
            : _loc.Format(nameof(LocalizationService.OmnichannelErrorOtherConversationFormat), message);

    private string OwnError(OmnichannelAction action, Guid roomId)
        => _error is { } error && error.Action == action && error.RoomId == roomId ? error.Message : string.Empty;

    private void NotifyErrorPlaces()
    {
        this.OnPropertyChanged(nameof(this.IsListErrorVisible));
        this.OnPropertyChanged(nameof(this.ContactErrorText));
        this.OnPropertyChanged(nameof(this.HasContactError));
        this.OnPropertyChanged(nameof(this.QuickReplyErrorText));
        this.OnPropertyChanged(nameof(this.HasQuickReplyError));
        this.OnPropertyChanged(nameof(this.CompactAssignmentErrorText));
        this.OnPropertyChanged(nameof(this.HasCompactAssignmentError));
    }
}
