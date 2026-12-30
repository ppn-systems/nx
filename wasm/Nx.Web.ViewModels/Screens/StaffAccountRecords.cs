// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>What is known about the staff record of one account.</summary>
public enum StaffAccountState
{
    /// <summary>Not answered or the request failed: never read as "none".</summary>
    Unknown = 0,

    /// <summary>The server answered that the account has no record.</summary>
    None,

    /// <summary>The account has a record.</summary>
    Linked,
}

/// <summary>
/// Which of a set of accounts have a staff record, asked for in parts of the most one request takes, one after the other.
/// </summary>
public sealed class StaffAccountRecords
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Dictionary<Guid, Guid> _records = [];
    private readonly HashSet<Guid> _answered = [];
    private readonly HashSet<Guid> _failed = [];
    private readonly HashSet<Guid> _queued = [];
    private readonly Queue<Guid> _waiting = [];
    private int _generation;
    private Task _running = Task.CompletedTask;

    /// <summary>Initializes an empty set.</summary>
    public StaffAccountRecords(Func<IStaffRecordSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Raised after an answer or a failure.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether an account asked for is still unknown because its request failed.</summary>
    public bool HasFailures => _failed.Count > 0;

    /// <summary>Gets a value indicating whether a request is on its way.</summary>
    public bool IsLoading => _queued.Count > 0;

    /// <summary>Returns what is known about <paramref name="accountId"/>.</summary>
    public StaffAccountState StateOf(Guid accountId)
        => _records.ContainsKey(accountId) ? StaffAccountState.Linked
            : _answered.Contains(accountId) ? StaffAccountState.None
            : StaffAccountState.Unknown;

    /// <summary>Returns the record of <paramref name="accountId"/>, or empty.</summary>
    public Guid RecordOf(Guid accountId) => _records.GetValueOrDefault(accountId);

    /// <summary>Asks for the accounts that were not asked for yet; a failed one waits for <see cref="RetryAsync"/>.</summary>
    public Task EnsureAsync(IEnumerable<Guid> accountIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        if (!_can(AdminPermissions.StaffRecordRead))
        {
            return Task.CompletedTask;
        }

        foreach (Guid id in accountIds)
        {
            if (id != Guid.Empty && !_answered.Contains(id) && !_failed.Contains(id) && _queued.Add(id))
            {
                _waiting.Enqueue(id);
            }
        }

        if (_running.IsCompleted && _waiting.Count > 0)
        {
            _running = this.RunAsync(ct);
        }

        return _running;
    }

    /// <summary>Asks again for the accounts whose request failed.</summary>
    public Task RetryAsync(CancellationToken ct = default)
    {
        Guid[] failed = [.. _failed];
        _failed.Clear();
        return this.EnsureAsync(failed, ct);
    }

    /// <summary>Drops everything; an answer on its way is not applied.</summary>
    public void Clear()
    {
        _generation++;
        _records.Clear();
        _answered.Clear();
        _failed.Clear();
        _queued.Clear();
        _waiting.Clear();
        _running = Task.CompletedTask;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        int generation = _generation;
        while (generation == _generation && _waiting.Count > 0 && _can(AdminPermissions.StaffRecordRead))
        {
            Guid[] part = [.. Enumerable.Range(0, Math.Min(_waiting.Count, FindStaffRecordsByAccount.MaxAccountMemberIds)).Select(_ => _waiting.Dequeue())];
            OpStatus status = OpStatus.Unavailable;
            IReadOnlyList<StaffAccountRecord> found = [];
            try
            {
                if (_client() is { } client)
                {
                    (status, found) = await client.FindByAccountsAsync(part, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                status = OpStatus.Unavailable;
            }

            if (generation != _generation)
            {
                return;
            }

            _queued.ExceptWith(part);
            if (status == OpStatus.Ok && found is not null)
            {
                _answered.UnionWith(part);
                foreach (StaffAccountRecord record in found)
                {
                    _records[record.AccountMemberId] = record.RecordId;
                }
            }
            else
            {
                _failed.UnionWith(part);
            }

            this.Changed?.Invoke();
        }
    }
}
