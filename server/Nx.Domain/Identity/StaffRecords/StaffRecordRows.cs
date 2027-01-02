// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>A contract, or an annex when <see cref="ContractId"/> names one.</summary>
public sealed record StaffContractRow(
    Guid Id,
    Guid? ContractId,
    StaffContractType Type,
    string Number,
    DateOnly SigningDate,
    DateOnly? Expiry);

/// <summary>A pay row; the salary is ciphertext.</summary>
public sealed record StaffPayRowRecord(Guid Id, DateOnly EffectiveDate, byte[]? Salary, string PayGrade);

/// <summary>An event; printing it gives the id only.</summary>
public sealed record StaffEventRow(Guid Id, StaffEventKind Kind, DateOnly Date, string Text)
{
    /// <summary>The id only, never the text.</summary>
    public override string ToString() => $"{nameof(StaffEventRow)} {this.Id}";
}

/// <summary>Days off and overtime hours of one year, in tenths.</summary>
public sealed record StaffYearRow(Guid Id, int Year, int DaysOffTenths, int OvertimeTenths);

/// <summary>One row to add, correct or delete.</summary>
public sealed record StaffRowWrite(
    StaffRowKind Kind,
    Guid RowId,
    bool Delete = false,
    StaffContractRow? Contract = null,
    StaffPayRowRecord? Pay = null,
    StaffEventRow? Event = null,
    StaffYearRow? Year = null);
