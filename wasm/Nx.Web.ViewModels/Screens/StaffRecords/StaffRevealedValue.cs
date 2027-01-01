// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>A protected value that is on the page for a short while; in memory only.</summary>
public sealed class StaffRevealedValue
{
    internal StaffRevealedValue(StaffProtectedField field, string value, IReadOnlyList<StaffSalary> salaries, long version, long answeredAt)
    {
        this.Field = field;
        this.Value = value;
        this.Salaries = salaries;
        this.Version = version;
        this.AnsweredAt = answeredAt;
    }

    /// <summary>Gets which value it is.</summary>
    public StaffProtectedField Field { get; }

    /// <summary>Gets the text of a number; empty for the salaries.</summary>
    public string Value { get; }

    /// <summary>Gets the salaries; empty for a number.</summary>
    public IReadOnlyList<StaffSalary> Salaries { get; }

    internal long Version { get; }

    internal long AnsweredAt { get; }

    /// <summary>Never prints a value.</summary>
    public override string ToString() => this.Field.ToString();
}
