// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// The customer behind an omnichannel room: inline edit and copy, the member's omnichannel rights, the error line,
/// the channel account notices and the assignment, merge and friend-request child ViewModels.
/// </summary>
public sealed partial class CustomerInfoViewModel : ObservableObject, IOmnichannelActions, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly ActionNotice _actionBanner;
    private readonly Dictionary<Guid, int> _conversationPushes = [];
    private readonly Dictionary<Guid, string> _loadedPhones = [];
    private readonly Dictionary<Guid, (Guid Contact, Task Load)> _contactLoads = [];

    // Per conversation, the contact whose details its latest load brought. Only while the conversation still names
    // that contact may its editor save.
    private readonly Dictionary<Guid, Guid> _detailsLoaded = [];

    // The contact the panel of the open conversation shows.
    private Guid _shownContact;

    // What the editor itself put into its inputs; an input that differs was typed by the member.
    private string _filledName = string.Empty;
    private string _filledHandle = string.Empty;

    internal CustomerInfoViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        Func<string, Task>? clipboardTextWriter,
        ActionNotice actionBanner)
    {
        _session = session;
        _cache = cache;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _clipboardTextWriter = clipboardTextWriter;
        _actionBanner = actionBanner;
        _channelPermissions = session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty;
        this.OmnichannelAssignment = new OmnichannelAssignmentViewModel(session, loc, room, () => session.Account, () => this.CanAssignOmnichannel, updated => this.RoomUpdated?.Invoke(updated), roomId => this.ClearError(OmnichannelAction.Assignment, roomId), (roomId, status) => this.Fail(OmnichannelAction.Assignment, roomId, status), (roomId, message) => this.ShowError(OmnichannelAction.Assignment, roomId, message), time);
        this.CustomerChannels = new CustomerChannelsViewModel(loc, time, room, () => cache.Rooms, () => this.CanMergeCustomer, roomId => this.ChannelOpened?.Invoke(roomId) ?? Task.CompletedTask);
        room.PropertyChanged += this.OnRoomPropertyChanged;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
    }

    /// <summary>Raised when a customer edit changed what the conversation list shows.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised when an assignment change updated the given room.</summary>
    public event Action<ConversationRoomItem>? RoomUpdated;

    /// <summary>Raised when a row of the customer channels card is opened.</summary>
    public event Func<Guid, Task>? ChannelOpened;

    /// <summary>Raised when the name of a customer with the same number is tapped, with its conversation.</summary>
    public event Func<PhoneDuplicateItem, Task>? DuplicateOpened;

    /// <summary>Raised after the omnichannel rights changed.</summary>
    public event Action? PermissionsChanged;

    /// <summary>Raised after the channel account notices changed.</summary>
    public event Action? AccountNoticesChanged;

    private event Action? ErrorShown;

    event Action? IOmnichannelActions.ErrorShown
    {
        add => this.ErrorShown += value;
        remove => this.ErrorShown -= value;
    }

    OmnichannelPermissionSet IOmnichannelActions.Permissions => _channelPermissions;

    void IOmnichannelActions.ClearError(OmnichannelAction action, Guid roomId) => this.ClearError(action, roomId);

    void IOmnichannelActions.ShowError(OmnichannelAction action, Guid roomId, string message) => this.ShowError(action, roomId, message);

    void IOmnichannelActions.Fail(OmnichannelAction action, Guid roomId, OpStatus status) => this.Fail(action, roomId, status);

    /// <summary>Shows the customer fields of the room being opened and leaves inline editing.</summary>
    internal void ShowRoom(ConversationRoomItem room)
    {
        _shownContact = room.ChannelContactId;
        this.DetailsCustomerHandle = room.CustomerHandle;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerHandleCopied = false;
        this.PhoneDuplicates.Clear();
        this.FollowCardOnScreen();
        this.OnPropertyChanged(nameof(this.CanMergeCustomer));
        this.Export.Refresh();
    }

    /// <summary>
    /// The open conversation was left or taken away: nothing of its customer stays, also not what was typed into the
    /// editor, which is dropped as it is when another conversation is opened.
    /// </summary>
    internal void Clear()
    {
        this.DetailsCustomerHandle = string.Empty;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerHandleCopied = false;
        this.EditCustomerNameInput = _filledName = string.Empty;
        this.EditCustomerHandleInput = _filledHandle = string.Empty;
        this.PhoneDuplicates.Clear();
        this.Export.Refresh();
    }

    /// <summary>Re-evaluates the friend-request action for the room being opened.</summary>
    internal void NotifyFriendRequestAvailability() => _friendRequestModal?.NotifyAvailabilityChanged();

    /// <summary>Re-evaluates the friend-request action after the rows of the open conversation were built.</summary>
    internal void NotifyFriendInviteCards() => _friendRequestModal?.NotifyCardChanged();

    /// <summary>Releases the dialogs that listen for events.</summary>
    public void Dispose()
    {
        _friendRequestModal?.Dispose();
        _export?.Dispose();
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsCompactLayout)
            or nameof(WorkspaceNavigationViewModel.IsDetailsPaneOpen)
            or nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen)
            or nameof(WorkspaceNavigationViewModel.ActiveSection)
            or nameof(WorkspaceNavigationViewModel.IsCustomerRecordOpen))
        {
            this.FollowCardOnScreen();
        }

        if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsCompactLayout)
            or nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen)
            or nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen)
            or nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            _errorSeen |= this.IsErrorOnScreen();
            this.NotifyErrorPlaces();
        }
    }

    // The customer card is in the record of the customers section, and elsewhere in the details pane: a column of the
    // wide layout, its own screen on the compact one.
    private void FollowCardOnScreen()
    {
        this.PhoneDuplicates.IsCompact = _navigation.IsCompactLayout;
        this.PhoneDuplicates.SetShown(_navigation.IsCrmSection
            ? _navigation.IsCustomerRecordOpen
            : _navigation.IsCompactLayout ? _navigation.IsMobileDetailsOpen : _navigation.IsDetailsPaneOpen);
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
            : _loc.Format("OmnichannelErrorOtherConversationFormat", message);

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
        {
            this.OmnichannelMerge.ShowConversation(_room.ActiveRoomId);
            this.OmnichannelAssignment.ShowConversation(_room.ActiveRoomId);
        }

        // Leaving for the list keeps the error; only another conversation ends it.
        if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId)
            && _room.ActiveRoomId != Guid.Empty
            && _room.ActiveRoomId != _lastOpenRoomId)
        {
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

        if (e.PropertyName == nameof(ActiveRoomViewModel.IsOmnichannelRoom))
        {
            this.OmnichannelAssignment.NotifyActiveRoomKindChanged();
        }
    }

    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;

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

    private (OmnichannelAction Action, Guid RoomId, string Message)? _error;

    private Guid _lastOpenRoomId;

    // False while the latest error has had no place on screen; opening a conversation then keeps it.
    private bool _errorSeen;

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

    [RelayCommand]
    private void DismissOmnichannelError()
    {
        _error = null;
        this.OmnichannelErrorText = string.Empty;
        this.NotifyErrorPlaces();
    }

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

    private void ClearError(OmnichannelAction action, Guid roomId)
    {
        if (_error is { } error && error.Action == action && error.RoomId == roomId)
        {
            this.DismissOmnichannelError();
        }
    }

    private void ShowError(OmnichannelAction action, Guid roomId, string message)
    {
        // Cleared first, so the same text failing again is announced again.
        this.OmnichannelErrorText = string.Empty;
        _error = (action, roomId, message);
        this.OmnichannelErrorText = this.ErrorTextHere(roomId, message);
        _errorSeen = this.IsErrorOnScreen();
        this.NotifyErrorPlaces();
        this.ErrorShown?.Invoke();
    }

    private void Fail(OmnichannelAction action, Guid roomId, OpStatus status)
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
            this.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        }
    }

    /// <summary>True when the member may tag and edit conversations (handle permission).</summary>
    public bool CanHandleOmnichannel => _channelPermissions.CanHandle;

    /// <summary>True when the member may manage the organization tag catalog.</summary>
    public bool CanAssignOmnichannel => _channelPermissions.CanAssign;

    /// <summary>True when the member may edit the customer name and phone.</summary>
    public bool CanEditCustomerInfo => _channelPermissions.CanHandle;

    /// <summary>True when the open customer may be offered a merge: the member handles conversations and it is no group.</summary>
    public bool CanMergeCustomer => this.CanEditCustomerInfo && this.OmnichannelMerge.OffersOpenCustomer;

    /// <summary>For the editor: the open customer's details are not loaded and no request for them is running.</summary>
    public bool HasCustomerDetailsLoadFailed
        => !this.AreDetailsLoaded(_room.ActiveRoomId)
            && !(_contactLoads.TryGetValue(_room.ActiveRoomId, out (Guid Contact, Task Load) running)
                && running.Contact == this.ContactOf(_room.ActiveRoomId));

    /// <summary>
    /// True when the inline customer info editor can be saved: the customer's details are loaded, because a save
    /// sends the phone and an empty one deletes it. A name may stay empty only when the contact has none, so that its
    /// phone can be saved; a name it has cannot be cleared here.
    /// </summary>
    public bool CanSaveCustomerInfo
        => this.CanEditCustomerInfo
            && this.AreDetailsLoaded(_room.ActiveRoomId)
            && (!string.IsNullOrWhiteSpace(this.EditCustomerNameInput)
                || _cache.FindRoom(_room.ActiveRoomId) is { Section: WorkspaceSection.Omnichannel, ContactName.Length: 0 });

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
    internal void BeginEditCustomerInfo()
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanEditCustomerInfo)
        {
            return;
        }

        _navigation.IsDetailsPaneOpen = true;
        _room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
        // Not the title: without a name the title is a generated one, which must not be saved as the name.
        this.EditCustomerNameInput = _filledName = room.ContactName;
        this.EditCustomerHandleInput = _filledHandle = room.CustomerHandle;
        this.ClearError(OmnichannelAction.Contact, room.RoomId);
        this.IsEditingCustomerInfo = true;
        if (!this.AreDetailsLoaded(room.RoomId))
        {
            _ = this.LoadContactAsync(room);
        }

        this.NotifyDetailsLoad();
    }

    [RelayCommand]
    private Task RetryCustomerDetailsAsync()
        => _cache.FindRoom(_room.ActiveRoomId) is { } room ? this.LoadContactAsync(room) : Task.CompletedTask;

    private Guid ContactOf(Guid roomId) => _cache.FindRoom(roomId)?.ChannelContactId ?? Guid.Empty;

    private bool AreDetailsLoaded(Guid roomId)
        => _detailsLoaded.TryGetValue(roomId, out Guid contact) && contact == this.ContactOf(roomId);

    // One request at a time for a conversation and its contact: a second caller waits for the one that is running.
    private Task LoadContactAsync(ConversationRoomItem room)
    {
        // What was asked for may be older than the list: the conversation as held now says who the customer is.
        room = _cache.FindRoom(room.RoomId) ?? room;
        if (room.RoomId == _room.ActiveRoomId)
        {
            _ = this.FollowContact(room);
        }

        Guid contact = room.ChannelContactId;
        if (_contactLoads.TryGetValue(room.RoomId, out (Guid Contact, Task Load) running) && running.Contact == contact)
        {
            return running.Load;
        }

        _ = _detailsLoaded.Remove(room.RoomId);
        Task load = this.ReadContactAsync(room);
        if (!load.IsCompleted)
        {
            _contactLoads[room.RoomId] = (contact, load);
        }

        this.NotifyDetailsLoad();
        return load;
    }

    private async Task ReadContactAsync(ConversationRoomItem room)
    {
        try
        {
            (OpStatus status, string? phone) = await _session
                .LoadOmnichannelContactAsync(room.RoomId)
                .ConfigureAwait(true);

            // An answer about the contact the conversation had before a merge changes nothing.
            if (status == OpStatus.Ok && phone is not null && this.ContactOf(room.RoomId) == room.ChannelContactId)
            {
                this.ApplyLoadedPhone(room, phone);
            }
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            // The details stay not loaded; the editor says so and offers to try again.
        }
        finally
        {
            if (_contactLoads.TryGetValue(room.RoomId, out (Guid Contact, Task Load) running) && running.Contact == room.ChannelContactId)
            {
                _ = _contactLoads.Remove(room.RoomId);
            }

            this.NotifyDetailsLoad();
        }
    }

    private void ApplyLoadedPhone(ConversationRoomItem room, string phone)
    {
        _detailsLoaded[room.RoomId] = room.ChannelContactId;
        _loadedPhones[room.RoomId] = phone;
        ConversationRoomItem held = _cache.FindRoom(room.RoomId) ?? room;
        if (!string.Equals(held.CustomerHandle, phone, StringComparison.Ordinal))
        {
            _cache.UpdateRoom(held with { CustomerHandle = phone });
        }

        if (_room.ActiveRoomId != room.RoomId)
        {
            return;
        }

        this.DetailsCustomerHandle = phone;
        this.PhoneDuplicates.Follow(room.ChannelContactId, phone);
        this.FollowHandle(phone);
    }

    /// <summary>
    /// The server sent the open conversation: an input the member has not typed in takes the new value, so that a
    /// save does not put the old one, or an empty one, over it.
    /// </summary>
    internal void FollowPushedCustomer(ConversationRoomItem room)
    {
        bool moved = this.FollowContact(room);
        this.PhoneDuplicates.Follow(room.ChannelContactId, room.CustomerHandle);
        this.FollowInputs(room);
        if (moved)
        {
            // Also while editing: the header must not name the customer the conversation had before.
            _room.ShowTitle(room);
            _ = this.LoadContactAsync(room);
        }
    }

    // The open conversation names another contact than the panel shows: nothing of the one before stays on it.
    private bool FollowContact(ConversationRoomItem room)
    {
        if (room.ChannelContactId == _shownContact)
        {
            return false;
        }

        _shownContact = room.ChannelContactId;
        _ = _detailsLoaded.Remove(room.RoomId);
        this.DetailsCustomerHandle = room.CustomerHandle;
        this.IsCustomerHandleCopied = false;
        this.FollowInputs(room);
        this.NotifyDetailsLoad();
        return true;
    }

    private void FollowInputs(ConversationRoomItem room)
    {
        if (string.Equals(this.EditCustomerNameInput, _filledName, StringComparison.Ordinal))
        {
            this.EditCustomerNameInput = _filledName = room.ContactName;
        }

        this.FollowHandle(room.CustomerHandle);
    }

    private void FollowHandle(string phone)
    {
        if (string.Equals(this.EditCustomerHandleInput, _filledHandle, StringComparison.Ordinal))
        {
            this.EditCustomerHandleInput = _filledHandle = phone;
        }
    }

    private void NotifyDetailsLoad()
    {
        this.OnPropertyChanged(nameof(this.HasCustomerDetailsLoadFailed));
        this.OnPropertyChanged(nameof(this.CanSaveCustomerInfo));
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelEditCustomerInfo()
    {
        this.ClearError(OmnichannelAction.Contact, _room.ActiveRoomId);
        this.IsEditingCustomerInfo = false;
    }

    /// <summary>Records that the server sent this conversation, so a failed save does not put older values over it.</summary>
    internal void NoteConversationPush(Guid roomId)
        => _conversationPushes[roomId] = _conversationPushes.GetValueOrDefault(roomId) + 1;

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSaveCustomerInfo))]
    private async Task SaveCustomerInfoAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || !this.CanSaveCustomerInfo)
        {
            return;
        }

        string nextName = this.EditCustomerNameInput.Trim();
        string nextTitle = nextName.Length > 0 ? nextName : room.Title;
        string nextPhone = this.EditCustomerHandleInput.Trim();
        Guid roomId = room.RoomId;
        int pushesBefore = _conversationPushes.GetValueOrDefault(roomId);
        _ = _loadedPhones.Remove(roomId);

        // Optimistic: header, cache and details show the new values while the server call is in flight.
        this.ClearError(OmnichannelAction.Contact, roomId);
        ConversationRoomItem saving = room with { Title = nextTitle, ContactName = nextName, CustomerHandle = nextPhone };
        _cache.UpdateRoom(saving);
        _room.ShowTitle(saving);
        this.DetailsCustomerHandle = nextPhone;
        this.ListInvalidated?.Invoke();

        OpStatus? status = null;
        string? thrown = null;
        try
        {
            status = await _session
                .UpdateOmnichannelCustomerInfoAsync(roomId, nextName, nextPhone)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            thrown = _actionBanner.ThrownText(ex);
        }

        bool open = _room.ActiveRoomId == roomId;
        if (status == OpStatus.Ok)
        {
            if (open)
            {
                this.IsEditingCustomerInfo = false;
                this.IsCustomerHandleCopied = false;
                if (!string.Equals(nextPhone, room.CustomerHandle, StringComparison.Ordinal))
                {
                    // A push during the save may have asked before the server held the new number, so ask again.
                    this.PhoneDuplicates.Follow(room.ChannelContactId, nextPhone);
                    this.PhoneDuplicates.Refresh();
                }
            }

            return;
        }

        // What the server holds stays: a pushed conversation replaced the optimistic one, even with the same values.
        if (_conversationPushes.GetValueOrDefault(roomId) == pushesBefore
            && _cache.FindRoom(roomId) is { } now
            && now.ChannelContactId == room.ChannelContactId)
        {
            _cache.UpdateRoom(now with
            {
                Title = now.Title == nextTitle ? room.Title : now.Title,
                ContactName = now.ContactName == nextName ? room.ContactName : now.ContactName,
                CustomerHandle = _loadedPhones.TryGetValue(roomId, out string? loaded)
                    ? loaded
                    : now.CustomerHandle == nextPhone ? room.CustomerHandle : now.CustomerHandle,
            });
        }

        if (open && _cache.FindRoom(roomId) is { } held)
        {
            _room.ShowTitle(held);
            this.DetailsCustomerHandle = held.CustomerHandle;
            if (status == OpStatus.Conflict)
            {
                // What was typed was meant for a customer that was merged away: the editor takes what the conversation
                // holds now, and follows the customer that stays when it arrives later.
                _filledName = this.EditCustomerNameInput;
                _filledHandle = this.EditCustomerHandleInput;
                this.FollowInputs(held);
            }
        }

        this.ListInvalidated?.Invoke();
        if (open)
        {
            if (status is { } refused)
            {
                this.Fail(OmnichannelAction.Contact, roomId, refused);
            }
            else
            {
                this.ShowError(OmnichannelAction.Contact, roomId, thrown!);
            }

            return;
        }

        _actionBanner.Show(status is { } late ? this.OmnichannelErrorFor(late, OmnichannelErrorKind.Contact) : thrown!);
        if (status == OpStatus.Forbidden)
        {
            this.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        }
    }

    internal async Task LoadDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            this.OmnichannelAssignment.Reset();
            return;
        }

        await this.LoadContactAsync(room).WaitAsync(ct).ConfigureAwait(true);

        // The details of a conversation that is no longer on screen do not fill the panel of the one that is.
        if (_room.ActiveRoomId == room.RoomId)
        {
            this.OmnichannelAssignment.Show(room);
        }
    }

    internal void ApplyChannelAccountNotices(IReadOnlyList<ChannelAccountNoticeItem> notices)
    {
        _channelAccountNotices = notices ?? [];
        this.OmnichannelAssignment.NotifyAssignRightsChanged();
        this.OnPropertyChanged(nameof(this.HasChannelAccountNotice));
        this.OnPropertyChanged(nameof(this.ChannelAccountNoticeText));
        this.AccountNoticesChanged?.Invoke();
    }

    internal void ApplyOmnichannelPermissions(OmnichannelPermissionSet permissions)
    {
        _channelPermissions = permissions ?? OmnichannelPermissionSet.Empty;
        this.OmnichannelAssignment.NotifyAssignRightsChanged();
        this.OnPropertyChanged(nameof(this.CanHandleOmnichannel));
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannel));
        this.OnPropertyChanged(nameof(this.CanEditCustomerInfo));
        this.OnPropertyChanged(nameof(this.CanMergeCustomer));
        this.PhoneDuplicates.RefreshRights();
        this.OnPropertyChanged(nameof(this.CanSaveCustomerInfo));
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
        this.PermissionsChanged?.Invoke();

        this.CustomerChannels.Refresh();
        _friendRequestModal?.NotifyAvailabilityChanged();
        this.Export.Refresh();
    }

    internal string OmnichannelErrorFor(OpStatus status, OmnichannelErrorKind kind)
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

    /// <summary>"Merge customers" flow of the omnichannel details pane.</summary>
    public OmnichannelMergeViewModel OmnichannelMerge => field ??= new(_session, _loc, _room, () => _channelPermissions.CanHandle, () => _cache.Rooms);

    /// <summary>The line on the customer card about other customers with the same phone number.</summary>
    public PhoneDuplicateViewModel PhoneDuplicates => field ??= new(
        _session,
        _loc,
        () => this.CanMergeCustomer,
        duplicate => this.DuplicateOpened?.Invoke(duplicate) ?? Task.CompletedTask,
        this.OmnichannelMerge);

    /// <summary>Phone lookup and friend request modal of the omnichannel conversation drawer.</summary>
    public ChannelFriendRequestModalViewModel ChannelFriendRequestModal => _friendRequestModal ??= new(_session, _loc, _time, _room, _cache.FindRoom, () => _channelPermissions, () => _cache.Rooms, this.IsConversationShown) { HasWaitingInvite = _cache.HasOpenFriendInvite };

    private ChannelFriendRequestModalViewModel? _friendRequestModal;

    /// <summary>Gets the export of the open customer's personal data.</summary>
    public CustomerExportViewModel Export => _export ??= new(_session, _loc, () => _cache.FindRoom(_room.ActiveRoomId));

    private CustomerExportViewModel? _export;

    // A phone that shows the list has no conversation on screen.
    private bool IsConversationShown() => !_navigation.IsCompactLayout || _navigation.IsMobileConversationOpen;

    private IReadOnlyList<ChannelAccountNoticeItem> _channelAccountNotices = [];

    /// <summary>Omnichannel assignment panel: assigned agents, assignee picker, assign-to-me and unassign-all.</summary>
    public OmnichannelAssignmentViewModel OmnichannelAssignment { get; }

    /// <summary>"Customer channels" card of the omnichannel details.</summary>
    public CustomerChannelsViewModel CustomerChannels { get; }

    /// <summary>Customer handle for the omnichannel details drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomerHandle))]
    public partial string DetailsCustomerHandle { get; set; } = string.Empty;

    /// <summary>True when the customer has a phone or handle to copy.</summary>
    public bool HasCustomerHandle => !string.IsNullOrWhiteSpace(this.DetailsCustomerHandle);

    /// <summary>Reply window of the open conversation; the panel shows the time left.</summary>
    public ReplyWindowViewModel ReplyWindow => _room.ReplyWindow;

    /// <summary>True when at least one channel account needs to be signed in again (managers only).</summary>
    public bool HasChannelAccountNotice => _channelAccountNotices.Count > 0;

    /// <summary>Localized manager notice about channel accounts that need to be signed in again.</summary>
    public string ChannelAccountNoticeText => _channelAccountNotices.Count switch
    {
        0 => string.Empty,
        1 => _loc.Format("ChannelAccountReloginNoticeFormat", _channelAccountNotices[0].DisplayName),
        _ => _loc.Format("ChannelAccountReloginNoticeManyFormat", _channelAccountNotices.Count),
    };
}
