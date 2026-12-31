// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The book of all customers, the third view of the customers section. It reads only while that view is on screen. Every
/// read belongs to one question; an answer to an older one is dropped, and what was pushed while a read was under way
/// wins over what the read answers. Nothing of the book is stored on the device, and the lock and a lost right empty it.
/// </summary>
public sealed partial class CustomerBookViewModel : ObservableObject, IDisposable
{
    /// <summary>Longest search text.</summary>
    public const int MaxSearchLength = 100;

    private const string PhoneMask = "•••";

    private static readonly TimeSpan s_typingPause = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan s_rereadGap = TimeSpan.FromSeconds(2);

    private readonly IWorkspaceSession _session;
    private readonly ICustomerBook? _book;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly CustomerStageCatalog _stages;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly CustomerListViewModel _list;
    private readonly Func<Guid, ConversationRoomItem?> _room;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Dictionary<Guid, CustomerBookRowViewModel> _byContact = [];

    // What was pushed about a customer, numbered, so that an older read cannot put it back.
    private readonly Dictionary<Guid, Pushed> _pushed = [];
    private readonly Dictionary<Guid, string> _names = [];
    private Dictionary<Guid, string> _tagNames = [];

    // Members whose name is asked and not yet answered.
    private readonly HashSet<Guid> _asking = [];
    private int _namesGeneration;

    // The pages that hold a customer something was pushed about, to be read again.
    private readonly HashSet<Guid> _dirty = [];

    private CustomerBookKey? _next;
    private long _pushSequence;
    private int _generation;
    private int _total;
    private bool _totalIsMore;
    private bool _loaded;
    private bool _reading;
    private bool _loadingMore;
    private bool _typing;
    private bool _open;
    private bool _locked;
    private bool _withheld;

    // Whether the member saw every customer when the rows were read; a change makes them another member's answer.
    private bool _seesAll;
    private int _rights;

    // A row was taken out because it moved out of the pages that were read again.
    private bool _stale;
    private bool _disposed;
    private OpStatus? _failure;
    private CancellationTokenSource? _typingTimer;
    private CancellationTokenSource? _rereadTimer;
    private DateTimeOffset _rereadAt = DateTimeOffset.MinValue;

    // Longer after a read of more pages, so that the requests of a time stay as few.
    private TimeSpan _rereadWait = s_rereadGap;

