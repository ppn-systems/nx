// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Common;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// The sidebar conversation list: rows, filter tabs, search, the stranger row, hidden rooms, unread totals,
/// selection, labels and the shared pin and unread markers.
/// </summary>
public sealed partial class ConversationListViewModel : ObservableObject
{
    private const int MarkReadAtOnce = 4;

    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly RoomDraftStore _draftStore;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly AvatarBytesHydrator _avatars;
    private readonly ContactsViewModel _contacts;
    private readonly IOmnichannelActions _omnichannel;

    internal ConversationListViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        RoomDraftStore draftStore,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        AvatarBytesHydrator avatars,
        ContactsViewModel contacts,
        IUIDispatcher dispatcher,
        IOmnichannelActions omnichannel,
        ConversationLabelManagerViewModel labels,
        ConversationLabelManagerViewModel omnichannelLabels,
        SidebarMessageSearchViewModel messageSearch)
    {
        _session = session;
        _cache = cache;
        _draftStore = draftStore;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _avatars = avatars;
        _contacts = contacts;
        _omnichannel = omnichannel;
        this.Labels = labels;
        this.OmnichannelLabels = omnichannelLabels;
        labels.PropertyChanged += this.OnLabelsDialogChanged;
        omnichannelLabels.PropertyChanged += this.OnLabelsDialogChanged;
        this.MessageSearch = messageSearch;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
        this.Inbox = new InboxFilterViewModel(
            session, dispatcher, loc, time, navigation, room, cache, omnichannelLabels, () => this.ActiveFilter, this.RefreshConversationList, omnichannel);
        this.Inbox.TotalsChanged += this.ShowTabCounts;
        this.Inbox.Closed += () =>
        {
            // The team chat's tab and its requests are not the inbox's to take away.
            if (navigation.IsOmnichannelSection)
            {
                this.SelectFilter(ConversationFilterKind.All);
            }
        };
        cache.RoomList.Gone += roomId => _rows.Remove(roomId);
        this.Placeholder = new LoadingPlaceholder(time, dispatcher.Post);
        this.Placeholder.PropertyChanged += (_, _) => this.RefreshEmptyState();

        // There from the start: rows that come later do not push them in.
        this.RebuildFilterTabs();
    }

    // Every row made so far, also those off screen: coming back to a section or a filter makes none again.
    private readonly Dictionary<Guid, ConversationListItemViewModel> _rows = [];

    /// <summary>Raised when the user picks a row; never for a selection made by the list itself.</summary>
    public event Action<Guid>? ConversationPicked;

    /// <summary>Raised after the rows were refreshed.</summary>
    public event Action? Refreshed;

    /// <summary>Selects the row of <paramref name="roomId"/> without reporting a user pick.</summary>
    internal void Select(Guid roomId) => this.SetSelectedSilently(this.FindConversationItem(roomId));

    /// <summary>Clears the selected row without reporting a user pick.</summary>
    internal void ClearSelection() => this.SetSelectedSilently(null);

    private void SetSelectedSilently(ConversationListItemViewModel? item)
    {
        _suppressSelectionCallback = true;
        try
        {
            this.SelectedConversation = item;
        }
        finally
        {
            _suppressSelectionCallback = false;
        }
    }

    /// <summary>Records that the contacts views already reflect the current rooms and labels.</summary>
    internal void MarkContactsInputsApplied()
        => _contactsInputSignature = ContactsInputSignature.Compute(_cache.Rooms, this.Labels.Items, _time.GetUtcNow());

    private void OnLabelsDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConversationLabelManagerViewModel.IsDialogOpen))
        {
            this.OnPropertyChanged(nameof(this.DialogLabels));
        }
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            this.OnPropertyChanged(nameof(this.ActiveLabels));
        }
    }

    /// <summary>True when the sidebar is currently filtering to Stranger 1-1 direct conversations.</summary>
    [ObservableProperty]
    public partial bool IsStrangersFilterActive { get; set; }

    /// <summary>True when at least one Stranger 1-1 conversation exists in Internal Chat.</summary>
    [ObservableProperty]
    public partial bool HasStrangerConversations { get; set; }

    /// <summary>True when the virtual <c>Messages from strangers</c> row should be shown in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowStrangersSummaryRow { get; set; }

    /// <summary>Short timestamp of the most recent Stranger 1-1 conversation activity.</summary>
    [ObservableProperty]
    public partial string StrangersSummaryTimestampText { get; set; } = string.Empty;

    /// <summary>Total unread count across all Stranger 1-1 conversations.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStrangersSummaryUnread))]
    [NotifyPropertyChangedFor(nameof(StrangersSummaryUnreadBadgeText))]
    public partial int StrangersSummaryUnreadCount { get; set; }

    /// <summary>True when unread stranger messages exist.</summary>
    public bool HasStrangersSummaryUnread => this.StrangersSummaryUnreadCount > 0;

    /// <summary>Formatted unread badge text for the <c>Messages from strangers</c> row.</summary>
    public string StrangersSummaryUnreadBadgeText => BadgeTextFormatter.FormatUnread(this.StrangersSummaryUnreadCount);

    /// <summary>True when hidden conversations are visible in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowHiddenConversations { get; set; }

    partial void OnShowHiddenConversationsChanged(bool value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    [RelayCommand]
    private void ToggleShowHiddenConversations()
        => this.ShowHiddenConversations = !this.ShowHiddenConversations;

    /// <summary>Marks all unread conversations in the active section as read up to their latest sequence.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task MarkAllConversationsReadAsync(CancellationToken ct)
    {
        this.MarkAllFailed = false;
        List<ConversationRoomItem> unread = [];
        for (int i = 0; i < _cache.Rooms.Count; i++)
        {
            ConversationRoomItem room = _cache.Rooms[i];
            if (room.Section == _navigation.ActiveSection && (room.UnreadCount > 0 || room.MentionCount > 0))
            {
                unread.Add(room);
            }
        }

        // After one call got no answer the rest run together, so a silent server costs one more wait, not one per room.
        List<Task<bool>> running = [];
        int atOnce = MarkReadAtOnce;
        for (int i = 0; i < unread.Count; i++)
        {
            while (running.Count >= atOnce)
            {
                Task<bool> done = await Task.WhenAny(running).ConfigureAwait(true);
                _ = running.Remove(done);
                if (!await done.ConfigureAwait(true))
                {
                    atOnce = int.MaxValue;
                }
            }

            running.Add(this.MarkRoomReadAsync(unread[i], ct));
        }

        _ = await Task.WhenAll(running).ConfigureAwait(true);
        this.RefreshConversationList();
    }

    // False only when no answer came.
    private async Task<bool> MarkRoomReadAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.LastSeq > room.LastReadSeq)
        {
            OpStatus? status = await SessionCallGuard
                .RunAsync<OpStatus?>(
                    async () => await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true),
                    null)
                .ConfigureAwait(true);
            if (status != OpStatus.Ok)
            {
                this.MarkAllFailed = true;
                return status is not null;
            }
        }

        _ = _cache.UpdateRoomReadState(room.RoomId, Math.Max(room.LastReadSeq, room.LastSeq), 0);
        return true;
    }

    private ActionNotice? _notice;

    /// <summary>Says that it is not known whether the unread marker changed.</summary>
    public ActionNotice Notice => _notice ??= new(_loc);

    /// <summary>True after "mark all read" left at least one room unmarked.</summary>
    [ObservableProperty]
    public partial bool MarkAllFailed { get; set; }

    /// <summary>Pins or unpins an omnichannel conversation for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationPinAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, OmnichannelAction.Pin, out ConversationRoomItem? room))
        {
            return;
        }

        await this.ChangeMarkerAsync(
                OmnichannelAction.Pin,
                room.RoomId,
                () => _session.SetRoomPreferenceAsync(room.RoomId, !room.IsPinned, RoomMuteState.ToWireUnixMs(room, _time.GetUtcNow()), room.IsHidden))
            .ConfigureAwait(true);
    }

    /// <summary>Marks an omnichannel conversation unread, or read again, for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationUnreadAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, OmnichannelAction.Unread, out ConversationRoomItem? room))
        {
            return;
        }

        await this.ChangeMarkerAsync(
                OmnichannelAction.Unread,
                room.RoomId,
                () => _session.CustomerConversations.SetOmnichannelManualUnreadAsync(room.RoomId, !room.IsMarkedUnread))
            .ConfigureAwait(true);
    }

    // A refusal shows where the errors of the inbox show; only a missing answer needs words of its own.
    private async Task ChangeMarkerAsync(OmnichannelAction action, Guid roomId, Func<Task<OpStatus>> change)
    {
        OpStatus? answer = null;
        _ = await this.Notice
            .RunAsync(async () =>
            {
                answer = await change().ConfigureAwait(true);
                return OpStatus.Ok;
            })
            .ConfigureAwait(true);
        if (answer == OpStatus.Ok)
        {
            _omnichannel.ClearError(action, roomId);
        }
        else if (answer is { } refused)
        {
            _omnichannel.Fail(action, roomId, refused);
        }
    }

    private bool TryGetMarkerRoom(Guid roomId, OmnichannelAction action, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConversationRoomItem? room)
    {
        room = _cache.FindRoom(roomId) ?? (this.Inbox.IsActive ? this.Inbox.Find(roomId) : null);
        if (room is null)
        {
            return false;
        }

        if (!ThreadMarkerPolicy.Allows(room, _omnichannel.Permissions, _session.ChannelAccounts.IsChannelAccountManager(room.ChannelAccountId)))
        {
            _omnichannel.Fail(action, room.RoomId, OpStatus.Forbidden);
            return false;
        }

        return true;
    }

    /// <summary>Clears the shared manual-unread marker of a room the member just opened, when the member may.</summary>
    internal async Task ClearManualUnreadOnOpenAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.IsMarkedUnread && ThreadMarkerPolicy.Allows(room, _omnichannel.Permissions, _session.ChannelAccounts.IsChannelAccountManager(room.ChannelAccountId)))
        {
            // Nobody asked for this: a failure is recorded and the marker stays until the room is opened again.
            _ = await SessionCallGuard
                .RunAsync(() => _session.CustomerConversations.SetOmnichannelManualUnreadAsync(room.RoomId, false, ct), OpStatus.Unavailable)
                .ConfigureAwait(true);
        }
    }

    partial void OnSelectedConversationChanged(ConversationListItemViewModel? value)
    {
        if (_suppressSelectionCallback || value is null)
        {
            return;
        }

        this.ConversationPicked?.Invoke(value.RoomId);
    }

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.RefreshConversationList();
        this.MessageSearch.SetQuery(value);
        this.RefreshEmptyState();
    }

    internal void RebuildFilterTabs()
        => this.FilterTabs.ReplaceAll(ConversationSidebarFilter.BuildFilterTabs(this.ActiveFilter, _loc, this.SelectFilter, this.Inbox));

    private void ShowTabCounts()
    {
        foreach (FilterTabItemViewModel tab in this.FilterTabs)
        {
            tab.CountText = this.Inbox.TabCount(tab.Kind);
        }
    }

    /// <summary>The filters of the customer inbox.</summary>
    public InboxFilterViewModel Inbox { get; }

    partial void OnActiveFilterChanged(ConversationFilterKind value) => this.Inbox.OnTabChanged();

    private void SelectFilter(ConversationFilterKind kind)
    {
        this.ActiveFilter = kind;
        this.IsStrangersFilterActive = false;
        foreach (FilterTabItemViewModel tab in this.FilterTabs)
        {
            tab.IsSelected = tab.Kind == kind;
        }

        this.RefreshConversationList();
    }

    /// <summary>The step dots and task bells of the customer rows.</summary>
    internal CustomerListMarks? CustomerMarks { get; set; }

    private readonly FoldedTextCache _foldedText = new();

    private int? _contactsInputSignature;

    private void RefreshContactsIfInputsChanged(DateTimeOffset now)
    {
        int signature = ContactsInputSignature.Compute(_cache.Rooms, this.Labels.Items, now);
        if (_contactsInputSignature == signature)
        {
            return;
        }

        _contactsInputSignature = signature;
        _contacts.RebuildViews();
    }

    private int _refreshHolds;
    private bool _refreshHeld;

    /// <summary>Makes one refresh of all that is asked for until the returned value is disposed.</summary>
    internal RefreshHold HoldRefresh()
    {
        _refreshHolds++;
        return new RefreshHold(this);
    }

    private void ReleaseRefresh()
    {
        if (--_refreshHolds == 0 && _refreshHeld)
        {
            _refreshHeld = false;
            this.RefreshConversationList();
        }
    }

    internal readonly struct RefreshHold(ConversationListViewModel list) : IDisposable
    {
        public void Dispose() => list.ReleaseRefresh();
    }

    internal void RefreshConversationList()
    {
        if (_refreshHolds > 0)
        {
            _refreshHeld = true;
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms = [];

        WorkspaceUnreadSnapshot unread = ConversationSidebarFilter.FilterRooms(
            _cache.Rooms,
            _navigation.ActiveSection,
            this.ActiveFilter,
            this.SearchQuery,
            _draftStore,
            now,
            _loc,
            visibleRooms,
            _foldedText,
            this.ActiveLabels.GetActiveFilterRoomSet(),
            this.ShowHiddenConversations,
            this.IsStrangersFilterActive);

        // The totals above are of what the device holds; the filtered rows are the server's and count in none of them.
        if (this.Inbox.IsActive)
        {
            this.ShowInboxRows(visibleRooms, now);
        }

        this.InternalUnreadTotal = unread.InternalUnreadTotal;
        this.OmnichannelUnreadTotal = unread.OmnichannelUnreadTotal;
        this.ScopePriorityBadgeCount = unread.ScopePriorityBadgeCount;
        this.HasStrangerConversations = unread.StrangerRoomCount > 0;
        this.StrangersSummaryUnreadCount = unread.StrangerUnreadTotal;
        this.StrangersSummaryTimestampText = unread.LatestStrangerActivityAtUtc is { } latestStranger
            ? RelativeTimeFormatter.FormatShort(latestStranger, now, _loc)
            : string.Empty;
        this.ShowStrangersSummaryRow = _navigation.ActiveSection == WorkspaceSection.InternalChat
            && this.ActiveFilter == ConversationFilterKind.All
            && !this.IsStrangersFilterActive
            && string.IsNullOrWhiteSpace(this.SearchQuery)
            && !this.ActiveLabels.HasActiveFilter
            && unread.StrangerRoomCount > 0;
        this.RefreshContactsIfInputsChanged(now);

        HashSet<ConversationListItemViewModel> onScreen = [.. this.Conversations];

        Dictionary<Guid, int>? internalLabelColors = null;
        Dictionary<Guid, int>? omnichannelLabelColors = null;
        List<ConversationListItemViewModel> items = new(visibleRooms.Count);
        for (int i = 0; i < visibleRooms.Count; i++)
        {
            (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
            Dictionary<Guid, int> labelColors = r.Section == WorkspaceSection.Omnichannel
                ? omnichannelLabelColors ??= this.OmnichannelLabels.BuildPrimaryLabelColorIndex()
                : internalLabelColors ??= this.Labels.BuildPrimaryLabelColorIndex();
            bool hasLabel = labelColors.TryGetValue(r.RoomId, out int labelColor);
            string unitBadge = UnitBadgeFormatter.Format(r.ManagedUnitKind, _loc);
            string muteText = RoomMuteState.Describe(r, now, _time.LocalTimeZone, _loc);
            // An overseen room previews no message; the line says that a deleted one is deleted.
            string preview = r.IsDeleted ? _loc.OverseeDeletedRoom : r.LastMessagePreview;
            string prefix = r.IsDeleted ? string.Empty : r.LastMessageSenderPrefix;
            if (_rows.TryGetValue(r.RoomId, out ConversationListItemViewModel? reused)
                && reused.HasSameImmutableShape(r, unitBadge))
            {
                reused.UpdateInPlace(
                    timestampText,
                    prefix,
                    preview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount,
                    hasLabel,
                    labelColor,
                    RoomMuteState.IsActive(r, now),
                    r.IsMarkedUnread,
                    muteText);
                // A picture that did not load is asked for again when the row comes back on screen.
                if (reused.AvatarBytes is null && !onScreen.Contains(reused))
                {
                    this.LoadAvatar(reused);
                }

                this.CustomerMarks?.Apply(reused, r);
                reused.ShowStranger(r.IsCustomerStranger, _loc);
                items.Add(reused);
                continue;
            }

            ConversationListItemViewModel item = new(
                r.RoomId,
                r.Kind,
                r.ExternalChannel,
                r.Title,
                VietnameseTextFolder.ExtractInitials(r.Title),
                r.AvatarColorIndex,
                r.IsPinned,
                r.IsOverseeReadOnly,
                timestampText,
                prefix,
                preview,
                draftSnippet,
                r.UnreadCount,
                r.MentionCount)
            {
                HasPrimaryLabel = hasLabel,
                PrimaryLabelColorIndex = labelColor,
                AvatarObjectId = r.AvatarObjectId,
                UnitBadgeText = unitBadge,
                IsGroup = r.IsGroup,
                IsMuted = RoomMuteState.IsActive(r, now),
                MuteText = muteText,
                IsMarkedUnread = r.IsMarkedUnread,
                OffersMarkers = ThreadMarkerPolicy.Offers(r),
            };
            this.LoadAvatar(item);
            this.CustomerMarks?.Apply(item, r);
            item.ShowStranger(r.IsCustomerStranger, _loc);
            _rows[r.RoomId] = item;
            items.Add(item);
        }

        _suppressSelectionCallback = true;
        try
        {
            if (this.Conversations.SynchronizeOrReplaceTo(items))
            {
                // The list control dropped its selection with the rows.
                this.SelectedConversation = null;
            }

            ConversationListItemViewModel? active = this.FindConversationItem(_room.ActiveRoomId);
            if (!ReferenceEquals(this.SelectedConversation, active))
            {
                this.SelectedConversation = active;
            }
        }
        finally
        {
            _suppressSelectionCallback = false;
        }

        this.HasOverseeRows = items.Exists(static i => i.IsOverseeReadOnly);
        this.RefreshEmptyState();
        this.Refreshed?.Invoke();
    }

    // In the server's order, narrowed by the search box; a pinned conversation does not jump ahead.
    private void ShowInboxRows(List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms, DateTimeOffset now)
    {
        visibleRooms.Clear();
        string query = VietnameseTextFolder.Fold(this.SearchQuery);
        foreach (ConversationRoomItem room in this.Inbox.Rows())
        {
            if (_foldedText.ContainsPrefolded(room.Title, query) || _foldedText.ContainsPrefolded(room.LastMessagePreview, query))
            {
                visibleRooms.Add((room, RelativeTimeFormatter.FormatShort(room.LastActivityAtUtc, now, _loc), _draftStore.GetSnippet(room.RoomId)));
            }
        }
    }

    internal ConversationListItemViewModel? FindConversationItem(Guid roomId)
    {
        for (int i = 0; i < this.Conversations.Count; i++)
        {
            if (this.Conversations[i].RoomId == roomId)
            {
                return this.Conversations[i];
            }
        }

        return null;
    }

    private bool _suppressSelectionCallback;

    /// <summary>Personal conversation label manager and sidebar multi-label filter controller for Internal Chat.</summary>
    public ConversationLabelManagerViewModel Labels { get; }

    /// <summary>Organization-shared label manager and sidebar multi-label filter controller for Omnichannel.</summary>
    public ConversationLabelManagerViewModel OmnichannelLabels { get; }

    /// <summary>Active label manager matching the current workspace section.</summary>
    public ConversationLabelManagerViewModel ActiveLabels
        => _navigation.IsOmnichannelSection ? this.OmnichannelLabels : this.Labels;

    /// <summary>
    /// The manager whose dialog is open. Not always the active one: a record of the customers section manages the labels
    /// of its conversation from outside the inbox.
    /// </summary>
    public ConversationLabelManagerViewModel DialogLabels
        => this.OmnichannelLabels.IsDialogOpen ? this.OmnichannelLabels : this.Labels;

    /// <summary>Message hits of the main sidebar search box.</summary>
    public SidebarMessageSearchViewModel MessageSearch { get; }

    /// <summary>Filtered conversations shown in the sidebar.</summary>
    public ObservableRangeList<ConversationListItemViewModel> Conversations { get; } = [];

    /// <summary>Filter pills shown above <see cref="Conversations"/>.</summary>
    public ObservableRangeList<FilterTabItemViewModel> FilterTabs { get; } = [];

    /// <summary>Active conversation filter pill.</summary>
    [ObservableProperty]
    public partial ConversationFilterKind ActiveFilter { get; set; } = ConversationFilterKind.All;

    /// <summary>Diacritic-insensitive room search query.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Currently selected sidebar conversation item.</summary>
    [ObservableProperty]
    public partial ConversationListItemViewModel? SelectedConversation { get; set; }

    /// <summary>Total unread count for Internal Chat section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInternalUnread))]
    [NotifyPropertyChangedFor(nameof(InternalUnreadBadgeText))]
    public partial int InternalUnreadTotal { get; set; }

    /// <summary>Total unread count for Omnichannel section badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelUnread))]
    [NotifyPropertyChangedFor(nameof(OmnichannelUnreadBadgeText))]
    public partial int OmnichannelUnreadTotal { get; set; }

    /// <summary>Total mention + DM unread count for server rail badge.</summary>
    public int ScopePriorityBadgeCount { get; private set; }

    /// <summary>Formatted badge text for Internal Chat unread messages.</summary>
    public string InternalUnreadBadgeText
        => this.InternalUnreadTotal > 5 ? "5+" : this.InternalUnreadTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formatted badge text for Omnichannel unread messages.</summary>
    public string OmnichannelUnreadBadgeText
        => this.OmnichannelUnreadTotal > 5 ? "5+" : this.OmnichannelUnreadTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when Internal Chat has unread messages.</summary>
    public bool HasInternalUnread => this.InternalUnreadTotal > 0;

    /// <summary>True when Omnichannel has unread messages.</summary>
    public bool HasOmnichannelUnread => this.OmnichannelUnreadTotal > 0;

    private void LoadAvatar(ConversationListItemViewModel item)
    {
        if (item.AvatarObjectId == Guid.Empty)
        {
            return;
        }

        item.AvatarBytes = this.TryGetAvatar(item.AvatarObjectId);
        if (item.AvatarBytes is null)
        {
            this.RequestAvatar(item.AvatarObjectId, bytes => item.AvatarBytes = bytes);
        }
    }

    private byte[]? TryGetAvatar(Guid objectId)
        => _avatars.TryGet(objectId, out byte[]? bytes) ? bytes : null;

    private void RequestAvatar(Guid objectId, Action<byte[]> onReady)
        => _avatars.Request(objectId, onReady);
}
