// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>The people as the server would keep them: records with versions, accounts, one account per record.</summary>
internal sealed partial class FakeStaffRecords
{
    private readonly Dictionary<Guid, StaffRecordSnapshot> _records = [];

    public FakeStaffRecords(IStaffRecordSocketClient client)
    {
        this.Client = client;
        _ = client.ListPeopleAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(this.List(call.ArgAt<PeopleQuery>(0))));
        _ = client.GetAsync(default, default).ReturnsForAnyArgs(call => Task.FromResult(
            _records.TryGetValue(call.ArgAt<Guid>(0), out StaffRecordSnapshot? record)
                ? (OpStatus.Ok, (StaffRecordSnapshot?)record)
                : (OpStatus.NotFound, null)));
        _ = client.CreateAsync(default, default!, default!, default).ReturnsForAnyArgs(call =>
        {
            Guid id = call.ArgAt<Guid>(0);

            // A test that sets another answer calls with default arguments while doing so.
            if (call.ArgAt<string?>(1) is { } name && !_records.ContainsKey(id))
            {
                StaffRecordSnapshot record = Snapshot(id, name);
                _records[id] = record with { Personal = record.Personal with { Email = call.ArgAt<string>(2) } };
            }

            return Task.FromResult(OpStatus.Ok);
        });
        _ = client.EnsureRecordAsync(default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Ensure(call.ArgAt<Guid>(0), call.ArgAt<Guid>(1))));
        _ = client.GiveSignInAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Give(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<SignInGrant?>(2))));
        _ = client.MergeAsync(default, default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Merge(call.ArgAt<Guid>(0), call.ArgAt<Guid>(2))));
        _ = client.SetAccountAsync(default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SetAccount(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<Guid>(2))));
        _ = client.SavePersonalAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Personal = call.ArgAt<StaffPersonal>(2) })));
        _ = client.SaveWorkAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Work = call.ArgAt<StaffWork>(2) })));
        this.Details(client);
        this.Reminders(client);
    }

    public IStaffRecordSocketClient Client { get; }

    public IReadOnlyCollection<StaffRecordSnapshot> Records => _records.Values;

    /// <summary>Gets the accounts; one without a record is in the list too.</summary>
    public List<AdminMemberSnapshot> Accounts { get; } = [];

    /// <summary>Gets the picture an account set, by account.</summary>
    public Dictionary<Guid, Guid> Pictures { get; } = [];

    /// <summary>Gets or sets how many people one page of the list holds.</summary>
    public int PageSize { get; set; } = int.MaxValue;

    /// <summary>Gets or sets a value indicating whether the caller has the administrative list right.</summary>
    public bool Administers { get; set; } = true;

    public StaffRecordSnapshot this[Guid id]
    {
        get => _records[id];
        set => _records[id] = value;
    }

    public static StaffRecordSnapshot Snapshot(Guid id, string name, Guid account = default, string accountName = "")
        => new(id, 1, StaffProtectionState.Available, account, accountName, true, false, new StaffPersonal(name), new StaffPapers(default, false, 0, string.Empty, 0),
            new StaffWork(), new StaffPayInsurance(default, 0, false, string.Empty, false), new StaffLeaving(),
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

    public void Remove(Guid id) => _ = _records.Remove(id);

    /// <summary>
    /// Answers a numbered page the way the server does: the rows of that page, how many match, and the departments of the
    /// records. A question without a page is answered as before.
    /// </summary>
    public void ServeNumbered()
        => _ = this.Client.Configure().ListPeopleAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult(this.Numbered(call.ArgAt<PeopleQuery>(0))));

    private (OpStatus, PeoplePage?) Numbered(PeopleQuery query)
    {
        (OpStatus status, PeoplePage? all) = this.List(query);
        if (query.Page == 0 || all is null)
        {
            return (status, all);
        }

        List<PersonRow> matching =
        [
            .. all.People
                .Where(r => query.Department.Length == 0 || r.Department == query.Department)
                .Where(r => query.AccountIds.Count == 0 || query.AccountIds.Contains(r.AccountMemberId)),
        ];
        return (status, new PeoplePage(all.Protection, [.. matching.Skip((query.Page - 1) * query.Limit).Take(query.Limit)], null)
        {
            Total = new PagedTotal(matching.Count, false),
            Departments = [.. _records.Values.Select(static r => r.Work.Department).Where(static d => d.Length > 0).Distinct()],
        });
    }

    private (OpStatus, PeoplePage?) List(PeopleQuery query)
    {
        List<PersonRow> rows =
        [
            .. _records.Values.Select(r => this.Row(r.RecordId, r.AccountMemberId, r.Personal.Name, r.Personal.Email, r.Work, r.Leaving.Date)),
            .. this.Accounts
                .Where(a => _records.Values.All(r => r.AccountMemberId != a.MemberId))
                .Select(a => this.Row(Guid.Empty, a.MemberId, a.DisplayName, string.Empty, new StaffWork(), 0)),
        ];
        rows = [.. rows
            .Where(r => query.RecordId == Guid.Empty || r.RecordId == query.RecordId)
            .Where(r => query.AccountMemberId == Guid.Empty || r.AccountMemberId == query.AccountMemberId)
            .Where(r => r.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
                || r.AccountEmail.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
                || r.ContactEmail.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static r => r.Name, StringComparer.Ordinal)];
        int from = query?.After is { } after ? rows.FindIndex(r => r.RecordId == after.RecordId && r.AccountMemberId == after.AccountId) + 1 : 0;
        List<PersonRow> page = [.. rows.Skip(from).Take(this.PageSize)];
        PeopleCursor? next = from + page.Count < rows.Count ? new PeopleCursor(page[^1].Name, page[^1].RecordId, page[^1].AccountMemberId) : null;
        return (OpStatus.Ok, new PeoplePage(StaffProtectionState.Available, page, next));
    }

    private PersonRow Row(Guid recordId, Guid accountId, string name, string email, StaffWork work, int leaving)
    {
        AdminMemberSnapshot? account = this.Accounts.FirstOrDefault(a => a.MemberId == accountId);
        return new PersonRow(
            recordId, accountId, name, account?.DisplayName ?? string.Empty, account?.Email ?? string.Empty, email,
            work.EmployeeCode, work.Position, work.Department, leaving, 0, default, this.Administers ? account : null,
            this.Pictures.GetValueOrDefault(accountId));
    }

    private (OpStatus, Guid) Ensure(Guid account, Guid id)
    {
        if (_records.Values.FirstOrDefault(r => r.AccountMemberId == account) is { } present)
        {
            return (OpStatus.Ok, present.RecordId);
        }

        string name = this.Accounts.FirstOrDefault(a => a.MemberId == account)?.DisplayName ?? "Account";
        _records[id] = Snapshot(id, name, account, name);
        return (OpStatus.Ok, id);
    }

    private GiveSignInOutcome Give(Guid id, long version, SignInGrant? grant)
    {
        if (grant is null)
        {
            return new GiveSignInOutcome(OpStatus.Ok, Guid.Empty, 0);
        }

        if (!_records.TryGetValue(id, out StaffRecordSnapshot? record))
        {
            return new GiveSignInOutcome(OpStatus.NotFound, Guid.Empty, 0);
        }

        if (record.AccountMemberId != Guid.Empty || this.Accounts.Any(a => a.Email == grant.Email))
        {
            return new GiveSignInOutcome(OpStatus.Conflict, Guid.Empty, 0);
        }

        if (record.Version != version)
        {
            return new GiveSignInOutcome(OpStatus.Stale, Guid.Empty, 0);
        }

        Guid account = Guid.CreateVersion7();
        this.Accounts.Add(new AdminMemberSnapshot(account, grant.DisplayName, grant.Email, MemberStatus.Active, false, [], 0, 1, 0));
        _records[id] = record with { AccountMemberId = account, AccountName = grant.DisplayName, Version = version + 1 };
        return new GiveSignInOutcome(OpStatus.Ok, account, 0);
    }

    // The entry with more than a name stays; a record only here never has more, so the first one does.
    private (OpStatus, Guid) Merge(Guid first, Guid second)
    {
        if (!_records.TryGetValue(first, out StaffRecordSnapshot? a) || !_records.TryGetValue(second, out StaffRecordSnapshot? b))
        {
            return (OpStatus.NotFound, Guid.Empty);
        }

        _ = _records.Remove(second);
        if (a.AccountMemberId == Guid.Empty)
        {
            _records[first] = a with { AccountMemberId = b.AccountMemberId, AccountName = b.AccountName, Version = a.Version + 1 };
        }

        return (OpStatus.Ok, first);
    }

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
