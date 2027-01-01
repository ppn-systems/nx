// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.Tests.StaffRecords;

// Protected values, the rows of a record, deleting it and the term of keeping.
internal sealed partial class FakeStaffRecords
{
    private readonly Dictionary<(Guid Record, StaffProtectedField Field), string> _secrets = [];
    private readonly Dictionary<Guid, long> _salaries = [];

    /// <summary>Gets or sets a value indicating whether a legal hold refuses whatever removes something.</summary>
    public bool Held { get; set; }

    /// <summary>Gets the salary rows the server cannot read any more.</summary>
    public HashSet<Guid> Unreadable { get; } = [];

    public int Retention { get; set; }

    /// <summary>Enters a protected value of a record as if it had been saved before.</summary>
    public void Enter(Guid id, StaffProtectedField field, string value)
    {
        _secrets[(id, field)] = value;
        this.Change(id, r => field switch
        {
            StaffProtectedField.IdNumber => r with { Papers = r.Papers with { HasIdNumber = true } },
            StaffProtectedField.TaxCode => r with { PayInsurance = r.PayInsurance with { HasTaxCode = true } },
            StaffProtectedField.AccountNumber => r with { PayInsurance = r.PayInsurance with { HasAccountNumber = true } },
            StaffProtectedField.Salary or StaffProtectedField.NotGiven or _ => r,
        });
    }

    public Guid EnterSalary(Guid id, long amount, int date = 20260101)
    {
        Guid row = Guid.CreateVersion7();
        _salaries[row] = amount;
        this.Change(id, r => r with { Pay = [.. r.Pay, new StaffPayRow(row, date, true, string.Empty)] });
        return row;
    }

    public string? Secret(Guid id, StaffProtectedField field) => _secrets.TryGetValue((id, field), out string? value) ? value : null;

    public long? Salary(Guid row) => _salaries.TryGetValue(row, out long amount) ? amount : null;

    public StaffRevealOutcome Reveal(Guid id, StaffProtectedField field)
    {
        if (!_records.TryGetValue(id, out StaffRecordSnapshot? record))
        {
            return new StaffRevealOutcome(OpStatus.NotFound, string.Empty, []);
        }

        if (field == StaffProtectedField.Salary)
        {
            return new StaffRevealOutcome(OpStatus.Ok, string.Empty, [.. record.Pay.Where(static p => p.HasSalary).Select(p =>
                new StaffSalary(p.RowId, this.Unreadable.Contains(p.RowId) ? 0 : _salaries.GetValueOrDefault(p.RowId), !this.Unreadable.Contains(p.RowId)))]);
        }

        return this.Secret(id, field) is { } value
            ? new StaffRevealOutcome(OpStatus.Ok, value, [])
            : new StaffRevealOutcome(OpStatus.NotFound, string.Empty, []);
    }

