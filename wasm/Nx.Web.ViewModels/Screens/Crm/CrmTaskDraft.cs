// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>What is typed in the task form.</summary>
public sealed class CrmTaskDraft
{
    /// <summary>Gets or sets a value indicating whether an open task is being given another time.</summary>
    public bool IsMove { get; init; }

    /// <summary>Gets the task the form was opened on, when it moves one.</summary>
    public Guid TaskId { get; init; }

    /// <summary>Gets that task's version when the form was opened.</summary>
    public long Version { get; init; }

    /// <summary>Gets or sets the kind of task.</summary>
    public FollowUpKind Kind { get; set; } = FollowUpKind.Call;

    /// <summary>Gets or sets the note.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets the due time as the input holds it.</summary>
    public string Due { get; set; } = string.Empty;

    /// <summary>Gets or sets who is to do it; empty is the member.</summary>
    public Guid MemberId { get; set; }
}
