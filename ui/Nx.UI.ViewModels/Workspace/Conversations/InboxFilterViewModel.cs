// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// The filters of the customer inbox. Each asks the server, and what it answers stays here: it is not put into the
/// conversation list, the unread totals or the device's store. Every read belongs to one set of choices; an answer to
/// an older set is dropped, and a conversation pushed while a read was under way wins over what the read answers.
/// </summary>
public sealed partial class InboxFilterViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan s_rereadGap = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_totalsGap = TimeSpan.FromSeconds(10);

    private readonly IWorkspaceSession _session;
    private readonly IInboxClient? _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly RoomStateCache _cache;
    private readonly ConversationLabelManagerViewModel _tags;
    private readonly Func<ConversationFilterKind> _tab;
    private readonly Action _rowsChanged;

    private List<Entry> _held = [];
    private readonly Dictionary<Guid, ConversationRoomItem> _pushedSince = [];
    private readonly HashSet<Guid> _goneSince = [];
    private HashSet<Guid> _tagIds = [];
    private InboxKey? _next;
    private InboxTotals? _totals;
    private int _generation;
    private int _totalsGeneration;
    private bool _answered;
    private bool _reading;
    private bool _rereadWanted;
    private bool _totalsStale = true;
    private bool _resetting;

    // A conversation the server no longer lists, kept while it is the one on screen.
    private Guid _kept;
    private InboxKey? _failedAfter;
    private int _pages;
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private DateTimeOffset _totalsAt = DateTimeOffset.MinValue;
    private CancellationTokenSource? _rereadTimer;
    private CancellationTokenSource? _totalsTimer;

    private InboxPhoneFilter _phone;
    private Charge _charge;
    private Guid _colleagueId;
    private string _colleagueName = string.Empty;
    private Dates _dates;

    internal InboxFilterViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        RoomStateCache cache,
        ConversationLabelManagerViewModel tags,
        Func<ConversationFilterKind> tab,
        Action rowsChanged)
    {
        _session = session;
        _client = session.InboxClient;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _navigation = navigation;
        _room = room;
        _cache = cache;
        _tags = tags;
        _tab = tab;
        _rowsChanged = rowsChanged;
        this.PhoneChoices =
        [
            new(() => this.ChoosePhone(InboxPhoneFilter.Any)),
            new(() => this.ChoosePhone(InboxPhoneFilter.WithPhone)),
            new(() => this.ChoosePhone(InboxPhoneFilter.WithoutPhone)),
        ];
        this.ChargeChoices =
        [
            new(() => this.ChooseCharge(Charge.Anyone)),
            new(() => this.ChooseCharge(Charge.Me)),
            new(() => this.ChooseCharge(Charge.Nobody)),
        ];
        this.ColleagueChoice = new(() => _ = this.OpenColleaguesAsync());
        this.DateChoices =
        [
            new(() => this.ChooseDates(Dates.Any)),
            new(() => this.ChooseDates(Dates.Today)),
            new(() => this.ChooseDates(Dates.Week)),
            new(() => this.ChooseDates(Dates.Month)),
            new(() => this.ChooseDates(Dates.Range)),
        ];
        this.Search = new MemberSearch(session, localization, time, this.ShowColleagues);
        _client?.RowChanged += this.OnRowChanged;

        _tags.MaxCheckedFilters = ComposerLimits.MaxInboxTags;
        _tags.FilterRefused += this.OnTagRefused;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _room.PropertyChanged += this.OnRoomChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
        this.ShowChoices();
    }

    /// <summary>Raised when the numbers on the tabs may have changed.</summary>
    internal event Action? TotalsChanged;

    /// <summary>Raised when every filter must go and the tab with it.</summary>
    internal event Action? Closed;

    /// <summary>Either, has a phone number, has none.</summary>
    public IReadOnlyList<InboxChoiceViewModel> PhoneChoices { get; }

    /// <summary>Anyone, me, nobody.</summary>
    public IReadOnlyList<InboxChoiceViewModel> ChargeChoices { get; }

    /// <summary>A colleague; its text is the chosen one's name.</summary>
    public InboxChoiceViewModel ColleagueChoice { get; }

    /// <summary>Any time, today, 7 days, 30 days, from a day to a day.</summary>
    public IReadOnlyList<InboxChoiceViewModel> DateChoices { get; }

    /// <summary>The colleague search.</summary>
    public MemberSearch Search { get; }

    /// <summary>The colleagues to choose from.</summary>
    public ObservableRangeList<InboxChoiceViewModel> Colleagues { get; } = [];

    /// <summary>True while the colleague picker is open.</summary>
    [ObservableProperty]
    public partial bool IsPickingColleague { get; private set; }

    /// <summary>Text of the colleague search.</summary>
    [ObservableProperty]
    public partial string ColleagueQuery { get; set; } = string.Empty;

    /// <summary>First day of the chosen range.</summary>
    [ObservableProperty]
    public partial DateTime? FromDate { get; set; }

    /// <summary>Last day of the chosen range.</summary>
    [ObservableProperty]
    public partial DateTime? ToDate { get; set; }

    /// <summary>The word said when one tag too many was tapped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTagNotice))]
    public partial string TagNotice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="TagNotice"/> is shown.</summary>
    public bool HasTagNotice => this.TagNotice.Length > 0;

    /// <summary>True when the two days of a range are asked for.</summary>
    public bool IsRange => _dates == Dates.Range;

    /// <summary>True where the server can filter, so the filter button stands in the line.</summary>
    public bool IsOffered
        => _client is not null && _navigation.IsOmnichannelSection && this.Permissions.CanRead;

    /// <summary>True when the member may filter by a colleague.</summary>
    public bool CanChooseColleague => this.Permissions.CanAssign;

    /// <summary>How many choices of the panel are set.</summary>
    public int ChoiceCount
        => (_phone == InboxPhoneFilter.Any ? 0 : 1)
            + (_charge == Charge.Anyone ? 0 : 1)
            + _tags.CheckedFilterLabelIds.Count
            + (this.HasDates ? 1 : 0);

    /// <summary>True when a choice of the panel is set.</summary>
    public bool HasChoices => this.ChoiceCount > 0;

    /// <summary>The number on the filter button.</summary>
    public string ChoiceCountText => BadgeTextFormatter.FormatUnread(this.ChoiceCount);

    /// <summary>The filter button's name for assistive technology.</summary>
    public string ButtonName
        => this.HasChoices ? _loc.Format("InboxFilterChosenName", this.ChoiceCount) : _loc.Get("InboxFilterButton");

    /// <summary>True when rows are shown though the server gave no answer about them.</summary>
    public bool HasStrip { get; private set; }

    /// <summary>True when the rows come from these filters.</summary>
    internal bool IsActive => this.IsOffered && (_tab() != ConversationFilterKind.All || this.HasChoices);

    /// <summary>True while nothing is known yet about the chosen filters.</summary>
    internal bool IsLoading => !_answered && !this.HasFailed;

    /// <summary>True when the last read got no usable answer.</summary>
    internal bool HasFailed { get; private set; }

    private OmnichannelPermissionSet Permissions => _session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty;

    private bool HasDates => _dates != Dates.Any && (_dates != Dates.Range || this.FromDate is not null || this.ToDate is not null);

    // What the device can tell about a conversation itself; the rest is the server's to say.
    private bool IsDecidable => _phone == InboxPhoneFilter.Any && _tab() != ConversationFilterKind.NotAnswered;

    /// <summary>The number on a tab; empty when there is nothing to count.</summary>
    internal string TabCount(ConversationFilterKind kind)
    {
        int count = kind switch
        {
            ConversationFilterKind.Unread => _totals?.Unread ?? 0,
            ConversationFilterKind.NotAnswered => _totals?.NotAnswered ?? 0,
            ConversationFilterKind.All => 0,
            _ => 0,
        };
        return count > 0 ? BadgeTextFormatter.FormatUnread(count) : string.Empty;
    }

    /// <summary>The conversations of the chosen filters, in order.</summary>
    internal List<ConversationRoomItem> Rows()
    {
        List<ConversationRoomItem> rows = [];
        InboxFilter filter = this.Build();
        HashSet<Guid>? tagRooms = _tags.GetActiveFilterRoomSet();
        if (!_answered)
        {
            // Until the server answers, what the device holds and can decide about.
            if (this.IsDecidable)
            {
                rows.AddRange(_cache.Rooms
                    .Where(r => r.Section == WorkspaceSection.Omnichannel && Matches(r, filter, tagRooms))
                    .OrderByDescending(static r => r.LastActivityAtUtc));
            }
        }
        else
        {
            Guid onScreen = _room.ActiveRoomId;
            foreach (Entry entry in _held)
            {
                ConversationRoomItem? cached = _cache.FindRoom(entry.Room.RoomId);
                bool changedHere = cached is not null && !ReferenceEquals(cached, entry.Cached);
                ConversationRoomItem room = changedHere ? cached! : entry.Room;

                // What the server listed stays; what changed since is checked as far as the device can.
                bool stays = room.RoomId != _kept
                    && (!(changedHere || entry.IsPushed) || Matches(room, filter, entry.IsPushed ? null : tagRooms));
                if (stays || room.RoomId == onScreen)
                {
                    rows.Add(room);
                }
            }
        }

        this.ShowStrip(this.HasFailed && rows.Count > 0);
        return rows;
    }

    /// <summary>A conversation of the rows, also one the conversation list does not hold.</summary>
    internal ConversationRoomItem? Find(Guid roomId) => _held.Find(e => e.Room.RoomId == roomId)?.Room;

    /// <summary>The tab changed: the rows are another wish.</summary>
    internal void OnTabChanged()
    {
        if (!_resetting)
        {
            this.StartOver();
        }
    }

    /// <summary>The tags chosen in the panel, or the tags there are, may have changed.</summary>
    internal void OnTagsChanged()
    {
        if (_resetting || _tagIds.SetEquals(_tags.CheckedFilterLabelIds))
        {
            return;
        }

        _tagIds = [.. _tags.CheckedFilterLabelIds];
        this.TagNotice = string.Empty;
        this.OnChoiceChanged();
    }

    /// <summary>The server pushed a conversation.</summary>
    internal void OnConversationPushed(ConversationRoomItem room)
    {
        this.AskTotals();
        if (!this.IsActive)
        {
            return;
        }

        if (_reading)
        {
            _pushedSince[room.RoomId] = room;
        }

        this.Apply(room);
        if (!this.IsDecidable)
        {
            this.AskReread();
        }
    }

    // A marker of a row the conversation list does not hold: the row changes as a pushed one does.
    private void OnRowChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            this.OnConversationPushed(room);
            _rowsChanged();
        });

    /// <summary>The server no longer shows the member this conversation.</summary>
    internal void OnConversationGone(Guid roomId)
    {
        this.AskTotals();
        if (_reading)
        {
            _ = _pushedSince.Remove(roomId);
            _ = _goneSince.Add(roomId);
        }

        _ = _held.RemoveAll(e => e.Room.RoomId == roomId);
    }

    /// <summary>The connection is back: what is shown may be old.</summary>
    internal void OnReconnected()
    {
        this.AskTotals();
        this.AskReread();
    }

    /// <summary>The granted rights changed, or customer conversations are withheld or back.</summary>
    internal void OnPermissionsChanged()
    {
        if (!this.Permissions.CanRead)
        {
            this.Close();
        }
        else
        {
            if (!this.CanChooseColleague && (_charge == Charge.Colleague || this.IsPickingColleague))
            {
                this.StopPicking();
                if (_charge == Charge.Colleague)
                {
                    _charge = Charge.Anyone;
                    this.OnChoiceChanged();
                }
            }

            this.AskTotals();
        }

        this.OnPropertyChanged(nameof(this.IsOffered));
        this.OnPropertyChanged(nameof(this.CanChooseColleague));
    }

    /// <summary>Takes every filter and every row away.</summary>
    internal void Close()
    {
        this.ResetChoices();
        _totals = null;
        _totalsGeneration++;
        _totalsStale = true;
        this.StopTotalsTimer();
        this.Closed?.Invoke();
        this.StartOver();
        this.TotalsChanged?.Invoke();
    }

    /// <summary>The panel closed: a picker left open in it closes with it.</summary>
    public void ClosePanel()
    {
        this.StopPicking();
        this.TagNotice = string.Empty;
    }

    /// <summary>Takes away every choice of the panel; the tab stays.</summary>
    [RelayCommand]
    private void Clear()
    {
        if (!this.HasChoices && _dates == Dates.Any)
        {
            return;
        }

        this.ResetChoices();
        this.OnChoiceChanged();
    }

    /// <summary>Asks again for what got no answer.</summary>
    [RelayCommand]
    private Task RetryAsync()
        => !this.IsActive || !this.HasFailed || _reading
            ? Task.CompletedTask
            : this.ReadAsync(_failedAfter, _held.Count);

    /// <summary>Reads the next page; nothing happens while a read is on its way, after a failure or at the end.</summary>
    [RelayCommand]
    private Task LoadMoreAsync()
        => !this.IsActive || _reading || this.HasFailed || _next is null
            ? Task.CompletedTask
            : this.ReadAsync(_next, wanted: 0);

    /// <inheritdoc />
    public void Dispose()
    {
        _generation++;
        _totalsGeneration++;
        this.StopRereadTimer();
        this.StopTotalsTimer();
        this.Search.Close();
        _client?.RowChanged -= this.OnRowChanged;

        _tags.FilterRefused -= this.OnTagRefused;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _room.PropertyChanged -= this.OnRoomChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
    }

    private static bool Matches(ConversationRoomItem room, InboxFilter filter, HashSet<Guid>? tagRooms)
        => (!filter.Unread || room.UnreadCount > 0 || room.IsMarkedUnread)
            && (filter.AssigneeMemberId == Guid.Empty || room.AssigneeMemberIds.Contains(filter.AssigneeMemberId))
            && (!filter.Unassigned || room.AssigneeMemberIds.Count == 0)
            && (filter.TagIds.Count == 0 || room.ChannelTagIds.Any(filter.TagIds.Contains) || (tagRooms?.Contains(room.RoomId) ?? false))
            && (filter.FromUnixMs == 0 || room.LastActivityAtUtc.ToUnixTimeMilliseconds() >= filter.FromUnixMs)
            && (filter.ToUnixMs == 0 || room.LastActivityAtUtc.ToUnixTimeMilliseconds() < filter.ToUnixMs);

    private InboxFilter Build()
    {
        (long from, long to) = this.Bounds();
        ConversationFilterKind tab = _tab();
        return new InboxFilter
        {
            NotAnswered = tab == ConversationFilterKind.NotAnswered,
            Unread = tab == ConversationFilterKind.Unread,
            Phone = _phone,
            AssigneeMemberId = _charge switch
            {
                Charge.Me => _session.Account.MemberId,
                Charge.Colleague => _colleagueId,
                Charge.Anyone or Charge.Nobody => Guid.Empty,
                _ => Guid.Empty,
            },
            Unassigned = _charge == Charge.Nobody,
            TagIds = [.. _tags.CheckedFilterLabelIds],
            FromUnixMs = from,
            ToUnixMs = to,
        };
    }

    // Whole days of the device's calendar: from the midnight that begins the first to the one after the last.
    private (long From, long To) Bounds()
    {
        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime today = LocalDays.Of(_time.GetUtcNow(), zone);
        (DateTime? first, DateTime? last) = _dates switch
        {
            Dates.Any => (null, null),
            Dates.Today => (today, today),
            Dates.Week => (today.AddDays(-6), today),
            Dates.Month => (today.AddDays(-29), today),
            Dates.Range => this.FromDate > this.ToDate ? (this.ToDate, this.FromDate) : (this.FromDate, this.ToDate),
            _ => (null, null),
        };
        return (
            first is { } from ? LocalDays.Start(from, zone).ToUnixTimeMilliseconds() : 0,
            last is { } to ? LocalDays.Start(to.Date.AddDays(1), zone).ToUnixTimeMilliseconds() : 0);
    }

    private void ChoosePhone(InboxPhoneFilter phone)
    {
        if (_phone != phone)
        {
            _phone = phone;
            this.OnChoiceChanged();
        }
    }

    private void ChooseCharge(Charge charge)
    {
        this.StopPicking();
        if (_charge != charge)
        {
            _charge = charge;
            this.OnChoiceChanged();
        }
    }

    private void ChooseColleague(Guid memberId, string name)
    {
        this.StopPicking();
        if (this.CanChooseColleague && (_charge != Charge.Colleague || _colleagueId != memberId))
        {
            _charge = Charge.Colleague;
            _colleagueId = memberId;
            _colleagueName = name;
            this.OnChoiceChanged();
        }
    }

    private void ChooseDates(Dates dates)
    {
        if (_dates != dates)
        {
            _dates = dates;
            this.OnPropertyChanged(nameof(this.IsRange));
            this.OnChoiceChanged();
        }
    }

    partial void OnFromDateChanged(DateTime? value) => this.OnDayChanged();

    partial void OnToDateChanged(DateTime? value) => this.OnDayChanged();

    private void OnDayChanged()
    {
        if (!_resetting && _dates == Dates.Range)
        {
            this.OnChoiceChanged();
        }
    }

    partial void OnColleagueQueryChanged(string value) => this.Search.SetQuery(value);

    private Task OpenColleaguesAsync()
    {
        if (!this.CanChooseColleague)
        {
            return Task.CompletedTask;
        }

        this.ColleagueQuery = string.Empty;
        this.IsPickingColleague = true;
        return this.Search.OpenAsync();
    }

    private void StopPicking()
    {
        this.IsPickingColleague = false;
        this.Search.Close();
    }

    private void ShowColleagues()
    {
        List<InboxChoiceViewModel> choices = [];
        foreach (ConversationMemberItem member in this.Search.Results)
        {
            if (member.MemberId == _session.Account.MemberId)
            {
                continue;
            }

            (Guid id, string name) = (member.MemberId, member.DisplayName);
            choices.Add(new InboxChoiceViewModel(() => this.ChooseColleague(id, name))
            {
                Text = name,
                IsSelected = _charge == Charge.Colleague && _colleagueId == id,
            });
        }

        this.Colleagues.ReplaceAll(choices);
    }

    private void ResetChoices()
    {
        _resetting = true;
        _phone = InboxPhoneFilter.Any;
        _charge = Charge.Anyone;
        _colleagueId = Guid.Empty;
        _colleagueName = string.Empty;
        _dates = Dates.Any;
        this.FromDate = null;
        this.ToDate = null;
        this.StopPicking();
        this.TagNotice = string.Empty;
        _tags.ClearFiltersCommand.Execute(null);
        _tagIds = [];
        _resetting = false;
        this.OnPropertyChanged(nameof(this.IsRange));
        this.ShowChoices();
    }

    private void OnChoiceChanged()
    {
        this.ShowChoices();
        this.StartOver();
    }

    private void ShowChoices()
    {
        Show(this.PhoneChoices, (int)_phone, "InboxPhoneAny", "InboxPhoneWith", "InboxPhoneWithout");
        Show(this.ChargeChoices, (int)_charge, "InboxChargeAnyone", "InboxChargeMe", "InboxChargeNobody");
        Show(this.DateChoices, (int)_dates, "InboxDatesAny", "InboxDatesToday", "InboxDatesWeek", "InboxDatesMonth", "InboxDatesRange");
        if (_totals is { } totals)
        {
            this.ChargeChoices[(int)Charge.Nobody].Text =
                _loc.Format("InboxChargeNobodyCount", BadgeTextFormatter.FormatUnread(totals.Unassigned) is { Length: > 0 } some ? some : "0");
        }

        this.ColleagueChoice.Text = _charge == Charge.Colleague ? _colleagueName : _loc.Get("InboxChargeColleague");
        this.ColleagueChoice.IsSelected = _charge == Charge.Colleague;
        this.OnPropertyChanged(nameof(this.ChoiceCount));
        this.OnPropertyChanged(nameof(this.ChoiceCountText));
        this.OnPropertyChanged(nameof(this.HasChoices));
        this.OnPropertyChanged(nameof(this.ButtonName));

        void Show(IReadOnlyList<InboxChoiceViewModel> choices, int selected, params string[] keys)
        {
            for (int i = 0; i < choices.Count; i++)
            {
                choices[i].Text = _loc.Get(keys[i]);
                choices[i].IsSelected = i == selected;
            }
        }
    }

    // Another wish: what was read and what is under way belong to the last one.
    private void StartOver()
    {
        _generation++;
        _held = [];
        _next = null;
        _pages = 0;
        _kept = Guid.Empty;
        _answered = false;
        _reading = false;
        _rereadWanted = false;
        _failedAfter = null;
        this.HasFailed = false;
        this.StopRereadTimer();
        if (this.IsActive)
        {
            _ = this.ReadAsync(after: null, wanted: 0);
        }

        _rowsChanged();
    }

    // With <paramref name="after"/> the next page; without it the rows from the top, at least as many as wanted.
    private async Task ReadAsync(InboxKey? after, int wanted)
    {
        IInboxClient client = _client!;
        int generation = _generation;
        _reading = true;
        _readAt = _time.GetUtcNow();
        _rereadWanted = false;
        _pushedSince.Clear();
        _goneSince.Clear();
        if (this.HasFailed)
        {
            this.HasFailed = false;
            _failedAfter = null;
            _rowsChanged();
        }

        InboxFilter filter = this.Build();
        List<ConversationRoomItem> read = [];
        InboxKey? key = after;
        InboxPage page;
        int pages = 0;
        do
        {
            InboxKey? from = key;
            page = await SessionCallGuard
                .RunAsync(() => client.LoadAsync(filter, from), new InboxPage(OpStatus.Unavailable, [], null))
                .ConfigureAwait(true);
            if (generation != _generation)
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                break;
            }

            pages++;
            read.AddRange(page.Conversations);
            key = page.Next;
        }
        while (after is null && read.Count < wanted && key is not null);

        _reading = false;
        if (page.Status is OpStatus.Forbidden or OpStatus.Unauthorized)
        {
            this.Close();
            return;
        }

        if (page.Status != OpStatus.Ok)
        {
            this.HasFailed = true;
            _failedAfter = after;
        }
        else
        {
            _next = key;
            _pages = after is null ? pages : _pages + pages;
            this.Land(read, after);
        }

        if (_rereadWanted)
        {
            this.AskReread();
        }

        _rowsChanged();
    }

    private void Land(List<ConversationRoomItem> read, InboxKey? after)
    {
        List<Entry> landed = after is null ? [] : _held;

        // A later page lists the row that was only kept for being on screen: it takes its own place.
        if (after is not null && read.Exists(r => r.RoomId == _kept))
        {
            _ = landed.RemoveAll(e => e.Room.RoomId == _kept);
            _kept = Guid.Empty;
        }

        HashSet<Guid> held = [.. landed.Select(static e => e.Room.RoomId)];
        foreach (ConversationRoomItem room in read)
        {
            if (!_goneSince.Contains(room.RoomId) && held.Add(room.RoomId))
            {
                landed.Add(new Entry(room, _cache.FindRoom(room.RoomId), IsPushed: false));
            }
        }

        if (after is null)
        {
            int onScreen = _held.FindIndex(e => e.Room.RoomId == _room.ActiveRoomId);
            _kept = Guid.Empty;
            if (onScreen >= 0 && held.Add(_room.ActiveRoomId))
            {
                _kept = _room.ActiveRoomId;
                landed.Insert(Math.Min(onScreen, landed.Count), _held[onScreen]);
            }
        }

        _held = landed;

        // The pushes that arrived meanwhile are newer than the answer.
        _answered = true;
        foreach (ConversationRoomItem pushed in _pushedSince.Values)
        {
            this.Apply(pushed);
        }
    }

    // Puts a pushed conversation where the device can tell it belongs.
    private void Apply(ConversationRoomItem room)
    {
        if (!_answered)
        {
            return;
        }

        bool newestFirst = _tab() != ConversationFilterKind.NotAnswered;
        int index = _held.FindIndex(e => e.Room.RoomId == room.RoomId);
        Entry entry = new(room, _cache.FindRoom(room.RoomId), IsPushed: true);
        if (index >= 0)
        {
            bool rose = room.LastActivityAtUtc > _held[index].Room.LastActivityAtUtc;
            if (rose && newestFirst)
            {
                _held.RemoveAt(index);
                this.Insert(entry);
            }
            else
            {
                _held[index] = entry;
            }
        }
        else if (this.IsDecidable
            && Matches(room, this.Build(), tagRooms: null)
            && (_next is null || (_held.Count > 0 && room.LastActivityAtUtc >= _held[^1].Room.LastActivityAtUtc)))
        {
            // Below the last row read it belongs to a page not read yet.
            this.Insert(entry);
        }
    }

    private void Insert(Entry entry)
    {
        int at = _held.FindIndex(e => e.Room.LastActivityAtUtc < entry.Room.LastActivityAtUtc);
        _held.Insert(at < 0 ? _held.Count : at, entry);
    }

    private void AskReread()
    {
        if (!this.IsActive || _rereadTimer is not null)
        {
            return;
        }

        if (_reading)
        {
            _rereadWanted = true;
            return;
        }

        // A reread asks every page shown again, so the gap grows with them.
        TimeSpan wait = _readAt + (s_rereadGap * Math.Max(1, _pages)) - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadAsync(after: null, _held.Count);
            return;
        }

        _rereadTimer = new CancellationTokenSource();
        _ = this.AfterAsync(wait, _rereadTimer.Token, () =>
        {
            this.StopRereadTimer();
            this.AskReread();
        });
    }

    private void AskTotals()
    {
        if (_client is null || !this.Permissions.CanRead)
        {
            return;
        }

        if (!_navigation.IsOmnichannelSection || !_navigation.IsInView)
        {
            _totalsStale = true;
            return;
        }

        if (_totalsTimer is not null)
        {
            return;
        }

        TimeSpan wait = _totalsAt + s_totalsGap - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadTotalsAsync();
            return;
        }

        _totalsTimer = new CancellationTokenSource();
        _ = this.AfterAsync(wait, _totalsTimer.Token, () =>
        {
            this.StopTotalsTimer();
            this.AskTotals();
        });
    }

    private async Task ReadTotalsAsync()
    {
        IInboxClient client = _client!;
        int generation = ++_totalsGeneration;
        _totalsAt = _time.GetUtcNow();
        _totalsStale = false;
        InboxTotals totals = await SessionCallGuard
            .RunAsync(() => client.LoadTotalsAsync(), new InboxTotals(OpStatus.Unavailable, 0, 0, 0))
            .ConfigureAwait(true);

        // Without an answer the numbers read before stay.
        if (generation == _totalsGeneration && totals.Status == OpStatus.Ok)
        {
            _totals = totals;
            this.ShowChoices();
            this.TotalsChanged?.Invoke();
        }
    }

    private async Task AfterAsync(TimeSpan wait, CancellationToken token, Action then)
    {
        try
        {
            await Task.Delay(wait, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!token.IsCancellationRequested)
            {
                then();
            }
        });
    }

    private void StopRereadTimer()
    {
        _rereadTimer?.Cancel();
        _rereadTimer?.Dispose();
        _rereadTimer = null;
    }

    private void StopTotalsTimer()
    {
        _totalsTimer?.Cancel();
        _totalsTimer?.Dispose();
        _totalsTimer = null;
    }

    private void ShowStrip(bool shown)
    {
        if (this.HasStrip != shown)
        {
            this.HasStrip = shown;
            this.OnPropertyChanged(nameof(this.HasStrip));
        }
    }

    private void OnTagRefused() => this.TagNotice = _loc.Format("InboxTagLimit", ComposerLimits.MaxInboxTags);

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            if (_navigation.IsOmnichannelSection)
            {
                if (_totalsStale)
                {
                    this.AskTotals();
                }
            }
            else
            {
                // Leaving the section clears the filters and what was read for them.
                this.ResetChoices();
                _totalsStale = true;
                this.StopTotalsTimer();
                this.StartOver();
            }

            this.OnPropertyChanged(nameof(this.IsOffered));
        }
        else if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsInView) && _navigation.IsInView && _totalsStale)
        {
            this.AskTotals();
        }
    }

    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A row kept only for being on screen leaves when another conversation is opened.
        if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId) && this.IsActive)
        {
            _rowsChanged();
        }
    }

    private void OnLocaleChanged() => this.ShowChoices();

    private enum Charge
    {
        Anyone,
        Me,
        Nobody,
        Colleague,
    }

    private enum Dates
    {
        Any,
        Today,
        Week,
        Month,
        Range,
    }

    // The cache instance of when the row was set tells a later change on this device apart.
    private sealed record Entry(ConversationRoomItem Room, ConversationRoomItem? Cached, bool IsPushed);
}
