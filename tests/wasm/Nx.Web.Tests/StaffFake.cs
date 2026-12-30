// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;

namespace Nx.Web.Tests;

/// <summary>Staff records as the server would keep them: versions, one account per record, pages of the list.</summary>
internal sealed class StaffFake
{
    private readonly Dictionary<Guid, StaffRecordSnapshot> _records = [];

    public StaffFake(IStaffRecordSocketClient client)
    {
        this.Client = client;
        _ = client.ListAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(this.List(call.ArgAt<StaffRecordQuery>(0))));
        _ = client.GetAsync(default, default).ReturnsForAnyArgs(call => Task.FromResult(
            _records.TryGetValue(call.ArgAt<Guid>(0), out StaffRecordSnapshot? record)
                ? (OpStatus.Ok, (StaffRecordSnapshot?)record)
                : (OpStatus.NotFound, null)));
        _ = client.FindByAccountsAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(this.Find(call.ArgAt<Guid[]>(0))));
        _ = client.CreateAsync(default, default!, default).ReturnsForAnyArgs(call =>
        {
            Guid id = call.ArgAt<Guid>(0);

            // A test that sets another answer calls with default arguments while doing so.
            if (call.ArgAt<string?>(1) is { } name)
            {
                _records[id] = Snapshot(id, name);
            }

            return Task.FromResult(OpStatus.Ok);
        });
        _ = client.SetAccountAsync(default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SetAccount(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<Guid>(2))));
        _ = client.SavePersonalAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Personal = call.ArgAt<StaffPersonal>(2) })));
        _ = client.SaveWorkAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Work = call.ArgAt<StaffWork>(2) })));
    }

    public IStaffRecordSocketClient Client { get; }

    public IReadOnlyCollection<StaffRecordSnapshot> Records => _records.Values;

    public StaffRecordSnapshot this[Guid id]
    {
        get => _records[id];
        set => _records[id] = value;
    }

    public static StaffRecordSnapshot Snapshot(Guid id, string name, Guid account = default, string accountName = "")
        => new(id, 1, default, account, accountName, false, false, new StaffPersonal(name), null!, new StaffWork(), null!, null!,
            [], [], [], [], default);

    public StaffRecordSnapshot Add(string name, Guid account = default, string accountName = "")
    {
        StaffRecordSnapshot record = Snapshot(Guid.CreateVersion7(), name, account, accountName);
        _records[record.RecordId] = record;
        return record;
    }

    /// <summary>Somebody else writes the record.</summary>
    public void Change(Guid id, Func<StaffRecordSnapshot, StaffRecordSnapshot> change)
        => _records[id] = change(_records[id]) with { Version = _records[id].Version + 1 };

    private (OpStatus, StaffRecordPage?) List(StaffRecordQuery query)
    {
        StaffRecordRow[] rows =
        [
            .. _records.Values
                .Where(r => r.Personal.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(static r => r.Personal.Name, StringComparer.Ordinal)
                .Select(static r => new StaffRecordRow(
                    r.RecordId, r.Personal.Name, r.Work.EmployeeCode, r.Work.Position, r.Work.Department, r.Work.StartDate, 0,
                    r.AccountMemberId != Guid.Empty, 0, r.Missing)),
        ];
        return (OpStatus.Ok, new StaffRecordPage(default, rows, false, string.Empty, Guid.Empty));
    }

    private (OpStatus, IReadOnlyList<StaffAccountRecord>) Find(Guid[] accounts)
        => (OpStatus.Ok, [.. _records.Values.Where(r => accounts.Contains(r.AccountMemberId)).Select(static r => new StaffAccountRecord(r.AccountMemberId, r.RecordId))]);

    private OpStatus SetAccount(Guid id, long version, Guid account)
    {
        if (account != Guid.Empty && _records.Values.Any(r => r.RecordId != id && r.AccountMemberId == account))
        {
            return OpStatus.Conflict;
        }

        return this.Save(id, version, r => r with { AccountMemberId = account, AccountName = account == Guid.Empty ? string.Empty : "Account" });
    }

    private OpStatus Save(Guid id, long version, Func<StaffRecordSnapshot, StaffRecordSnapshot> change)
    {
        if (!_records.TryGetValue(id, out StaffRecordSnapshot? record))
        {
            return OpStatus.NotFound;
        }

        if (record.Version != version)
        {
            return OpStatus.Stale;
        }

        _records[id] = change(record) with { Version = version + 1 };
        return OpStatus.Ok;
    }
}
