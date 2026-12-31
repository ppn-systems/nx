// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Connection;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>
/// Sends one request per item, one after another and paced below the server's rate limit. A short loss of the
/// connection is waited out; one item's failure never stops the others, the loss of the right itself does.
/// </summary>
public sealed class BulkRunner
{
    /// <summary>Pause between two requests: five a second, half of the slowest refill among the handlers used.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);

    /// <summary>Requests sent for one item before it is given up.</summary>
    public const int MaxAttempts = 5;

    /// <summary>Seconds waited for the connection to come back before the run ends.</summary>
    public const int MaxOfflineSeconds = 120;

    /// <summary>Items after which a run that rebuilds its requests reads the list again (every five seconds at most).</summary>
    public const int RefreshEvery = 25;

    private readonly Func<bool> _isOffline;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    /// <summary>Initializes a runner.</summary>
    /// <param name="isOffline">Whether the session is reconnecting.</param>
    /// <param name="delay">Waits between requests.</param>
    public BulkRunner(Func<bool> isOffline, Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(isOffline);
        ArgumentNullException.ThrowIfNull(delay);
        _isOffline = isOffline;
        _delay = delay;
    }

    // What the run was built from may be out of date: the connection was away, or many items have gone by.
    private bool _stale;
    private object? _lastClient;

    /// <summary>Raised after every step, so the page can show the progress.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether a run is in progress.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Gets a value indicating whether the user asked the run to stop.</summary>
    public bool StopRequested { get; private set; }

    /// <summary>Gets a value indicating whether the run is waiting for the connection.</summary>
    public bool IsWaiting { get; private set; }

    /// <summary>Gets the number of items handled.</summary>
    public int Completed { get; private set; }

    /// <summary>Gets the number of items of the run.</summary>
    public int Total { get; private set; }

    /// <summary>Gets the localization key of why the run ended early, or null.</summary>
    public string? StoppedKey { get; private set; }

    /// <summary>Lets the request in flight finish and sends no more.</summary>
    public void Stop()
    {
        if (this.IsRunning)
        {
            this.StopRequested = true;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Runs <paramref name="send"/> over <paramref name="items"/> and records how each one ended.</summary>
    /// <param name="items">The items, all pending.</param>
    /// <param name="client">Accessor of the live feature client (changes after a reconnect).</param>
    /// <param name="send">One request.</param>
    /// <param name="hasRight">Whether the caller still holds the permission of the action.</param>
    /// <param name="refusalKey">Localization key of a refusal status.</param>
    /// <param name="prepare">
    /// Called before each request; its flag says the data behind the request may be out of date. A status other than
    /// <see cref="OpStatus.Ok"/> counts as the answer and nothing is sent; a skip key leaves the item untried.
    /// </param>
    /// <param name="ct">Cancelled when the page is left; nothing more is sent.</param>
    public async Task RunAsync<TClient>(
        IReadOnlyList<BulkItem> items,
        Func<TClient?> client,
        Func<TClient, BulkItem, CancellationToken, Task<OpStatus>> send,
        Func<bool> hasRight,
        Func<OpStatus, string> refusalKey,
        Func<BulkItem, bool, CancellationToken, Task<(OpStatus Status, string? SkipKey)>>? prepare = null,
        CancellationToken ct = default)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(hasRight);
        ArgumentNullException.ThrowIfNull(refusalKey);
        if (this.IsRunning)
        {
            return;
        }

        this.IsRunning = true;
        this.StopRequested = false;
        this.StoppedKey = null;
        this.Completed = 0;
        this.Total = items.Count;
        _stale = false;
        _lastClient = null;
        this.Changed?.Invoke();
        try
        {
            for (int i = 0; i < items.Count && this.StoppedKey is null && !this.StopRequested; i++)
            {
                if (i > 0)
                {
                    await _delay(Interval, ct).ConfigureAwait(false);
                }

                if (this.StopRequested)
                {
                    break;
                }

                _stale |= i > 0 && i % RefreshEvery == 0;
                if (!hasRight())
                {
                    this.StoppedKey = "Bulk_Stopped_Right";
                    break;
                }

                await this.RunOneAsync(items[i], client, send, hasRight, refusalKey, prepare, ct).ConfigureAwait(false);
                this.Completed++;
                this.Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            this.StopRequested = true;
        }
        finally
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].State == BulkState.Pending)
                {
                    items[i].State = BulkState.NotTried;
                    items[i].ReasonKey = this.StoppedKey ?? "Bulk_Stopped_User";
                }
            }

