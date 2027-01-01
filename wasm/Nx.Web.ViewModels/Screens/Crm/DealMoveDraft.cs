// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>A deal about to move to another pipeline, as the dialog holds it.</summary>
public sealed class DealMoveDraft
{
    /// <summary>Initializes the draft of <paramref name="deal"/>.</summary>
    public DealMoveDraft(string name, DealSnapshot deal)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(deal);
        this.Name = name;
        this.Deal = deal;
    }

    /// <summary>Gets the name of the customer.</summary>
    public string Name { get; }

    /// <summary>Gets or sets the deal as it was when the dialog opened, or as a refused write found it.</summary>
    public DealSnapshot Deal { get; set; }

    /// <summary>Gets or sets the chosen pipeline; empty takes the first one offered.</summary>
    public Guid PipelineId { get; set; }

    /// <summary>Gets or sets the chosen step; empty takes the first one of the pipeline.</summary>
    public Guid StageId { get; set; }
}
