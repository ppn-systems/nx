// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Workspace;

/// <summary>How one account chose to see its customers section. Ids only.</summary>
public sealed record CustomerViewChoice
{
    /// <summary>Whether the section was last a board rather than a list; <see langword="null"/> until chosen.</summary>
    public bool? Board { get; init; }

    /// <summary>Whether the section was last the list of all customers.</summary>
    public bool Book { get; init; }

    /// <summary>The pipeline the section shows; <see cref="Guid.Empty"/> when none was chosen.</summary>
    public Guid PipelineId { get; init; }

    /// <summary>Whether the list of customers shows that one pipeline rather than all of them.</summary>
    public bool OnePipelineList { get; init; }
}
