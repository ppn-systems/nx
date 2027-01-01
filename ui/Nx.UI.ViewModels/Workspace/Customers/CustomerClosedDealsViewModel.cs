// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One closed deal on the board. A customer who bought twice has two.</summary>
public sealed partial class CustomerDealCardViewModel : ObservableObject
{
    internal CustomerDealCardViewModel(CustomerListEntry entry) => this.Take(entry);

    /// <summary>The closed deal.</summary>
    public Guid DealId => this.Deal.DealId;

    /// <summary>Customer.</summary>
    public Guid ContactId => this.Deal.ContactId;

    internal CustomerDeal Deal { get; set; } = null!;

    // Still on screen for a moment, of an older question: nothing acts on it.
    internal bool IsOld { get; set; }

    internal Guid ConversationId { get; private set; }

    /// <summary>Name of the customer.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>Initials for the picture.</summary>
    [ObservableProperty]
    public partial string Initials { get; private set; } = string.Empty;

    /// <summary>Colour of the initials.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; private set; }

    /// <summary>Picture of the customer, when the app holds it.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Channel mark.</summary>
    [ObservableProperty]
    public partial string ChannelBadgeText { get; private set; } = string.Empty;

    /// <summary>The day it was closed, and for a lost one why. No amount.</summary>
    [ObservableProperty]
    public partial string DetailText { get; set; } = string.Empty;

    /// <summary>What a screen reader says.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    internal void Take(CustomerListEntry entry)
    {
        this.Deal = entry.Deal!;
        this.ConversationId = entry.ConversationId;
        this.Name = entry.Name;
        this.Initials = VietnameseTextFolder.ExtractInitials(entry.Name);
        this.ColorIndex = AvatarPalette.FromId(entry.ConversationId == Guid.Empty ? entry.Key.ContactId : entry.ConversationId);
        this.ChannelBadgeText = ChannelPresentationTable.For(entry.ConversationId == Guid.Empty ? null : entry.Channel).BadgeText;
    }
}

/// <summary>A closing column: the deals won, or lost, in the last 30 days.</summary>
public sealed class CustomerClosedColumnViewModel : CustomerBoardColumnViewModel
{
    internal CustomerClosedColumnViewModel(DealOutcome outcome, TimeProvider time, Action<Action> post)
    {
        this.Outcome = outcome;
        this.Screen = new(time, post);
    }

    /// <summary>The cards on screen, and those of the question that is asked.</summary>
    public CustomerRowsScreen<CustomerDealCardViewModel> Screen { get; }

    /// <inheritdoc />
    public override CustomerRowsScreen Waiting => this.Screen;

    /// <summary>Won or lost.</summary>
    public DealOutcome Outcome { get; }

    /// <summary>The cards, newest first.</summary>
    public ObservableRangeList<CustomerDealCardViewModel> Cards => this.Screen.Items;

    /// <summary>The words that say which days are shown.</summary>
    public string PeriodText { get; internal set; } = string.Empty;

    internal CustomerClosedKey? Next { get; set; }

    internal void Forget()
    {
        this.StopReading();
        this.Loaded = false;
        this.Failure = null;
        this.Next = null;
        this.CountText = string.Empty;
    }
}

/// <summary>
/// The cards of the two closing columns, kept apart from the customers in care: a card is a deal. A push never makes a
/// card; a column that may have got one reads its first page again, and the pages below stay.
/// </summary>
internal sealed class CustomerClosedDealsViewModel
{
    private readonly ICustomerCareClient? _client;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<(Guid PipelineId, bool Mine)> _scope;
    private readonly Func<Guid, ConversationRoomItem?> _room;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action _changed;
    private readonly HashSet<CustomerClosedColumnViewModel> _stale = [];

    // What was pushed about a deal, numbered, so that an older read cannot put it back.
    private readonly Dictionary<Guid, (CustomerDeal Deal, long Sequence)> _pushed = [];
    private long _sequence;
    private int _generation;
    private bool _open;

    public CustomerClosedDealsViewModel(
        ICustomerCareClient? client,
        LocalizationService localization,
        TimeProvider time,
        Func<(Guid PipelineId, bool Mine)> scope,
        Func<Guid, ConversationRoomItem?> room,
        Action<Guid, Action<byte[]>> requestAvatar,
        Action<Action> post,
        Action changed)
    {
        _client = client;
        _loc = localization;
        _time = time;
        _scope = scope;
        _room = room;
        _requestAvatar = requestAvatar;
        _changed = changed;
        this.Won = new(DealOutcome.Won, time, post);
        this.Lost = new(DealOutcome.Lost, time, post);
        this.Won.Screen.Changed += changed;
        this.Lost.Screen.Changed += changed;
    }

