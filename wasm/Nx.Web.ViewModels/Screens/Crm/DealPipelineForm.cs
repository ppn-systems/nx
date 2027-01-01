// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The pipeline being created or edited.</summary>
public sealed class DealPipelineForm
{
    /// <summary>Gets or sets the pipeline as it was when the editor opened; null for a new one.</summary>
    public DealPipelineSnapshot? Original { get; set; }

    /// <summary>Gets the id sent to the server; empty creates.</summary>
    public Guid PipelineId => this.Original?.PipelineId ?? Guid.Empty;

    /// <summary>Gets or sets the typed name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether a new one is the member's own. It cannot be changed later.</summary>
    public bool Personal { get; set; }

    /// <summary>Gets or sets a value indicating whether every member may use a shared one.</summary>
    public bool ForEverybody { get; set; } = true;

    /// <summary>Gets the members who may use a shared one that is not for everybody.</summary>
    public List<Guid> MemberIds { get; } = [];

    /// <summary>Gets a value indicating whether it is, or will be, a member's own.</summary>
    public bool IsOwn => this.Original is { } original ? original.OwnerMemberId != Guid.Empty : this.Personal;
}