    internal CustomerBookViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        CustomerStageCatalog stages,
        Func<OmnichannelPermissionSet> permissions,
        CustomerListViewModel list,
        Func<Guid, ConversationRoomItem?> room,
        Action<Guid, Action<byte[]>> requestAvatar)
    {
        _session = session;
        _book = session.CustomerBook;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _navigation = navigation;
        _stages = stages;
        _permissions = permissions;
        _seesAll = permissions().CanAssign;
        _list = list;
        _room = room;
        _requestAvatar = requestAvatar;
        this.Add = new CustomerAddViewModel(_book, localization, time, this.OpenNewAsync);
        this.Search = new MemberSearch(_session, _loc, _time, this.ShowColleagues);
        this.ShowFilterChoices();
        this.Screen = new(time, dispatcher.Post);
        this.Screen.Changed += this.ShowState;
        _list.PropertyChanged += this.OnListChanged;
        _list.Record.PropertyChanged += this.OnRecordChanged;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _stages.Changed += this.OnCatalogChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>The "add a customer" form.</summary>
    public CustomerAddViewModel Add { get; }

    /// <summary>The customers, in the server's order.</summary>
    public ObservableRangeList<CustomerBookRowViewModel> Rows => this.Screen.Items;

    /// <summary>The customers on screen, and those of the question that is asked.</summary>
    public CustomerRowsScreen<CustomerBookRowViewModel> Screen { get; }

    /// <summary>What is typed into the search.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>How many were found.</summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = string.Empty;

    /// <summary>True while a placeholder stands on screen where rows will.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>True when the organization has no customer at all.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>True when the search and the filters leave nothing.</summary>
    [ObservableProperty]
    public partial bool IsNothingFound { get; private set; }

    /// <summary>True when the server refused.</summary>
    [ObservableProperty]
    public partial bool IsRefused { get; private set; }

    /// <summary>True when the last read got no answer; the rows of before stay.</summary>
    [ObservableProperty]
    public partial bool IsOffline { get; private set; }

    /// <summary>True when the member may read, so that the view is there.</summary>
    public bool IsAvailable => _book is not null && _permissions().CanRead;

    /// <summary>True when the member may add a customer.</summary>
    public bool CanAdd => this.IsAvailable && _permissions().CanHandle;

    /// <summary>Name of the search box.</summary>
    public string SearchName => _loc.Get("BookSearchName");

    /// <summary>Hint inside the search box.</summary>
    public string SearchHint => _loc.Get("BookSearchPlaceholder");

    /// <summary>Text of the add button.</summary>
    public string AddText => _loc.Get("BookAdd");

    /// <summary>Text while loading.</summary>
    public string LoadingText => _loc.Get("BookLoading");

    /// <summary>Text with no customer at all.</summary>
    public string EmptyText => _loc.Get("BookEmpty");

    /// <summary>Text when nothing matches.</summary>
    public string NothingText => _loc.Get("BookNothing");

    /// <summary>Text when the server refused.</summary>
    public string RefusedText => _loc.Get("BookRefused");

    /// <summary>Text without an answer.</summary>
    public string OfflineText => _loc.Get("BookOffline");

    /// <summary>Name of the table for a screen reader.</summary>
    public string TableName => _loc.Get("CustomerViewBook");

    /// <summary>Column heads.</summary>
    public string CustomerHead => _loc.Get("BookColumnCustomer");

    /// <summary>Head of the phone column.</summary>
    public string PhoneHead => _loc.Get("BookColumnPhone");

    /// <summary>Head of the step column.</summary>
    public string StepHead => _loc.Get("BookColumnStep");

    /// <summary>Head of the tag column.</summary>
    public string TagsHead => _loc.Get("BookColumnTags");

    /// <summary>Head of the person column.</summary>
    public string PersonHead => _loc.Get("BookColumnPerson");

    /// <summary>Head of the times-bought column.</summary>
    public string BoughtHead => _loc.Get("BookColumnBought");

    /// <summary>Head of the last-purchase column.</summary>
    public string LastPurchaseHead => _loc.Get("BookColumnLastPurchase");

    /// <summary>Head of the last-message column.</summary>
    public string LastMessageHead => _loc.Get("BookColumnLastMessage");

    private bool IsWanted
        => !_disposed && !_locked && !_withheld && this.IsAvailable && _navigation.IsCrmSection && _list.IsBook;

    /// <summary>The lock empties the book; unlocking reads it again.</summary>
    internal void SetLocked(bool locked)
    {
        _list.SetLocked(locked);
        if (_locked == locked)
        {
            return;
        }

        _locked = locked;
        if (locked)
        {
            this.Forget();
        }

        this.Follow();
    }

    internal void OnPermissionsChanged()
    {
        if (!this.IsAvailable)
        {
            this.Forget();
        }
        else if (!_permissions().CanHandle)
        {
            this.Add.Close();
        }

        this.OnPropertyChanged(nameof(this.IsAvailable));
        this.OnPropertyChanged(nameof(this.CanAdd));
        this.Follow();
        this.OnFilterRightsChanged();
        this.OnAssignRightChanged();
    }

    // Without the right to hand out, the server shows a member only their own customers. What was read before goes,
    // whether or not the view is on screen.
    private void OnAssignRightChanged()
    {
        bool all = _permissions().CanAssign;
        if (all == _seesAll)
        {
            return;
        }

        _seesAll = all;
        _rights++;
        if (!all)
        {
            this.Add.Close();
            _ = this.CloseRecordNotSeenAsync();
        }

        // Rows of everybody are not the member's to look at once the right is gone.
        this.StartOver(keep: false);
    }

    // The server says whether the customer of the open record is still the member's to see; without its word it closes.
    private async Task CloseRecordNotSeenAsync()
    {
        Guid contact = _list.Record.ContactId;
        if (contact == Guid.Empty || _book is null)
        {
            return;
        }

        CustomerDetailsAnswer answer = await SaveCall
            .RunAsync(() => _book.LoadDetailsAsync(contact), new CustomerDetailsAnswer(OpStatus.Unavailable, null))
            .ConfigureAwait(true);

        // A group has no details, and the server says so only to who may see it.
        if (_list.Record.ContactId == contact && !_permissions().CanAssign && answer.Status is not (OpStatus.Ok or OpStatus.Invalid))
        {
            _list.Record.Close();
        }
    }

    /// <summary>The connection came back: pushes may have been missed.</summary>
    internal void Reload()
    {
        if (_open)
        {
            _ = this.RefreshAsync(asMany: true);
            _ = this.LoadTagsAsync();
        }
    }

    /// <summary>The connection went: the rows stay, and the view says why they may be old.</summary>
    internal void ShowDisconnected()
    {
        if (_open)
        {
            // What is under way will not answer for this connection.
            _generation++;
            _reading = false;
            _loadingMore = false;
            _failure = OpStatus.Unavailable;
            this.Screen.Stop();
            this.ShowState();
        }
    }

    internal void OnAccessChanged(bool withheld)
    {
        _withheld = withheld;
        if (withheld)
        {
            this.Forget();
            _failure = OpStatus.Forbidden;
            this.ShowState();
        }
        else if (_open)
        {
            this.StartOver(keep: true);
        }
        else
        {
            _failure = null;
            this.ShowState();
            this.Follow();
        }
    }

    internal void OnConversationGone(Guid conversationId)
    {
        this.Screen.RemoveOld(r => r.Data.ConversationId == conversationId);
        foreach (CustomerBookRowViewModel row in this.Rows.Where(r => r.Data.ConversationId == conversationId).ToArray())
        {
            this.Remove(row);
        }

        this.ShowState();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _list.PropertyChanged -= this.OnListChanged;
        _list.Record.PropertyChanged -= this.OnRecordChanged;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _stages.Changed -= this.OnCatalogChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Forget();
        _disposed = true;
        this.DisposeFilters();
    }

    [RelayCommand]
    private Task RetryAsync() => _open ? this.RefreshAsync(asMany: true) : Task.CompletedTask;

    [RelayCommand]
    private void OpenAdd()
    {
        if (this.CanAdd)
        {
            this.Add.Open();
        }
    }

    [RelayCommand]
    private void Open(CustomerBookRowViewModel? row)
    {
        if (row is { IsOld: false })
        {
            _list.Record.Open(
                row.ContactId,
                row.Data.ConversationId,
                row.Name,
                new(row.Initials, row.ColorIndex, row.AvatarBytes, row.ChannelBadgeText, row.StepName, row.StepColorArgb, row.HasStep));
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadMoreAsync()
    {
        // After a failure only a retry asks again, or every layout pass would.
        if (!_open || _typing || _reading || _loadingMore || _next is null || _failure is not null)
        {
            return;
        }

        _loadingMore = true;
        int generation = _generation;
        long since = _pushSequence;
        CustomerBookKey after = _next;
        CustomerBookPage page = await this.ReadAsync(after).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        _loadingMore = false;
        if (page.Status != OpStatus.Ok)
        {
            _failure = page.Status;
            this.ShowState();
            return;
        }

        _next = page.Next;
        List<CustomerBookRowViewModel> added = [];
        foreach (CustomerBookRow data in page.Customers)
        {
            // A customer that moved between two reads may come twice.
            if (!_byContact.ContainsKey(data.ContactId))
            {
                added.Add(this.Take(data, after, since));
            }
        }

        this.Rows.SynchronizeTo([.. this.Rows, .. added]);
        this.AskNames();
        this.ShowState();
    }

    // The holder of a number: its row says which conversation and which name, when the server lists it for the number.
    private async Task OpenNewAsync(Guid contactId, string name, string phone)
    {
        if (contactId == Guid.Empty)
        {
            if (_open)
            {
                this.StartOver(keep: true);
            }

            return;
        }

        Guid conversation = Guid.Empty;
        if (phone.Length > 0 && _book is not null)
        {
            int rights = _rights;
            string searched = CustomerInputRules.SearchedPhone(phone);
            CustomerBookPage found = await SaveCall
                .RunAsync(
                    () => _book.LoadPageAsync(new CustomerBookRequest { Text = searched }, null),
                    new CustomerBookPage(OpStatus.Unavailable, [], null))
                .ConfigureAwait(true);
            if (!this.IsWanted || rights != _rights)
            {
                return;
            }

            if (found.Customers.FirstOrDefault(c => c.ContactId == contactId) is { } held)
            {
                (conversation, name) = (held.ConversationId, held.Name);
            }
        }

        _list.Record.Open(contactId, conversation, name);
        if (_open)
        {
            this.StartOver(keep: true);
        }
    }

    private void Follow()
    {
        if (this.IsWanted == _open)
        {
            return;
        }

        if (this.IsWanted)
        {
            this.OpenView();
        }
        else
        {
            this.CloseView();
        }
    }

    // The rows of before are read again, as many as there were, so that the place in them is kept.
    private void OpenView()
    {
        _open = true;
        ICustomerCareClient? care = _session.CustomerCareClient;
        if (care is not null)
        {
            _subscriptions.Add(care.SubscribeDealChanged(deal => _dispatcher.Post(() => this.OnDealPush(deal))));
        }

        _subscriptions.Add(_book!.SubscribeContactChanged((id, name, phone) => _dispatcher.Post(() => this.OnContactPush(id, name, phone))));
        _session.OmnichannelConversationChanged += this.OnConversationPushedOffThread;
        _session.OmnichannelLabelsChanged += this.OnLabelsOffThread;
        _stages.EnsureLoaded();
        this.ShowFilterChoices();
        _ = this.LoadTagsAsync();
        _ = this.RefreshAsync(asMany: true);
    }

    private void CloseView()
    {
        _open = false;
        _generation++;
        _reading = false;
        _loadingMore = false;
        this.Screen.Stop();
        this.DropPendingNames();
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
        _session.OmnichannelConversationChanged -= this.OnConversationPushedOffThread;
        _session.OmnichannelLabelsChanged -= this.OnLabelsOffThread;
        this.StopTyping();
        this.StopRereadTimer();
        _pushed.Clear();
        _dirty.Clear();
        this.CloseFilterPickers();
        this.Add.Close();
    }

    // Everything of the book goes: rows, what was typed and chosen, the form.
    private void Forget()
    {
        if (_open)
        {
            this.CloseView();
        }

        _generation++;
        this.Clear();
        this.ResetQuestion();
        _namesGeneration++;
        _asking.Clear();
        _names.Clear();
        _tagNames = [];
        this.ShowState();
    }

    private void Clear(bool keep = false)
    {
        if (keep)
        {
            foreach (CustomerBookRowViewModel row in this.Rows)
            {
                row.IsOld = true;
            }

            this.Screen.Age();
        }
        else
        {
            this.Screen.Drop();
        }

        _byContact.Clear();
        _pushed.Clear();
        _dirty.Clear();
        _next = null;
        _total = 0;
        _totalIsMore = false;
        _loaded = false;
        _failure = null;
        _reading = false;
        _loadingMore = false;
        _stale = false;
    }

    // Another question: the rows of the old one leave the state at once, and their answers never land. With keep they
    // stay on screen, only to be looked at, until the answer or the placeholder takes their place.
    private void StartOver(bool keep)
    {
        this.StopTyping();
        _generation++;
        this.DropPendingNames();
        this.Clear(keep && _open);
        this.ShowState();
        if (_open)
        {
            _ = this.RefreshAsync(asMany: false);
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_open)
        {
            return;
        }

        // What is under way asked about another text, and so did the rows: from the first letter on they are only to
        // be looked at.
        _generation++;
        if (this.Rows.Count > 0)
        {
            this.DropPendingNames();
            this.Clear(keep: true);
        }

        _reading = false;
        _loadingMore = false;
        this.StopTyping();
        _typing = true;
        _typingTimer = new CancellationTokenSource();
        _ = this.AskAfterPauseAsync(_typingTimer.Token);
        this.ShowState();
    }

    private async Task AskAfterPauseAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(s_typingPause, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!token.IsCancellationRequested)
            {
                this.StartOver(keep: true);
            }
        });
    }

    private void StopTyping()
    {
        _typing = false;
        _typingTimer?.Cancel();
        _typingTimer?.Dispose();
        _typingTimer = null;
    }

    private Task<CustomerBookPage> ReadAsync(CustomerBookKey? after)
    {
        CustomerBookRequest request = this.BuildRequest();
        return SaveCall.RunAsync(
            () => _book!.LoadPageAsync(request, after),
            new CustomerBookPage(OpStatus.Unavailable, [], null));
    }

    // Reads from the start; with asMany, as many pages as hold the rows of now, which change in place.
    private async Task RefreshAsync(bool asMany)
    {
        int generation = ++_generation;
        long since = _pushSequence;
        int atLeast = asMany ? this.Rows.Count : 0;
        _reading = true;
        _loadingMore = false;
        if (!_loaded)
        {
            this.Screen.Begin();
        }

        this.ShowState();

        CustomerBookPage page = await this.ReadAsync(null).ConfigureAwait(true);
        (int total, bool more) = (page.Total, page.TotalIsMore);
        List<(CustomerBookRow Data, CustomerBookKey? Page)> read = [.. page.Customers.Select(c => (c, (CustomerBookKey?)null))];
        while (generation == _generation && page is { Status: OpStatus.Ok, Next: { } next } && read.Count < atLeast)
        {
            page = await this.ReadAsync(next).ConfigureAwait(true);
            read.AddRange(page.Customers.Select(c => (c, (CustomerBookKey?)next)));
        }

        if (generation != _generation)
        {
            return;
        }

        _reading = false;
        if (page.Status != OpStatus.Ok)
        {
            _failure = page.Status;
            this.Screen.Stop();
            this.ShowState();
            return;
        }

        _failure = null;
        _loaded = true;
        _stale = false;
        _next = page.Next;
        _total = total;
        _totalIsMore = more;
        List<CustomerBookRowViewModel> rows = [];
        HashSet<Guid> seen = [];
        foreach ((CustomerBookRow data, CustomerBookKey? after) in read)
        {
            if (seen.Add(data.ContactId))
            {
                rows.Add(this.Take(data, after, since));
            }
        }

        foreach (Guid gone in _byContact.Keys.Where(id => !seen.Contains(id)).ToArray())
        {
            _ = _byContact.Remove(gone);
        }

        this.Rows.SynchronizeTo(rows);
        this.Screen.End();
        this.AskNames();
        this.ShowState();
    }

    // The row of a listed customer, the same object as before, with what was pushed since the read was sent.
    private CustomerBookRowViewModel Take(CustomerBookRow data, CustomerBookKey? page, long since)
    {
        if (_byContact.TryGetValue(data.ContactId, out CustomerBookRowViewModel? row))
        {
            row.Page = page;
        }
        else
        {
            row = new CustomerBookRowViewModel(data, page);
            _byContact[row.ContactId] = row;
        }

        if (_pushed.TryGetValue(data.ContactId, out Pushed? pushed))
        {
            data = pushed.Over(data, since);
        }

        row.Data = data;
        row.IsRecordOpen = row.ContactId == _list.Record.ContactId;
        this.Show(row);
        if (_room(data.ConversationId) is { AvatarObjectId: var picture } && picture != Guid.Empty)
        {
            CustomerBookRowViewModel shown = row;
            _requestAvatar(picture, bytes => shown.AvatarBytes = bytes);
        }

        return row;
    }

    private void Remove(CustomerBookRowViewModel row)
    {
        _ = this.Rows.Remove(row);
        _ = _byContact.Remove(row.ContactId);
        if (_total > 0 && !_totalIsMore)
        {
            _total--;
        }
    }

    private void Show(CustomerBookRowViewModel row)
    {
        CustomerBookRow data = row.Data;
        row.TakeName(data.Name);
        row.Phone = data.MaskedPhone;
        ChannelKind? channel = data.Channels.Count > 0 ? data.Channels[0] : null;
        row.ChannelBadgeText = ChannelPresentationTable.For(channel).BadgeText;
        CustomerDealStage? stage = data.StageId == Guid.Empty ? null : _stages.Find(data.StageId);
        row.HasStep = stage is not null;
        // Two pipelines may name a step alike.
        row.StepName = stage is null
            ? string.Empty
            : _stages.Active.Count > 1 && _stages.Pipeline(_stages.PipelineOf(stage.StageId)) is { } pipeline
                ? pipeline.Name + " · " + stage.Name
                : stage.Name;
        row.StepColorArgb = stage?.ColorArgb ?? 0;
        row.TagsText = string.Join(", ", data.TagIds.Select(id => _tagNames.GetValueOrDefault(id, string.Empty)).Where(static n => n.Length > 0));
        row.PersonText = this.PersonOf(data.AssigneeIds);
        row.BoughtText = data.TimesBought > 0 ? _loc.Format("BookBoughtFormat", data.TimesBought) : string.Empty;
        row.LastPurchaseText = data.LastPurchaseAtUtc is { } bought ? this.Day(bought) : string.Empty;
        row.LastMessageText = data.LastMessageAtUtc is { } said ? this.Moment(said) : string.Empty;
        row.SecondLine = string.Join(" · ", new[] { row.StepName, row.PersonText }.Where(static t => t.Length > 0));

        // No phone number: a screen reader would say it aloud.
        row.AccessibleName = string.Join(", ", new[]
        {
            row.Name,
            channel is null ? string.Empty : _loc.Get(ChannelPresentationTable.For(channel).NameKey),
            row.StepName,
            row.PersonText.Length == 0 ? string.Empty : _loc.Format("CustomerAssignedFormat", row.PersonText),
            row.LastMessageText,
        }.Where(static t => t.Length > 0));
    }

    private string PersonOf(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0)
        {
            return string.Empty;
        }

        Guid me = _session.Account.MemberId;
        Guid first = ids.Contains(me) ? me : ids[0];
        string name = first == me ? _loc.Get("BookMe") : _names.GetValueOrDefault(first, string.Empty);
        return name.Length == 0 || ids.Count == 1 ? name : name + " +" + (ids.Count - 1).ToString(CultureInfo.InvariantCulture);
    }

    private DateTime Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _time.LocalTimeZone).DateTime;

    private string Day(DateTimeOffset instant) => this.Local(instant).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    // Today as a time, this year as a day and a month, older with the year.
    private string Moment(DateTimeOffset instant)
    {
        DateTime at = this.Local(instant);
        DateTime today = this.Local(_time.GetUtcNow()).Date;
        string format = at.Date == today ? "HH:mm" : at.Year == today.Year ? "dd/MM" : "dd/MM/yyyy";
        return at.ToString(format, CultureInfo.InvariantCulture);
    }

    private void ShowAll()
    {
        foreach (CustomerBookRowViewModel row in this.Rows)
        {
            this.Show(row);
        }
    }

    private void ShowState()
    {
        bool none = this.Rows.Count == 0;
        this.IsRefused = _failure == OpStatus.Forbidden;
        this.IsOffline = _failure is not null && !this.IsRefused;
        bool held = this.Screen.IsSkeleton;
        this.IsLoading = held;
        bool empty = none && _failure is null && !_reading && !_typing && _loaded && !held;
        bool narrowed = this.SearchText.Trim().Length > 0 || this.HasChoices;
        this.IsNothingFound = empty && narrowed;
        this.IsEmpty = empty && !narrowed;
        this.CountText = !_loaded || held || _total <= 0
            ? string.Empty
            : _loc.Format("BookCountFormat", _total.ToString("N0", _loc.ActiveCulture) + (_totalIsMore ? "+" : string.Empty));
    }

    private void AskNames()
    {
        Guid me = _session.Account.MemberId;
        List<Guid> unknown = [.. this.Rows.SelectMany(static r => r.Data.AssigneeIds)
            .Where(id => id != me && !_names.ContainsKey(id))
            .Distinct()];
        if (unknown.Count == 0 || !_open || _session.CustomerCareClient is not { } care)
        {
            return;
        }

        // Asked once: a member the directory does not know stays without a name.
        foreach (Guid id in unknown)
        {
            _names[id] = string.Empty;
            _ = _asking.Add(id);
        }

        _ = this.ReadNamesAsync(care, unknown);
    }

    // Names under way belong to the question they were asked for: they are asked again with the next one.
    private void DropPendingNames()
    {
        _namesGeneration++;
        foreach (Guid id in _asking)
        {
            _ = _names.Remove(id);
        }

        _asking.Clear();
    }

    private async Task ReadNamesAsync(ICustomerCareClient care, IReadOnlyList<Guid> memberIds)
    {
        int generation = _namesGeneration;
        IReadOnlyDictionary<Guid, string>? names = await SaveCall
            .RunAsync<IReadOnlyDictionary<Guid, string>?>(async () => await care.LoadMemberNamesAsync(memberIds).ConfigureAwait(true), null)
            .ConfigureAwait(true);

        // The book was closed or asked again meanwhile.
        if (generation != _namesGeneration)
        {
            return;
        }

        foreach (Guid id in memberIds)
        {
            _ = _asking.Remove(id);
            if (names is null)
            {
                _ = _names.Remove(id);
            }
            else
            {
                _names[id] = names.GetValueOrDefault(id, string.Empty);
            }
        }

        if (!_disposed)
        {
            this.ShowAll();
        }
    }

    private async Task LoadTagsAsync()
    {
        IReadOnlyList<ConversationLabelItem>? tags = await SaveCall
            .RunAsync<IReadOnlyList<ConversationLabelItem>?>(async () => await _session.LoadOmnichannelLabelsAsync().ConfigureAwait(true), null)
            .ConfigureAwait(true);
        if (_open && tags is not null)
        {
            this.TakeTags(tags);
        }
    }

    private void TakeTags(IReadOnlyList<ConversationLabelItem> tags)
    {
        _tagNames = tags.OrderBy(static t => t.SortOrder).ToDictionary(static t => t.LabelId, static t => t.Name);
        this.OnTagsListed();
        this.ShowAll();
    }

    private void OnLabelsOffThread(IReadOnlyList<ConversationLabelItem> tags)
        => _dispatcher.Post(() =>
        {
            if (_open)
            {
                this.TakeTags(tags);
            }
        });

    private Pushed PushedOf(Guid contactId)
    {
        if (!_pushed.TryGetValue(contactId, out Pushed? pushed))
        {
            _pushed[contactId] = pushed = new Pushed();
        }

        return pushed;
    }

    // Only what was pushed after since: an older push must not put back what a later read said.
    private void Apply(Guid contactId, long since)
    {
        if (_byContact.TryGetValue(contactId, out CustomerBookRowViewModel? row))
        {
            row.Data = this.PushedOf(contactId).Over(row.Data, since);
            this.Show(row);
        }
    }

    private void OnContactPush(Guid contactId, string name, string phone)
    {
        if (!_open)
        {
            return;
        }

        string digits = new([.. phone.Where(char.IsAsciiDigit)]);
        long since = _pushSequence;
        Pushed pushed = this.PushedOf(contactId);
        pushed.Name = name;
        pushed.MaskedPhone = digits.Length == 0 ? string.Empty : PhoneMask + digits[Math.Max(0, digits.Length - 3)..];
        pushed.ContactSequence = ++_pushSequence;
        this.Apply(contactId, since);
    }

    private void OnDealPush(CustomerDeal deal)
    {
        // A deal a merge closed is not the one the surviving customer works on.
        if (!_open || deal.LostReason == DealLostReason.Merged)
        {
            return;
        }

        long since = _pushSequence;
        Pushed pushed = this.PushedOf(deal.ContactId);
        if (pushed.Deal is { } held && held.DealId == deal.DealId && deal.Version < held.Version)
        {
            return;
        }

        pushed.Deal = deal;
        pushed.DealSequence = ++_pushSequence;
        this.Apply(deal.ContactId, since);

        // A closed deal changes what the customer bought, which only the server counts.
        this.AskReread(deal.ContactId);
    }

    private void OnConversationPushedOffThread(ConversationRoomItem room) => _dispatcher.Post(() => this.OnConversationPushed(room));

    private void OnConversationPushed(ConversationRoomItem room)
    {
        if (!_open)
        {
            return;
        }

        // Another contact holds the conversation now: the one of the row was merged into it.
        foreach (CustomerBookRowViewModel merged in this.Rows
            .Where(r => r.Data.ConversationId == room.RoomId && room.ChannelContactId != Guid.Empty && r.ContactId != room.ChannelContactId)
            .ToArray())
        {
            this.Remove(merged);
            this.AskReread(room.ChannelContactId);
        }

        Guid contact = room.ChannelContactId;
        if (contact == Guid.Empty)
        {
            this.ShowState();
            return;
        }

        long since = _pushSequence;
        Pushed pushed = this.PushedOf(contact);
        if (room.ContactName.Length > 0)
        {
            pushed.Name = room.ContactName;
            pushed.ContactSequence = ++_pushSequence;
        }

        if (room.LastSeq > 0)
        {
            pushed.LastMessageAtUtc = room.LastActivityAtUtc;
            pushed.MessageSequence = ++_pushSequence;
        }

        this.Apply(contact, since);
        this.ShowState();

        // Who is in charge and which tags are the customer's, not this one conversation's: the server says.
        this.AskReread(contact);
    }

    // At most once in two seconds, the pages that hold what changed. Nothing moves, comes or goes by it.
    private void AskReread(Guid contactId)
    {
        _ = _dirty.Add(contactId);
        if (_rereadTimer is not null)
        {
            return;
        }

        TimeSpan wait = _rereadAt + _rereadWait - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.RereadAsync();
            return;
        }

        _rereadTimer = new CancellationTokenSource();
        _ = this.RereadAfterAsync(wait, _rereadTimer.Token);
    }

    private async Task RereadAfterAsync(TimeSpan wait, CancellationToken token)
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
                this.StopRereadTimer();
                _ = this.RereadAsync();
            }
        });
    }

    private void StopRereadTimer()
    {
        _rereadTimer?.Cancel();
        _rereadTimer?.Dispose();
        _rereadTimer = null;
    }

    private async Task RereadAsync()
    {
        // A read under way brings them anyway.
        if (!_open || _reading || _typing)
        {
            _dirty.Clear();
            return;
        }

        List<Guid> changed = [.. _dirty.Where(_byContact.ContainsKey)];
        _dirty.Clear();
        if (changed.Count == 0)
        {
            return;
        }

        List<CustomerBookKey?> pages = [.. changed.Select(id => _byContact[id].Page).Distinct()];
        _rereadAt = _time.GetUtcNow();
        _rereadWait = s_rereadGap * pages.Count;
        int generation = _generation;
        HashSet<Guid> found = [];
        CustomerBookPage? first = null;
        foreach (CustomerBookKey? after in pages)
        {
            if (await this.RereadPageAsync(after, generation, found).ConfigureAwait(true) is not { } page)
            {
                return;
            }

            first = after is null ? page : first;
        }

        List<Guid> moved = [.. changed.Where(id => !found.Contains(id) && _byContact.ContainsKey(id))];
        if (moved.Count == 0)
        {
            return;
        }

        // A new message or a won deal takes a customer to the front; the first page is read once, and no further.
        if (first is null)
        {
            _rereadWait += s_rereadGap;
            first = await this.RereadPageAsync(null, generation, found).ConfigureAwait(true);
            if (first is null)
            {
                return;
            }
        }

        this.Place(moved, first);
    }

    // Reads one page again and updates the rows it holds; null when the answer no longer counts.
    private async Task<CustomerBookPage?> RereadPageAsync(CustomerBookKey? after, int generation, HashSet<Guid> found)
    {
        long since = _pushSequence;
        CustomerBookPage page = await this.ReadAsync(after).ConfigureAwait(true);
        if (generation != _generation || page.Status != OpStatus.Ok)
        {
            return null;
        }

        foreach (CustomerBookRow data in page.Customers)
        {
            _ = found.Add(data.ContactId);
            if (_byContact.TryGetValue(data.ContactId, out CustomerBookRowViewModel? row))
            {
                _ = this.Take(data, row.Page, since);
            }
        }

        this.AskNames();
        return page;
    }

    // Puts each where the first page has it. One that is in no page read leaves the list, which is then read again when
    // the member is back at the top; it is still counted, since the server may hold it further down.
    private void Place(IReadOnlyList<Guid> moved, CustomerBookPage first)
    {
        List<Guid> listed = [.. first.Customers.Select(static c => c.ContactId)];
        List<CustomerBookRowViewModel> rows = [.. this.Rows];
        foreach (Guid id in moved.OrderBy(listed.IndexOf))
        {
            if (!_byContact.TryGetValue(id, out CustomerBookRowViewModel? row))
            {
                continue;
            }

            _ = rows.Remove(row);
            int at = listed.IndexOf(id);
            if (at < 0)
            {
                _ = _byContact.Remove(id);
                _stale = true;
                continue;
            }

            row.Page = null;
            int before = -1;
            for (int i = at - 1; i >= 0 && before < 0; i--)
            {
                before = rows.FindIndex(r => r.ContactId == listed[i]);
            }

            rows.Insert(before + 1, row);
        }

        this.Rows.SynchronizeTo(rows);
        this.ShowState();
    }

    /// <summary>The list was scrolled back to its top.</summary>
    [RelayCommand]
    private Task TopReachedAsync() => _open && _stale && !_reading ? this.RefreshAsync(asMany: true) : Task.CompletedTask;

    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CustomerListViewModel.IsBook) or nameof(CustomerListViewModel.IsShown))
        {
            this.Follow();
        }
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            this.Follow();
            this.OnFilterRightsChanged();
        }
    }

    private void OnRecordChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomerRecordViewModel.ContactId))
        {
            foreach (CustomerBookRowViewModel row in this.Rows)
            {
                row.IsRecordOpen = row.ContactId == _list.Record.ContactId;
            }
        }
    }

    private void OnCatalogChanged()
    {
        if (!_disposed)
        {
            this.ShowFilterChoices();
            this.ShowAll();
        }
    }

    private void OnLocaleChanged()
    {
        this.ShowFilterChoices();
        this.ShowRangeNotice();
        this.ShowAll();
        this.ShowState();
        this.Add.ShowTexts();
        this.OnPropertyChanged(string.Empty);
    }

    // What was pushed about one customer, each part with its number.
    private sealed class Pushed
    {
        public string Name { get; set; } = string.Empty;

        public string? MaskedPhone { get; set; }

        public long ContactSequence { get; set; }

        public CustomerDeal? Deal { get; set; }

        public long DealSequence { get; set; }

        public DateTimeOffset LastMessageAtUtc { get; set; }

        public long MessageSequence { get; set; }

        public CustomerBookRow Over(CustomerBookRow data, long since)
        {
            if (this.ContactSequence > since)
            {
                data = data with { Name = this.Name.Length > 0 ? this.Name : data.Name, MaskedPhone = this.MaskedPhone ?? data.MaskedPhone };
            }

            if (this.DealSequence > since && this.Deal is { } deal)
            {
                data = data with { StageId = deal.Outcome == DealOutcome.Open ? deal.StageId : Guid.Empty };
            }

            if (this.MessageSequence > since && !(data.LastMessageAtUtc > this.LastMessageAtUtc))
            {
                data = data with { LastMessageAtUtc = this.LastMessageAtUtc };
            }

            return data;
        }
    }
}