    private void Details(IStaffRecordSocketClient client)
    {
        _ = client.SavePapersAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SavePapers(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffPapersEdit>(2))));
        _ = client.SavePayInsuranceAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SaveInsurance(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffPayInsuranceEdit>(2))));
        _ = client.SaveLeavingAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SaveLeaving(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffLeaving>(2))));
        _ = client.SaveContractAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Contracts = Put(r.Contracts, call.ArgAt<StaffContract>(2), static x => x.RowId) })));
        _ = client.SavePayAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SavePay(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffPayEdit>(2))));
        _ = client.SaveEventAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Save(call.ArgAt<Guid>(0), call.ArgAt<long>(1), r => r with { Events = Put(r.Events, call.ArgAt<StaffEvent>(2), static x => x.RowId) })));
        _ = client.SaveYearAsync(default, default, default!, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.SaveYear(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffYear>(2))));
        _ = client.DeleteRowAsync(default, default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.DeleteRow(call.ArgAt<Guid>(0), call.ArgAt<long>(1), call.ArgAt<StaffRowKind>(2), call.ArgAt<Guid>(3))));
        _ = client.RevealAsync(default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Reveal(call.ArgAt<Guid>(0), call.ArgAt<StaffProtectedField>(1))));
        _ = client.DeleteAsync(default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
            this.Delete(call.ArgAt<Guid>(0), call.ArgAt<long>(1))));
        _ = client.GetRetentionAsync(default).ReturnsForAnyArgs(_ => Task.FromResult((OpStatus.Ok, this.Retention)));
        _ = client.SetRetentionAsync(default, default).ReturnsForAnyArgs(call =>
        {
            this.Retention = call.ArgAt<int>(0);
            return Task.FromResult(OpStatus.Ok);
        });
    }

    private static List<T> Put<T>(IReadOnlyList<T> rows, T row, Func<T, Guid> id)
        => [.. rows.Where(r => id(r) != id(row)), row];

    private bool Apply(Guid id, StaffProtectedField field, StaffSecretEdit edit, bool entered)
    {
        if (edit.Action == StaffValueAction.Set)
        {
            _secrets[(id, field)] = edit.Value;
            return true;
        }

        if (edit.Action == StaffValueAction.Clear)
        {
            _ = _secrets.Remove((id, field));
            return false;
        }

        return entered;
    }

    private OpStatus SavePapers(Guid id, long version, StaffPapersEdit edit)
        => this.Save(id, version, r => r with
        {
            Papers = new StaffPapers(
                edit.Kind, this.Apply(id, StaffProtectedField.IdNumber, edit.IdNumber, r.Papers.HasIdNumber), edit.IssueDate, edit.IssuePlace, edit.Expiry),
        });

    private OpStatus SaveInsurance(Guid id, long version, StaffPayInsuranceEdit edit)
        => this.Held && edit.TaxCode.Action == StaffValueAction.Clear ? OpStatus.Conflict : this.Save(id, version, r => r with
        {
            PayInsurance = new StaffPayInsurance(
                edit.SocialInsurance,
                edit.SocialInsuranceSince,
                this.Apply(id, StaffProtectedField.TaxCode, edit.TaxCode, r.PayInsurance.HasTaxCode),
                edit.Bank,
                this.Apply(id, StaffProtectedField.AccountNumber, edit.AccountNumber, r.PayInsurance.HasAccountNumber)),
        });

    private OpStatus SaveLeaving(Guid id, long version, StaffLeaving leaving)
        => this.Held && leaving.Date == 0 ? OpStatus.Conflict : this.Save(id, version, r => r with { Leaving = leaving });

    private OpStatus SavePay(Guid id, long version, StaffPayEdit edit)
        => this.Save(id, version, r =>
        {
            bool had = r.Pay.FirstOrDefault(p => p.RowId == edit.RowId)?.HasSalary == true;
            if (edit.SalaryAction == StaffValueAction.Set)
            {
                _salaries[edit.RowId] = edit.Salary;
            }

            bool has = edit.SalaryAction == StaffValueAction.Set || (edit.SalaryAction == StaffValueAction.Keep && had);
            return r with { Pay = Put(r.Pay, new StaffPayRow(edit.RowId, edit.EffectiveDate, has, edit.PayGrade), static x => x.RowId) };
        });

    private OpStatus SaveYear(Guid id, long version, StaffYear year)
        => _records.TryGetValue(id, out StaffRecordSnapshot? record) && record.Years.Any(y => y.Year == year.Year && y.RowId != year.RowId)
            ? OpStatus.Conflict
            : this.Save(id, version, r => r with { Years = Put(r.Years, year, static x => x.RowId) });

    private OpStatus DeleteRow(Guid id, long version, StaffRowKind kind, Guid row)
    {
        if (this.Held)
        {
            return OpStatus.Conflict;
        }

        return this.Save(id, version, r => kind switch
        {
            StaffRowKind.Contract => r with { Contracts = [.. r.Contracts.Where(x => x.RowId != row && x.ContractRowId != row)] },
            StaffRowKind.Pay => r with { Pay = [.. r.Pay.Where(x => x.RowId != row)] },
            StaffRowKind.Event => r with { Events = [.. r.Events.Where(x => x.RowId != row)] },
            StaffRowKind.Year => r with { Years = [.. r.Years.Where(x => x.RowId != row)] },
            StaffRowKind.NotGiven or _ => r,
        });
    }

    private OpStatus Delete(Guid id, long version)
    {
        if (!_records.TryGetValue(id, out StaffRecordSnapshot? record))
        {
            return OpStatus.NotFound;
        }

        if (this.Held)
        {
            return OpStatus.Conflict;
        }

        if (record.Version != version)
        {
            return OpStatus.Stale;
        }

        _ = _records.Remove(id);
        return OpStatus.Ok;
    }
}
