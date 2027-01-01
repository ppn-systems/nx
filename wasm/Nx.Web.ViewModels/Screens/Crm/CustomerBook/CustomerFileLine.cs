// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.People.Bulk;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>What became of one line of a file of customers.</summary>
public enum CustomerFileLineState
{
    /// <summary>Not sent yet, or sent without an answer.</summary>
    Waiting,

    /// <summary>The customer was added.</summary>
    Added,

    /// <summary>A customer holds the number.</summary>
    NumberInUse,

    /// <summary>The line cannot be added.</summary>
    Invalid,
}

/// <summary>One customer line of a file. Personal data: held in memory only.</summary>
public sealed class CustomerFileLine
{
    internal CustomerFileLine(int line, IReadOnlyList<string> cells, NewCustomerDraft? customer, ImportProblem? problem)
    {
        this.Line = line;
        this.Cells = cells;
        this.Customer = customer;
        this.Problem = problem;
        this.State = problem is null ? CustomerFileLineState.Waiting : CustomerFileLineState.Invalid;
    }

    /// <summary>Gets the line of the file.</summary>
    public int Line { get; }

    /// <summary>Gets the id made for the line. It stays when the line is sent again, so it is written once.</summary>
    public Guid Id { get; } = Guid.CreateVersion7();

    /// <summary>Gets name, phone, birthday, e-mail and gender as the file has them.</summary>
    public IReadOnlyList<string> Cells { get; }

    /// <summary>Gets what is sent, or null for a line with a problem.</summary>
    public NewCustomerDraft? Customer { get; }

    /// <summary>Gets why the line is not sent, or null.</summary>
    public ImportProblem? Problem { get; }

    /// <summary>Gets what became of the line.</summary>
    public CustomerFileLineState State { get; internal set; }
}
