// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The rows of the customers in care and the buckets they stand in: the list, and one column for each step of the board.
/// A row is one object for a customer, wherever it stands. What was pushed or moved here is remembered, so that a page
/// read before it cannot put a customer back.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class CustomerBuckets
{
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _screenChanged;
    private readonly Guid _me;
    private readonly Func<bool> _isBoard;
    private readonly Func<(CustomerListFilter Filter, bool Mine, Guid PipelineId)> _view;
    private readonly Func<Guid, Guid> _pipelineOf;
    private readonly Action<CustomerRowViewModel> _show;
    private readonly Action<CustomerRowViewModel> _taken;
    private readonly Dictionary<Guid, CustomerRowViewModel> _byContact = [];

    // A deal moved on screen whose write has not been answered.
    private readonly Dictionary<Guid, CustomerDeal> _moving = [];

    // What was pushed about a customer while the list is open, numbered, so that an older read cannot put it back.
    private readonly Dictionary<Guid, Pushed> _pushed = [];

    // Columns that may have got a customer from a push, read with the next totals.
    private readonly HashSet<CustomerColumnViewModel> _stale = [];

    /// <summary>
    /// <paramref name="screenChanged"/> hears every bucket's screen; <paramref name="view"/> is what the rows are narrowed to
    /// now; <paramref name="show"/> writes what a row says, and <paramref name="taken"/> is told of a row a page read.
    /// </summary>
    public CustomerBuckets(
        TimeProvider time,
        Action<Action> post,
        Action screenChanged,
        Guid me,
        Func<bool> isBoard,
        Func<(CustomerListFilter Filter, bool Mine, Guid PipelineId)> view,
        Func<Guid, Guid> pipelineOf,
        Action<CustomerRowViewModel> show,
        Action<CustomerRowViewModel> taken)
    {
        _time = time;
        _post = post;
        _screenChanged = screenChanged;
        _me = me;
        _isBoard = isBoard;
        _view = view;
        _pipelineOf = pipelineOf;
        _show = show;
        _taken = taken;
        this.List = this.NewColumn(Guid.Empty);
    }

    /// <summary>The list as one bucket.</summary>
    public CustomerColumnViewModel List { get; }

    /// <summary>The columns of the board, one for each shown step.</summary>
    public ObservableRangeList<CustomerColumnViewModel> Columns { get; } = [];

    /// <summary>The buckets of the view that is chosen.</summary>
    public IEnumerable<CustomerColumnViewModel> Shown => _isBoard() ? this.Columns : [this.List];

    /// <summary>Every bucket, of the board and of the list.</summary>
    public IEnumerable<CustomerColumnViewModel> All => this.Columns.Append(this.List);

    /// <summary>The rows that stand in a bucket.</summary>
    public IReadOnlyCollection<CustomerRowViewModel> Rows => _byContact.Values;

    /// <summary>The number of the last push: what is read from now on knows it.</summary>
    public long Sequence { get; private set; }

    /// <summary>A bucket for a step.</summary>
    public CustomerColumnViewModel NewColumn(Guid stageId)
    {
        CustomerColumnViewModel column = new(stageId, _time, _post);
        column.Screen.Changed += _screenChanged;
        return column;
    }

    /// <summary>The row of the customer; null when none stands.</summary>
    public CustomerRowViewModel? Find(Guid contactId) => _byContact.GetValueOrDefault(contactId);

    /// <summary>Takes a page into its bucket, as a whole or with the rows below it.</summary>
    public void Land(CustomerColumnViewModel bucket, CustomerListPage page, long since, bool keepTail)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(page);
        bucket.Failure = null;
        bucket.IsLoaded = true;
        List<CustomerRowViewModel> target = [.. page.Customers.Select(entry => this.Take(entry, since))];
        List<CustomerRowViewModel> tail = [];
        if (keepTail && page.Next is not null && page.Customers.Count > 0)
        {
            CustomerListKey last = page.Customers[^1].Key;
            HashSet<CustomerRowViewModel> listed = [.. target];
            tail.AddRange(bucket.Rows.Where(r => !listed.Contains(r) && Compare(r.Key, last) > 0));
        }

        bucket.Next = tail.Count > 0 ? bucket.Next : page.Next;
        target.AddRange(tail);

        // What was pushed or moved here since the read was sent stands in this column, though the answer does not list it.
        HashSet<CustomerRowViewModel> answered = [.. target];
        target.AddRange(bucket.Rows.Where(row => !answered.Contains(row) && this.IsNewerThan(row.ContactId, since) && this.Fits(row, bucket)));

        // And it may have taken a listed row elsewhere, or out.
        List<CustomerRowViewModel> pushedAway = [.. target.Where(row => !tail.Contains(row) && !this.Fits(row, bucket) && this.IsNewerThan(row.ContactId, since))];
        _ = target.RemoveAll(pushedAway.Contains);
        foreach (CustomerRowViewModel gone in bucket.Rows.Except(target).ToArray())
        {
            gone.Bucket = null;
            _ = _byContact.Remove(gone.ContactId);
        }

        foreach (CustomerRowViewModel row in target)
        {
            if (row.Bucket is { } other && !ReferenceEquals(other, bucket))
            {
                _ = other.Rows.Remove(row);
            }

            row.Bucket = bucket;
            _byContact[row.ContactId] = row;
        }

        bucket.Rows.SynchronizeTo(target);

        foreach (CustomerRowViewModel row in pushedAway)
        {
            _byContact[row.ContactId] = row;
            this.Refit(row);
        }
    }

    /// <summary>Takes a further page to the end of its bucket.</summary>
    public void Append(CustomerColumnViewModel bucket, CustomerListPage page, long since)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(page);
        bucket.Next = page.Next;
        foreach (CustomerListEntry entry in page.Customers)
        {
            CustomerRowViewModel row = this.Take(entry, since);
            if (row.Bucket is null)
            {
                if (this.Fits(row, bucket))
                {
                    row.Bucket = bucket;
                    bucket.Rows.Add(row);
                }
                else
                {
                    this.Refit(row);
                }
            }
            else
            {
                this.Refit(row);
            }
        }
    }

    /// <summary>Moves a row to where it belongs now, or takes it out.</summary>
    public void Refit(CustomerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (this.HomeOf(row) is not { } home || !this.Fits(row, home))
        {
            this.Remove(row);
            return;
        }

        if (!ReferenceEquals(row.Bucket, home))
        {
            _ = row.Bucket?.Rows.Remove(row);
            int at = 0;
            while (at < home.Rows.Count && Compare(home.Rows[at].Key, row.Key) <= 0)
            {
                at++;
            }

            home.Rows.Insert(at, row);
            row.Bucket = home;
        }

        _show(row);
    }

    /// <summary>Takes a row out.</summary>
    public void Remove(CustomerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _ = row.Bucket?.Rows.Remove(row);
        row.Bucket = null;
        _ = _byContact.Remove(row.ContactId);
    }

    /// <summary>
    /// Empties the buckets; with <paramref name="keep"/> the rows of the shown ones stay on screen for a moment, only to be
    /// looked at.
    /// </summary>
    public void Clear(bool keep)
    {
        CustomerColumnViewModel[] shown = keep ? [.. this.Shown] : [];
        foreach (CustomerColumnViewModel bucket in this.All)
        {
            if (shown.Contains(bucket))
            {
                foreach (CustomerRowViewModel row in bucket.Rows)
                {
                    row.IsOld = true;
                }

                bucket.Screen.Age();
            }
            else
            {
                bucket.Screen.Drop();
            }

            bucket.Forget();
        }

        foreach (CustomerRowViewModel row in _byContact.Values)
        {
            row.Bucket = null;
        }

        _byContact.Clear();
    }

    /// <summary>Shows a move before the server has answered it: a page read meanwhile does not take it back.</summary>
    public void StartMove(CustomerRowViewModel row, CustomerDeal moved)
    {
        ArgumentNullException.ThrowIfNull(row);
        _moving[row.ContactId] = moved;
        row.Deal = moved;
        this.Refit(row);
    }

    /// <summary>The write of the move was answered.</summary>
    public void EndMove(Guid contactId) => _ = _moving.Remove(contactId);

    /// <summary>Takes a pushed or answered deal.</summary>
    public void TakeDeal(CustomerDeal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        Pushed pushed = this.PushedOf(deal.ContactId);
        if (pushed.Deal?.DealId != deal.DealId || deal.Version >= pushed.Deal.Version)
        {
            pushed.Deal = deal;
            pushed.DealSequence = ++this.Sequence;
        }

        if (_byContact.TryGetValue(deal.ContactId, out CustomerRowViewModel? row))
        {
            row.ApplyDeal(deal);
            this.Refit(row);
        }
    }

    /// <summary>The newest task of a customer, remembered against reads under way, and shown on its row.</summary>
    public void TakeTask(Guid contactId, CustomerTask? task)
    {
        Pushed pushed = this.PushedOf(contactId);
        pushed.Task = task;
        pushed.TaskSequence = ++this.Sequence;
        if (_byContact.TryGetValue(contactId, out CustomerRowViewModel? row))
        {
            row.NextTask = task;
            this.Refit(row);
        }
    }

    /// <summary>True when a task of the customer was taken after <paramref name="since"/>.</summary>
    public bool IsTaskNewerThan(Guid contactId, long since)
        => _pushed.TryGetValue(contactId, out Pushed? pushed) && pushed.TaskSequence > since;

    /// <summary>
    /// Marks the column a customer who has no row may now belong into: a push never makes a card, so the column is read
    /// again.
    /// </summary>
    public void MarkStale(CustomerDeal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        if (deal.Outcome != DealOutcome.Open || _byContact.ContainsKey(deal.ContactId))
        {
            return;
        }

        Guid scope = _view().PipelineId;
        CustomerColumnViewModel? home = _isBoard()
            ? this.Columns.FirstOrDefault(c => c.StageId == deal.StageId)
            : scope == Guid.Empty || _pipelineOf(deal.StageId) == scope ? this.List : null;
        if (home is { IsLoaded: true })
        {
            _ = _stale.Add(home);
        }
    }

    /// <summary>The marked buckets that are shown and not being read; the marks are gone.</summary>
    public IReadOnlyList<CustomerColumnViewModel> TakeStale()
    {
        CustomerColumnViewModel[] stale = [.. _stale.Where(b => this.Shown.Contains(b) && !b.IsReading)];
        _stale.Clear();
        return stale;
    }

    /// <summary>Drops the marks: everything is read anyway.</summary>
    public void ClearStale() => _stale.Clear();

    /// <summary>Nothing is read any more that a push would have to win over.</summary>
    public void ForgetPushed() => _pushed.Clear();

    /// <summary>The first time a row's task is due between the two instants; <paramref name="before"/> when none is.</summary>
    public DateTimeOffset FirstDue(DateTimeOffset after, DateTimeOffset before)
    {
        foreach (CustomerRowViewModel row in _byContact.Values)
        {
            if (row.NextTask is { } task && task.DueAtUtc > after && task.DueAtUtc < before)
            {
                before = task.DueAtUtc;
            }
        }

        return before;
    }

    // The row of a listed customer, the same object as before, with what was pushed since the read was sent.
    private CustomerRowViewModel Take(CustomerListEntry entry, long since)
    {
        string badge = ChannelPresentationTable.For(entry.ConversationId == Guid.Empty ? null : entry.Channel).BadgeText;
        if (_byContact.TryGetValue(entry.Key.ContactId, out CustomerRowViewModel? row))
        {
            row.Take(entry);
            row.ChannelBadgeText = badge;
        }
        else
        {
            row = new CustomerRowViewModel(entry, badge);
            _byContact[row.ContactId] = row;
        }

        row.ListedForMyTask = !row.IsAssignedTo(_me) && entry.Task?.MemberId == _me;
        if (_moving.TryGetValue(row.ContactId, out CustomerDeal? moving) && entry.Deal?.DealId == moving.DealId
            && entry.Deal.Version <= moving.Version)
        {
            row.Deal = moving;
        }

        if (_pushed.TryGetValue(row.ContactId, out Pushed? pushed))
        {
            if (pushed.DealSequence > since && pushed.Deal is { } deal)
            {
                row.ApplyDeal(deal);
            }

            if (pushed.TaskSequence > since)
            {
                row.NextTask = pushed.Task;
            }
        }

        _taken(row);
        return row;
    }

    private bool Fits(CustomerRowViewModel row, CustomerColumnViewModel bucket)
    {
        (CustomerListFilter chip, bool onlyMine, Guid scope) = _view();
        CustomerTask? task = row.NextTask;
        DateTimeOffset now = _time.GetUtcNow();
        bool inCare = row.Deal is not null || task is not null;
        // The list of one pipeline and its board hold only those whose open deal stands in it.
        bool pipeline = scope == Guid.Empty || (row.Deal is { } open && _pipelineOf(open.StageId) == scope);
        bool step = bucket.StageId == Guid.Empty || row.Deal?.StageId == bucket.StageId;
        // A customer may be the member's own through a conversation the list does not name: only the task can end it.
        bool mine = !onlyMine || !row.ListedForMyTask || task?.MemberId == _me;
        bool filter = chip switch
        {
            CustomerListFilter.Overdue => task is not null && task.DueAtUtc <= now,
            CustomerListFilter.Today => task is not null && task.DueAtUtc > now && task.DueAtUtc < CustomerListText.NextMidnight(_time),
            CustomerListFilter.WithoutFollowUp => task is null,
            CustomerListFilter.All or _ => true,
        };
        return inCare && pipeline && step && mine && filter;
    }

    // Where a row belongs now: the list, or the column of the step of its deal.
    private CustomerColumnViewModel? HomeOf(CustomerRowViewModel row)
        => _isBoard() ? this.Columns.FirstOrDefault(c => c.StageId == row.Deal?.StageId) : this.List;

    // The server's order: those with a task first, then by time, then by contact.
    private static int Compare(CustomerListKey a, CustomerListKey b)
    {
        int order = b.HasTask.CompareTo(a.HasTask);
        order = order != 0 ? order : a.AtUnixMs.CompareTo(b.AtUnixMs);
        return order != 0 ? order : a.ContactId.CompareTo(b.ContactId);
    }

    // True when a push or a move not answered yet says more about a customer than a read sent at since.
    private bool IsNewerThan(Guid contactId, long since)
        => _moving.ContainsKey(contactId)
            || (_pushed.TryGetValue(contactId, out Pushed? pushed) && (pushed.DealSequence > since || pushed.TaskSequence > since));

    private Pushed PushedOf(Guid contactId)
    {
        if (!_pushed.TryGetValue(contactId, out Pushed? pushed))
        {
            _pushed[contactId] = pushed = new Pushed();
        }

        return pushed;
    }

    private sealed class Pushed
    {
        public CustomerDeal? Deal { get; set; }

        public long DealSequence { get; set; }

        public CustomerTask? Task { get; set; }

        public long TaskSequence { get; set; }
    }
}