    public CustomerClosedColumnViewModel Won { get; }

    public CustomerClosedColumnViewModel Lost { get; }

    public IReadOnlyList<CustomerClosedColumnViewModel> Columns => [this.Won, this.Lost];

    public CustomerDealCardViewModel? Find(Guid dealId)
        => this.Columns.SelectMany(static c => c.Cards).FirstOrDefault(c => c.DealId == dealId);

    /// <summary>Reads the first page of both; with keepTail the cards below it stay.</summary>
    public Task RefreshAsync(bool keepTail)
    {
        _open = true;
        _generation++;
        _stale.Clear();
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            column.LoadingMore = false;
        }

        return Task.WhenAll(this.Columns.Select(c => this.ReadAsync(c, keepTail)));
    }

    /// <summary>Reads again the columns a push may have put a deal into.</summary>
    public void ReadStale()
    {
        CustomerClosedColumnViewModel[] stale = [.. _stale];
        _stale.Clear();
        foreach (CustomerClosedColumnViewModel column in stale)
        {
            _ = this.ReadAsync(column, keepTail: true);
        }
    }

    /// <summary>Asks no more; answers under way are dropped. The cards stay for when the board is shown again.</summary>
    public void Stop()
    {
        _open = false;
        _generation++;
        _stale.Clear();
        _pushed.Clear();
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            column.StopReading();
            column.Screen.Stop();
        }
    }

    /// <summary>A failure, a lock: the cards of an older question go, and nothing waits.</summary>
    public void StopWaiting()
    {
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            column.Screen.Stop();
        }
    }

    /// <summary>Takes the cards out of the state; with <paramref name="keep"/> they stay on screen for a moment.</summary>
    public void Clear(bool keep = false)
    {
        _generation++;
        _stale.Clear();
        _pushed.Clear();
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            if (keep)
            {
                foreach (CustomerDealCardViewModel card in column.Cards)
                {
                    card.IsOld = true;
                }

                column.Screen.Age();
            }
            else
            {
                column.Screen.Drop();
            }

            column.Forget();
        }
    }

    public void OnConversationGone(Guid conversationId)
    {
        // An answer under way may still hold the conversation.
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            column.Screen.RemoveOld(c => c.ConversationId == conversationId);
            foreach (CustomerDealCardViewModel card in column.Cards.Where(c => c.ConversationId == conversationId).ToArray())
            {
                _ = column.Cards.Remove(card);
                _pushed[card.DealId] = (card.Deal with { LostReason = DealLostReason.Merged, Version = long.MaxValue }, ++_sequence);
            }
        }
    }

    /// <summary>
    /// Takes a pushed or answered deal. A held card is changed or taken out; a column that should now hold a deal it does
    /// not is marked to be read, and the answer is true.
    /// </summary>
    public bool OnDeal(CustomerDeal deal, bool inPipeline)
    {
        if (!_pushed.TryGetValue(deal.DealId, out (CustomerDeal Deal, long Sequence) seen) || deal.Version >= seen.Deal.Version)
        {
            _pushed[deal.DealId] = (deal, ++_sequence);
        }

        CustomerClosedColumnViewModel? home = deal.Outcome == DealOutcome.Open || deal.LostReason == DealLostReason.Merged
            ? null
            : deal.Outcome == DealOutcome.Won ? this.Won : this.Lost;
        if (this.Find(deal.DealId) is { } card)
        {
            if (deal.Version < card.Deal.Version)
            {
                return false;
            }

            CustomerClosedColumnViewModel held = this.Columns.First(c => c.Cards.Contains(card));
            if (ReferenceEquals(held, home))
            {
                card.Deal = deal;
                this.Show(card);
                return false;
            }

            _ = held.Cards.Remove(card);
        }

        if (home is null || !inPipeline || !_open)
        {
            return false;
        }

        _ = _stale.Add(home);
        return true;
    }

    public async Task LoadMoreAsync(CustomerClosedColumnViewModel column)
    {
        if (!_open || column.Reading || column.LoadingMore || column.Next is null || column.Failure is not null)
        {
            return;
        }

        column.LoadingMore = true;
        int generation = _generation;
        long since = _sequence;
        CustomerClosedPage page = await this.ReadPageAsync(column.Outcome, column.Next).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        column.LoadingMore = false;
        if (page.Status != OpStatus.Ok)
        {
            column.Failure = page.Status;
            _changed();
            return;
        }

        column.Next = page.Next;
        foreach (CustomerDealCardViewModel card in this.Take(column, page.Customers, since))
        {
            if (!column.Cards.Contains(card))
            {
                column.Cards.Add(card);
            }
        }

        _changed();
    }

    public void ShowTexts()
    {
        this.Won.Name = _loc.Get("CareWon");
        this.Lost.Name = _loc.Get("CareLost");
        foreach (CustomerClosedColumnViewModel column in this.Columns)
        {
            column.PeriodText = _loc.Get("CustomerClosedPeriod");
            foreach (CustomerDealCardViewModel card in column.Cards)
            {
                this.Show(card);
            }
        }
    }

    private async Task ReadAsync(CustomerClosedColumnViewModel column, bool keepTail)
    {
        column.Reading = true;
        if (!column.Loaded)
        {
            column.Screen.Begin();
        }

        int generation = _generation;
        long since = _sequence;
        CustomerClosedPage page = await this.ReadPageAsync(column.Outcome, after: null).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        column.Reading = false;
        if (page.Status != OpStatus.Ok)
        {
            column.Failure = page.Status;
            column.Screen.Stop();
            _changed();
            return;
        }

        column.Failure = null;
        column.Loaded = true;
        List<CustomerDealCardViewModel> target = this.Take(column, page.Customers, since);
        bool kept = false;
        if (keepTail && page.Next is { } next)
        {
            List<CustomerDealCardViewModel> tail = [.. column.Cards.Where(c => !target.Contains(c)
                && c.Deal.ClosedAtUtc?.ToUnixTimeMilliseconds() <= next.ClosedAtUnixMs)];
            kept = tail.Count > 0;
            target.AddRange(tail);
        }

        column.Next = kept ? column.Next : page.Next;
        column.Cards.SynchronizeTo(target);
        column.Screen.End();
        _changed();
    }

    // The cards of a page, the same objects as before, without those a later push took away.
    private List<CustomerDealCardViewModel> Take(CustomerClosedColumnViewModel column, IReadOnlyList<CustomerListEntry> entries, long since)
    {
        List<CustomerDealCardViewModel> cards = [];
        foreach (CustomerListEntry entry in entries.Where(static e => e.Deal is not null))
        {
            CustomerDeal deal = entry.Deal!;
            if (_pushed.TryGetValue(deal.DealId, out (CustomerDeal Deal, long Sequence) pushed)
                && pushed.Sequence > since && pushed.Deal.Version >= deal.Version)
            {
                if (pushed.Deal.Outcome != column.Outcome || pushed.Deal.LostReason == DealLostReason.Merged)
                {
                    continue;
                }

                deal = pushed.Deal;
            }

            CustomerDealCardViewModel? card = this.Find(deal.DealId);
            if (card is null)
            {
                card = new CustomerDealCardViewModel(entry with { Deal = deal });
            }
            else
            {
                card.Take(entry with { Deal = deal });
            }

            this.Show(card);
            if (_room(card.ConversationId) is { AvatarObjectId: var picture } && picture != Guid.Empty)
            {
                CustomerDealCardViewModel shown = card;
                _requestAvatar(picture, bytes => shown.AvatarBytes = bytes);
            }

            cards.Add(card);
        }

        return cards;
    }

    private void Show(CustomerDealCardViewModel card)
    {
        CustomerDeal deal = card.Deal;
        DateTime closed = TimeZoneInfo.ConvertTime(deal.ClosedAtUtc ?? default, _time.LocalTimeZone).DateTime;
        string day = closed.ToString("d", CultureInfo.CurrentCulture);
        card.DetailText = deal.Outcome == DealOutcome.Lost
            ? day + " · " + CustomerCareText.Reason(deal.LostReason, _loc)
            : day;
        card.AccessibleName = string.Join(", ", card.Name, _loc.Get(deal.Outcome == DealOutcome.Won ? "CareWon" : "CareLost"), card.DetailText);
    }

    private Task<CustomerClosedPage> ReadPageAsync(DealOutcome outcome, CustomerClosedKey? after)
    {
        (Guid pipelineId, bool mine) = _scope();
        return SessionCallGuard.RunAsync(
            () => _client!.LoadClosedDealsAsync(new CustomerClosedRequest(outcome, pipelineId, mine), after),
            new CustomerClosedPage(OpStatus.Unavailable, [], null));
    }
}