            this.IsWaiting = false;
            this.IsRunning = false;
            this.Changed?.Invoke();
        }
    }

    private async Task RunOneAsync<TClient>(
        BulkItem item,
        Func<TClient?> client,
        Func<TClient, BulkItem, CancellationToken, Task<OpStatus>> send,
        Func<bool> hasRight,
        Func<OpStatus, string> refusalKey,
        Func<BulkItem, bool, CancellationToken, Task<(OpStatus Status, string? SkipKey)>>? prepare,
        CancellationToken ct)
        where TClient : class
    {
        // True once a request may have reached the server without its answer reaching us.
        bool unanswered = false;
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                TClient? live = await this.WaitForClientAsync(client, ct).ConfigureAwait(false);
                if (live is null)
                {
                    if (!this.StopRequested)
                    {
                        this.StoppedKey = "Bulk_Stopped_Offline";
                    }

                    break;
                }

                _stale |= _lastClient is not null && !ReferenceEquals(live, _lastClient);
                _lastClient = live;
                OpStatus? status;
                try
                {
                    OpStatus ready = OpStatus.Ok;
                    if (prepare is not null)
                    {
                        (ready, string? skip) = await prepare(item, _stale, ct).ConfigureAwait(false);
                        _stale &= ready != OpStatus.Ok;
                        if (skip is not null)
                        {
                            item.State = unanswered ? BulkState.Unsure : BulkState.NotTried;
                            item.ReasonKey = unanswered ? "Bulk_Reason_Unsure" : skip;
                            return;
                        }
                    }

                    status = ready == OpStatus.Ok ? await send(live, item, ct).ConfigureAwait(false) : ready;
                }
                catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
                {
                    status = RequestRejectionMapper.TryMap(ex, out OpStatus rejected) ? rejected : null;
                }

                if (status == OpStatus.Ok)
                {
                    item.State = BulkState.Done;
                    return;
                }

                if (status == OpStatus.Unauthorized)
                {
                    this.StoppedKey = "Bulk_Stopped_Session";
                    break;
                }

                if (status is not (null or OpStatus.Unavailable or OpStatus.RateLimited))
                {
                    if (status == OpStatus.Forbidden && !hasRight())
                    {
                        this.StoppedKey = "Bulk_Stopped_Right";
                    }

                    // A "conflict" after a lost answer can be our own first request, and a fault can follow the write.
                    bool unknown = unanswered || status == OpStatus.Fault;
                    item.State = unknown ? BulkState.Unsure : BulkState.Refused;
                    item.ReasonKey = unknown ? "Bulk_Reason_Unsure" : refusalKey(status.Value);
                    return;
                }

                unanswered |= status is null;
                // The first request may have been applied: a request built from the old list is built again.
                _stale |= status is null;
                if (attempt >= MaxAttempts || this.StopRequested)
                {
                    item.State = unanswered ? BulkState.Unsure : BulkState.Refused;
                    item.ReasonKey = unanswered ? "Bulk_Reason_Unsure" : ScreenErrors.ForStatus(status!.Value);
                    return;
                }

                await _delay(TimeSpan.FromSeconds(1 << (attempt - 1)), ct).ConfigureAwait(false);
            }

            if (unanswered)
            {
                item.State = BulkState.Unsure;
                item.ReasonKey = "Bulk_Reason_Unsure";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            item.State = BulkState.Unsure;
            item.ReasonKey = "Bulk_Reason_Unsure";
            throw;
        }
    }

    private async Task<TClient?> WaitForClientAsync<TClient>(Func<TClient?> client, CancellationToken ct)
        where TClient : class
    {
        for (int waited = 0; ; waited++)
        {
            TClient? live = client();
            if (live is not null && !_isOffline())
            {
                this.IsWaiting = false;
                return live;
            }

            if (waited >= MaxOfflineSeconds || this.StopRequested)
            {
                return null;
            }

            _stale = true;
            this.IsWaiting = true;
            this.Changed?.Invoke();
            await _delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
    }
}
