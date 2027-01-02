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
using Nx.UI.ViewModels.Workspace.Omnichannel.Groups;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// The customer behind an omnichannel room: inline edit and copy, the channel account notices and the assignment,
/// merge and friend-request child ViewModels. The error line is bound here and held by the omnichannel actions.
/// </summary>
public sealed partial class CustomerInfoViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly ActionNotice _actionBanner;
    private readonly OmnichannelActions _omnichannel;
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
        ActionNotice actionBanner,
        OmnichannelActions omnichannel)
    {
        _session = session;
        _cache = cache;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _clipboardTextWriter = clipboardTextWriter;
        _actionBanner = actionBanner;
        _omnichannel = omnichannel;
        this.OmnichannelAssignment = new OmnichannelAssignmentViewModel(session, loc, room, () => session.Account, () => this.CanAssignOmnichannel, updated => this.RoomUpdated?.Invoke(updated), roomId => omnichannel.ClearError(OmnichannelAction.Assignment, roomId), (roomId, status) => omnichannel.Fail(OmnichannelAction.Assignment, roomId, status), (roomId, message) => omnichannel.ShowError(OmnichannelAction.Assignment, roomId, message), time);
        this.CustomerChannels = new CustomerChannelsViewModel(loc, time, room, () => cache.Rooms, () => this.CanMergeCustomer, roomId => this.ChannelOpened?.Invoke(roomId) ?? Task.CompletedTask);
        room.PropertyChanged += this.OnRoomPropertyChanged;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
        omnichannel.PropertyChanged += this.OnOmnichannelPropertyChanged;
    }

    /// <summary>Raised when a customer edit changed what the conversation list shows.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised when an assignment change updated the given room.</summary>
    public event Action<ConversationRoomItem>? RoomUpdated;

    /// <summary>Raised when a row of the customer channels card is opened.</summary>
    public event Func<Guid, Task>? ChannelOpened;

    /// <summary>Raised when the name of a customer with the same number is tapped, with its conversation.</summary>
    public event Func<PhoneDuplicateItem, Task>? DuplicateOpened;

    /// <summary>Raised after the channel account notices changed.</summary>
    public event Action? AccountNoticesChanged;

    /// <summary>Shows the customer fields of the room being opened and leaves inline editing.</summary>
    internal void ShowRoom(ConversationRoomItem room)
    {
        _shownContact = room.ChannelContactId;
        this.CustomerPhone = room.CustomerHandle;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerPhoneCopied = false;
        this.PhoneDuplicates.Clear();
        this.FollowCardOnScreen();
        this.OnPropertyChanged(nameof(this.CanMergeCustomer));
        this.Export.Refresh();
        _channelToolsDialog?.RefreshCapabilities();
        _channelGroupHubDialog?.NotifyAvailabilityChanged();
    }

    /// <summary>
    /// The open conversation was left or taken away: nothing of its customer stays, also not what was typed into the
    /// editor, which is dropped as it is when another conversation is opened.
    /// </summary>
    internal void Clear()
    {
        this.CustomerPhone = string.Empty;
        this.IsEditingCustomerInfo = false;
        this.IsCustomerPhoneCopied = false;
        this.EditCustomerNameInput = _filledName = string.Empty;
        this.EditCustomerPhoneInput = _filledHandle = string.Empty;
        this.PhoneDuplicates.Clear();
        this.Export.Refresh();
        _channelToolsDialog?.RefreshCapabilities();
        _channelGroupHubDialog?.NotifyAvailabilityChanged();
    }

    /// <summary>Re-evaluates the friend-request action for the room being opened.</summary>
    internal void NotifyFriendRequestAvailability()
    {
        _friendRequestDialog?.NotifyAvailabilityChanged();
        _channelToolsDialog?.RefreshCapabilities();
        _channelGroupHubDialog?.NotifyAvailabilityChanged();
    }

    /// <summary>Re-evaluates the friend-request action after the rows of the open conversation were built.</summary>
    internal void NotifyFriendInviteCards() => _friendRequestDialog?.NotifyCardChanged();

    /// <summary>Releases the dialogs that listen for events.</summary>
    public void Dispose()
    {
        _omnichannel.PropertyChanged -= this.OnOmnichannelPropertyChanged;
        _friendRequestDialog?.Dispose();
        _channelToolsDialog?.Dispose();
        _channelGroupHubDialog?.Dispose();
        _export?.Dispose();
    }

    // The error members the views bind here change when the actions' do.
    private void OnOmnichannelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        => this.OnPropertyChanged(e.PropertyName);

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

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
        {
            this.OmnichannelMerge.ShowConversation(_room.ActiveRoomId);
            this.OmnichannelAssignment.ShowConversation(_room.ActiveRoomId);
        }

        if (e.PropertyName == nameof(ActiveRoomViewModel.IsOmnichannelRoom))
        {
            this.OmnichannelAssignment.NotifyActiveRoomKindChanged();
        }
    }

    /// <summary>True immediately after copying the customer contact handle.</summary>
    [ObservableProperty]
    public partial bool IsCustomerPhoneCopied { get; set; }

    /// <summary>True while inline editing the omnichannel customer display name and handle.</summary>
    [ObservableProperty]
    public partial bool IsEditingCustomerInfo { get; set; }

    /// <summary>Inline customer display name input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveCustomerInfo))]
    public partial string EditCustomerNameInput { get; set; } = string.Empty;

    /// <summary>Inline customer contact handle input.</summary>
    [ObservableProperty]
    public partial string EditCustomerPhoneInput { get; set; } = string.Empty;

    /// <inheritdoc cref="OmnichannelActions.OmnichannelErrorText" />
    public string OmnichannelErrorText => _omnichannel.OmnichannelErrorText;

    /// <inheritdoc cref="OmnichannelActions.HasOmnichannelError" />
    public bool HasOmnichannelError => _omnichannel.HasOmnichannelError;

    /// <inheritdoc cref="OmnichannelActions.IsListErrorVisible" />
    public bool IsListErrorVisible => _omnichannel.IsListErrorVisible;

    /// <inheritdoc cref="OmnichannelActions.ContactErrorText" />
    public string ContactErrorText => _omnichannel.ContactErrorText;

    /// <inheritdoc cref="OmnichannelActions.HasContactError" />
    public bool HasContactError => _omnichannel.HasContactError;

    /// <inheritdoc cref="OmnichannelActions.QuickReplyErrorText" />
    public string QuickReplyErrorText => _omnichannel.QuickReplyErrorText;

    /// <inheritdoc cref="OmnichannelActions.HasQuickReplyError" />
    public bool HasQuickReplyError => _omnichannel.HasQuickReplyError;

    /// <inheritdoc cref="OmnichannelActions.CompactAssignmentErrorText" />
    public string CompactAssignmentErrorText => _omnichannel.CompactAssignmentErrorText;

    /// <inheritdoc cref="OmnichannelActions.HasCompactAssignmentError" />
    public bool HasCompactAssignmentError => _omnichannel.HasCompactAssignmentError;

    /// <summary>Takes the error line away.</summary>
    public IRelayCommand DismissOmnichannelErrorCommand => _omnichannel.DismissOmnichannelErrorCommand;

    /// <summary>True when the member may tag and edit conversations (handle permission).</summary>
    public bool CanHandleOmnichannel => _omnichannel.Permissions.CanHandle;

    /// <summary>True when the member may manage the organization tag catalog.</summary>
    public bool CanAssignOmnichannel => _omnichannel.Permissions.CanAssign;

    /// <summary>True when the member may edit the customer name and phone.</summary>
    public bool CanEditCustomerInfo => _omnichannel.Permissions.CanHandle;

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
    private async Task CopyCustomerPhoneAsync()
    {
        if (string.IsNullOrWhiteSpace(this.CustomerPhone) || _clipboardTextWriter is null)
        {
            return;
        }

        await _clipboardTextWriter(this.CustomerPhone).ConfigureAwait(true);
        this.IsCustomerPhoneCopied = true;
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
        this.EditCustomerPhoneInput = _filledHandle = room.CustomerHandle;
        _omnichannel.ClearError(OmnichannelAction.Contact, room.RoomId);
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
                .CustomerContacts.LoadCustomerPhoneAsync(room.RoomId)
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

        this.CustomerPhone = phone;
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
        this.CustomerPhone = room.CustomerHandle;
        this.IsCustomerPhoneCopied = false;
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
        if (string.Equals(this.EditCustomerPhoneInput, _filledHandle, StringComparison.Ordinal))
        {
            this.EditCustomerPhoneInput = _filledHandle = phone;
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
        _omnichannel.ClearError(OmnichannelAction.Contact, _room.ActiveRoomId);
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
        string nextPhone = this.EditCustomerPhoneInput.Trim();
        Guid roomId = room.RoomId;
        int pushesBefore = _conversationPushes.GetValueOrDefault(roomId);
        _ = _loadedPhones.Remove(roomId);

        // Optimistic: header, cache and details show the new values while the server call is in flight.
        _omnichannel.ClearError(OmnichannelAction.Contact, roomId);
        ConversationRoomItem saving = room with { Title = nextTitle, ContactName = nextName, CustomerHandle = nextPhone };
        _cache.UpdateRoom(saving);
        _room.ShowTitle(saving);
        this.CustomerPhone = nextPhone;
        this.ListInvalidated?.Invoke();

        OpStatus? status = null;
        string? thrown = null;
        try
        {
            status = await _session
                .CustomerContacts.UpdateOmnichannelCustomerInfoAsync(roomId, nextName, nextPhone)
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
                this.IsCustomerPhoneCopied = false;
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
            this.CustomerPhone = held.CustomerHandle;
            if (status == OpStatus.Conflict)
            {
                // What was typed was meant for a customer that was merged away: the editor takes what the conversation
                // holds now, and follows the customer that stays when it arrives later.
                _filledName = this.EditCustomerNameInput;
                _filledHandle = this.EditCustomerPhoneInput;
                this.FollowInputs(held);
            }
        }

        this.ListInvalidated?.Invoke();
        if (open)
        {
            if (status is { } refused)
            {
                _omnichannel.Fail(OmnichannelAction.Contact, roomId, refused);
            }
            else
            {
                _omnichannel.ShowError(OmnichannelAction.Contact, roomId, thrown!);
            }

            return;
        }

        _actionBanner.Show(status is { } late ? _omnichannel.OmnichannelErrorFor(late, OmnichannelErrorKind.Contact) : thrown!);
        if (status == OpStatus.Forbidden)
        {
            _omnichannel.ReadPermissions();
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

    /// <summary>The rights changed: what the contact panel itself offers. The first to hear of it.</summary>
    internal void NotifyRights()
    {
        this.OmnichannelAssignment.NotifyAssignRightsChanged();
        this.OnPropertyChanged(nameof(this.CanHandleOmnichannel));
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannel));
        this.OnPropertyChanged(nameof(this.CanEditCustomerInfo));
        this.OnPropertyChanged(nameof(this.CanMergeCustomer));
        this.PhoneDuplicates.RefreshRights();
        this.OnPropertyChanged(nameof(this.CanSaveCustomerInfo));
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The rights changed: the cards and dialogs of the panel. The last to hear of it, after the workspace.</summary>
    internal void NotifyCardRights()
    {
        this.CustomerChannels.Refresh();
        _friendRequestDialog?.NotifyAvailabilityChanged();
        _channelToolsDialog?.RefreshCapabilities();
        _channelGroupHubDialog?.NotifyAvailabilityChanged();
        this.Export.Refresh();
    }

    /// <summary>"Merge customers" flow of the omnichannel details pane.</summary>
    public OmnichannelMergeViewModel OmnichannelMerge => field ??= new(_session.CustomerContacts, _loc, _room, () => _omnichannel.Permissions.CanHandle, () => _cache.Rooms);

    /// <summary>The line on the customer card about other customers with the same phone number.</summary>
    public PhoneDuplicateViewModel PhoneDuplicates => field ??= new(
        _session.CustomerContacts,
        _loc,
        () => this.CanMergeCustomer,
        duplicate => this.DuplicateOpened?.Invoke(duplicate) ?? Task.CompletedTask,
        this.OmnichannelMerge);

    /// <summary>Phone lookup and friend request dialog of the omnichannel conversation drawer.</summary>
    public ChannelFriendRequestDialogViewModel ChannelFriendRequestDialog => _friendRequestDialog ??= new(_session, _session.ChannelAccounts, _loc, _time, _room, _cache.FindRoom, () => _omnichannel.Permissions, () => _cache.Rooms, this.IsConversationShown) { HasWaitingInvite = _cache.HasOpenFriendInvite };

    private ChannelFriendRequestDialogViewModel? _friendRequestDialog;

    /// <summary>Extended channel tools dialog for the active omnichannel conversation.</summary>
    public ChannelToolsDialogViewModel ChannelToolsDialog => _channelToolsDialog ??= new(_session.ChannelTools, _loc, _room, _cache.FindRoom, () => _omnichannel.Permissions.CanRead);

    private ChannelToolsDialogViewModel? _channelToolsDialog;

    /// <summary>Channel group hub dialog for creating groups, joining via link, invite box, and adding friends.</summary>
    public ChannelGroupHubDialogViewModel ChannelGroupHubDialog => _channelGroupHubDialog ??= new(_session.ChannelTools, _session.ChannelAccounts, _loc, _time, () => _omnichannel.Permissions, () => _cache.Rooms);

    private ChannelGroupHubDialogViewModel? _channelGroupHubDialog;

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

    /// <summary>Phone number of the customer for the omnichannel details drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomerPhone))]
    public partial string CustomerPhone { get; set; } = string.Empty;

    /// <summary>True when the customer has a phone or handle to copy.</summary>
    public bool HasCustomerPhone => !string.IsNullOrWhiteSpace(this.CustomerPhone);

    /// <summary>Reply window of the open conversation; the panel shows the time left.</summary>
    public ReplyWindowViewModel ReplyWindow => _room.ReplyWindow;

    /// <summary>True when at least one channel account needs to be signed in again (managers only).</summary>
    public bool HasChannelAccountNotice => _channelAccountNotices.Count > 0;

    /// <summary>Localized manager notice about channel accounts that need to be signed in again.</summary>
    public string ChannelAccountNoticeText => _channelAccountNotices.Count switch
    {
        0 => string.Empty,
        1 => _loc.Format(nameof(LocalizationService.ChannelAccountReloginNoticeFormat), _channelAccountNotices[0].DisplayName),
        _ => _loc.Format(nameof(LocalizationService.ChannelAccountReloginNoticeManyFormat), _channelAccountNotices.Count),
    };
}
