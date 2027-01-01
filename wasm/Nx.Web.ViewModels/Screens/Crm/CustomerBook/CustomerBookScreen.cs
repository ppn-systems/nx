// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>The clients the table of all customers reads with; null while not connected.</summary>
public sealed record CustomerBookClients(
    ICustomerBookSocketClient Book,
    IDealSocketClient Deals,
    ITagSocketClient Tags,
    IChannelAccountSocketClient Accounts,
    IChannelContactSocketClient Contacts,
    IConversationSocketClient Conversations);

/// <summary>
/// The table of all customers. It holds them and the search text in memory only and drops them when the page is left or
/// the right to read them is lost. An answer to an older question never lands. A change push updates a row where it
/// stands: no row is moved or added by one.
/// </summary>
public sealed class CustomerBookScreen : IDisposable
{
    /// <summary>Most pages read again after a change.</summary>
    public const int PagesRefreshed = 10;

    private const int PageSize = 50;

    /// <summary>How long typing has to pause before a search is sent.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    /// <summary>How long changes are gathered before the rows are read again.</summary>
    public static readonly TimeSpan Gather = TimeSpan.FromSeconds(1);

    private readonly Func<CustomerBookClients?> _clients;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly LoadSequence _sequence = new();
    private readonly ClientSubscription<IDealSocketClient> _dealPush;
    private readonly ClientSubscription<IDealSocketClient> _stagePush;
    private readonly ClientSubscription<ITagSocketClient> _tagPush;
    private readonly ClientSubscription<IChannelContactSocketClient> _contactPush;
    private readonly ClientSubscription<IConversationSocketClient> _conversationPush;
    private readonly ClientSubscription<IConversationSocketClient> _removalPush;
    private readonly ITimer _typing;
    private readonly ITimer _gather;
    private readonly HashSet<Guid> _removed = [];
    private List<CustomerBookEntry> _rows = [];
    private bool _signalled;
    private IReadOnlyList<TagSnapshot> _tags = [];
    private IReadOnlyList<ChannelAccountSnapshot> _accounts = [];
    private CustomerBookFilter _asked = new();
    private CustomerBookPageKey? _next;
    private int _generation;
    private bool _gathering;
    private bool _changed;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public CustomerBookScreen(
        Func<CustomerBookClients?> clients, MemberNames names, DealPipelineCatalog pipelines, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _clients = clients;
        this.Names = names;
        this.Pipelines = pipelines;
        _can = can;
        _time = time;
        _dealPush = new(client => client.SubscribeDealChanged(this.OnDealChanged));
        _stagePush = new(client => client.SubscribeDealStagesChanged(this.OnStagesChanged));
        _tagPush = new(client => client.SubscribeTagsChanged(this.OnTagsChanged));
        _contactPush = new(client => client.SubscribeChannelContactChanged(this.OnContactChanged));
        _conversationPush = new(client => client.SubscribeConversationChanged(this.OnConversationChanged));
        _removalPush = new(client => client.SubscribeConversationRemoved(this.OnConversationRemoved));
        _typing = time.CreateTimer(_ => _ = this.SearchAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _gather = time.CreateTimer(_ => _ = this.RefreshAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised after a change that did not come from a call of the page.</summary>
    public event Action? Changed;

    /// <summary>Gets the names of the members in charge.</summary>
    public MemberNames Names { get; }

    /// <summary>Gets the filters and the order asked for.</summary>
    public CustomerBookQuery Address { get; private set; } = new();

    /// <summary>Gets the search text. Kept here only.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>Gets the customers read, in the order they arrived.</summary>
    public IReadOnlyList<CustomerBookEntry> Customers => _rows;

    /// <summary>Gets how many match, or null while not known.</summary>
    public int? Total { get; private set; }

    /// <summary>Gets a value indicating whether more than <see cref="Total"/> match.</summary>
    public bool TotalIsMore { get; private set; }

    /// <summary>Gets the pipelines and their steps.</summary>
    public DealPipelineCatalog Pipelines { get; }

    /// <summary>Gets the tags in use.</summary>
    public IReadOnlyList<TagSnapshot> Tags => [.. _tags.Where(static t => !t.IsArchived).OrderBy(static t => t.SortOrder)];

    /// <summary>Gets the channel accounts.</summary>
    public IReadOnlyList<ChannelAccountSnapshot> Accounts => _accounts;

    /// <summary>Gets a value indicating whether the rows are being read.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether an answer arrived.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets the localization key of why the rows could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the next page could not be read, or null.</summary>
    public string? MoreErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether more customers can be read.</summary>
    public bool HasMore => _next is not null;

    /// <summary>Returns the name of a tag, or null.</summary>
    public string? TagName(Guid tagId) => _tags.FirstOrDefault(t => t.TagId == tagId)?.Name;

    /// <summary>Returns the names of the tags of a row.</summary>
    public IReadOnlyList<TagSnapshot> TagsOf(CustomerBookEntry row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return [.. _tags.Where(t => row.TagIds.Contains(t.TagId))];
    }

    /// <summary>Reads the first page of <paramref name="address"/>.</summary>
    public async Task LoadAsync(CustomerBookQuery address, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        CustomerBookClients? clients = _clients();
        this.Address = address;
        if (_disposed || clients is null || !_can(AdminPermissions.ConversationRead))
        {
            return;
        }

        _dealPush.Attach(clients.Deals);
        _stagePush.Attach(clients.Deals);
        _tagPush.Attach(clients.Tags);
        _contactPush.Attach(clients.Contacts);
        _conversationPush.Attach(clients.Conversations);
        _removalPush.Attach(clients.Conversations);

        // A search that waits for typing to pause is sent with this read.
        _ = _typing.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        CustomerBookFilter asked = address.ToFilter(this.Text, _time);
        _generation++;
        _next = null;
        _changed = false;
        this.MoreErrorKey = null;
        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                // None of these needs the answer of another: they are asked for together.
                Task<ListDealPipelinesOutcome> pipelinesRead = clients.Deals.ListDealPipelinesAsync(true, ct);
                Task<ListTagsOutcome> tagsRead = clients.Tags.ListTagsAsync(true, ct);
                Task<ListChannelAccountsOutcome> accountsRead = clients.Accounts.ListChannelAccountsAsync(ct);
                Task<CustomerBookOutcome> bookRead = clients.Book.ListAsync(asked, null, ct);
                await Task.WhenAll(pipelinesRead, tagsRead, accountsRead, bookRead).ConfigureAwait(false);
                ListDealPipelinesOutcome pipelines = await pipelinesRead.ConfigureAwait(false);
                ListTagsOutcome tags = await tagsRead.ConfigureAwait(false);
                ListChannelAccountsOutcome accounts = await accountsRead.ConfigureAwait(false);
                CustomerBookOutcome read = await bookRead.ConfigureAwait(false);

                IEnumerable<Guid> inCharge = read.Status == OpStatus.Ok
                    ? read.Customers.SelectMany(static r => r.AssigneeMemberIds).Append(address.AssigneeMemberId)
                    : [];
                IEnumerable<Guid> owners = pipelines.Status == OpStatus.Ok
                    ? pipelines.Pipelines.Select(static p => p.OwnerMemberId).Where(id => id != this.Pipelines.Me)
                    : [];
                await this.Names.ReadAsync(inCharge.Concat(owners), ct).ConfigureAwait(false);

                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                if (pipelines.Status == OpStatus.Ok)
                {
                    this.Pipelines.Apply(pipelines.Pipelines);
                }

                if (tags.Status == OpStatus.Ok)
                {
                    _tags = tags.Tags;
                }

                if (accounts.Status == OpStatus.Ok)
                {
                    _accounts = accounts.Accounts;
                }

                _removed.Clear();
                if (read.Status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(read.Status);
                    return;
                }

                _asked = asked;
                _rows = [.. read.Customers];
                _next = read.Next;
                this.Total = read.Total;
                this.TotalIsMore = read.TotalIsMore;
                this.IsLoaded = true;
            },
            ct).ConfigureAwait(false);

        // The rows of an older question are not left under a new one that failed.
        if (this.ErrorKey is not null)
        {
            this.Drop();
        }

        // A change arrived while this read was under way.
        if (_changed)
        {
            this.Gathered();
        }
    }

    /// <summary>Reads the present question again.</summary>
    public Task ReloadAsync(CancellationToken ct = default) => this.LoadAsync(this.Address, ct);

    /// <summary>Searches for <paramref name="text"/> once typing pauses.</summary>
    public void SetText(string? text)
    {
        string value = text ?? string.Empty;
        bool same = value.Trim() == this.Text.Trim();
        this.Text = value;
        if (same || _disposed)
        {
            return;
        }

        // What is on its way answers the text before.
        _ = _sequence.Begin();
        _generation++;
        _next = null;
        this.IsLoading = true;
        _ = _typing.Change(Debounce, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Reads the next page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        CustomerBookClients? clients = _clients();
        if (clients is null || _next is not { } after || this.IsLoading)
        {
            return;
        }

        CustomerBookFilter asked = _asked;
        this.MoreErrorKey = null;
        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.MoreErrorKey = k,
            async ticket =>
            {
                CustomerBookOutcome read = await clients.Book.ListAsync(asked, after, ct).ConfigureAwait(false);
                if (read.Status != OpStatus.Ok)
                {
                    this.MoreErrorKey = ScreenErrors.ForStatus(read.Status);
                    return;
                }

                await this.Names.ReadAsync(read.Customers.SelectMany(static r => r.AssigneeMemberIds), ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                HashSet<Guid> held = [.. _rows.Select(static r => r.ContactId)];
                _rows = [.. _rows, .. read.Customers.Where(r => held.Add(r.ContactId))];
                _next = read.Next;
            },
            ct).ConfigureAwait(false);

        // A change arrived while this read was under way.
        if (_changed)
        {
            this.Gathered();
        }
    }

    /// <summary>Drops every customer, the search text and every name from memory.</summary>
    public void Clear()
    {
        _ = _sequence.Begin();
        _generation++;
        _ = _typing.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        this.Drop();
        this.Text = string.Empty;
        _asked = new CustomerBookFilter();
        this.Pipelines.Clear();
        _signalled = false;
        _tags = [];
        _accounts = [];
        _removed.Clear();
        this.IsLoading = false;
        this.ErrorKey = null;
        this.MoreErrorKey = null;
        this.Names.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Clear();
        _disposed = true;
        _typing.Dispose();
        _gather.Dispose();
        _dealPush.Dispose();
        _stagePush.Dispose();
        _tagPush.Dispose();
        _contactPush.Dispose();
        _conversationPush.Dispose();
        _removalPush.Dispose();
        this.Changed = null;
    }

    private void Drop()
    {
        _rows = [];
        _next = null;
        this.Total = null;
        this.TotalIsMore = false;
        this.IsLoaded = false;
    }

    private async Task SearchAsync()
    {
        if (_disposed)
        {
            return;
        }

        Task read = this.ReloadAsync();
        this.RaiseChanged();
        await read.ConfigureAwait(false);
        this.RaiseChanged();
    }

    private bool Holds(Guid contactId) => _rows.Exists(r => r.ContactId == contactId);

    private void Update(Guid contactId, Func<CustomerBookEntry, CustomerBookEntry> change)
        => _rows = [.. _rows.Select(r => r.ContactId == contactId ? change(r) : r)];

    private void OnDealChanged(DealSnapshot deal)
    {
        if (!this.Holds(deal.ContactId))
        {
            return;
        }

        if (deal.Outcome == DealOutcome.Open)
        {
            this.Update(deal.ContactId, r => r with { StageId = deal.StageId });
        }

        // How often and when last they bought, and whether a closed deal leaves a step, is the server's to say.
        this.Invalidate();
    }

    private void OnContactChanged(ChannelContactSnapshot contact)
    {
        if (this.Holds(contact.ContactId))
        {
            this.Update(contact.ContactId, r => r with { DisplayName = contact.DisplayName });
            this.Invalidate();
        }
    }

    private void OnConversationChanged(ConversationSnapshot conversation)
    {
        if (this.Holds(conversation.ContactId))
        {
            this.Invalidate();
        }
    }

    private void OnConversationRemoved(Guid conversationId)
    {
        if (_rows.Exists(r => r.ConversationId == conversationId))
        {
            _ = _removed.Add(conversationId);
            this.Invalidate();
        }
    }

    // The event is only a signal: the pipelines are read again with the rows.
    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
        _signalled = true;
        this.Invalidate();
    }

    private void OnTagsChanged(IReadOnlyList<TagSnapshot> tags)
    {
        _tags = tags;
        this.RaiseChanged();
    }

    private void Invalidate()
    {
        _changed = true;
        if (!this.IsLoading)
        {
            this.Gathered();
        }

        this.RaiseChanged();
    }

    // One timer for a burst of changes: it is not pushed back by the next one, so a busy inbox cannot starve the page.
    private void Gathered()
    {
        if (!_gathering && !_disposed)
        {
            _gathering = true;
            _ = _gather.Change(Gather, Timeout.InfiniteTimeSpan);
        }
    }

    // The rows held are read again and each is replaced where it stands.
    private async Task RefreshAsync()
    {
        _gathering = false;
        CustomerBookClients? clients = _clients();
        if (_disposed || clients is null || this.IsLoading || !this.IsLoaded || !_changed)
        {
            return;
        }

        _changed = false;
        int generation = _generation;
        int pages = Math.Clamp((_rows.Count + PageSize - 1) / PageSize, 1, PagesRefreshed);
        Dictionary<Guid, CustomerBookEntry> fresh = [];
        CustomerBookOutcome? first = null;
        ListDealPipelinesOutcome? pipelines = null;
        bool signalled = _signalled;
        _signalled = false;
        try
        {
            CustomerBookPageKey? after = null;
            for (int page = 0; page < pages && generation == _generation; page++)
            {
                CustomerBookOutcome read = await clients.Book.ListAsync(_asked, after, default).ConfigureAwait(false);
                if (read.Status != OpStatus.Ok)
                {
                    return;
                }

                first ??= read;
                foreach (CustomerBookEntry row in read.Customers)
                {
                    fresh[row.ContactId] = row;
                }

                after = read.Next;
                if (after is null)
                {
                    break;
                }
            }

            // A step not listed yet is one of a pipeline that appeared without an event.
            bool unknown = false;
            foreach (CustomerBookEntry row in fresh.Values)
            {
                unknown |= this.Pipelines.IsNewStage(row.StageId);
            }

            if ((signalled || unknown) && _clients() is { } present)
            {
                pipelines = await present.Deals.ListDealPipelinesAsync(true, default).ConfigureAwait(false);
            }

            await this.Names.ReadAsync(fresh.Values.SelectMany(static r => r.AssigneeMemberIds)
                .Concat(pipelines?.Pipelines.Select(static p => p.OwnerMemberId) ?? [])).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, default))
        {
            // The rows stay as they are; the next change or the reconnect reads again.
            return;
        }

        if (generation != _generation || first is null)
        {
            return;
        }

        if (pipelines is { Status: OpStatus.Ok })
        {
            this.Pipelines.Apply(pipelines.Pipelines);
        }

        // A row the answer does not hold stays, unless the member just lost the conversation it opens.
        _rows = [.. _rows
            .Where(r => fresh.ContainsKey(r.ContactId) || !_removed.Contains(r.ConversationId))
            .Select(r => fresh.GetValueOrDefault(r.ContactId) ?? r)];
        _removed.Clear();
        this.Total = first.Total;
        this.TotalIsMore = first.TotalIsMore;
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
