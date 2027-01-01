// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Omnichannel;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The step of a deal being created or edited.</summary>
public sealed class DealStageDraft
{
    /// <summary>Gets or sets the step as it was when the editor opened; null for a new step.</summary>
    public DealStageSnapshot? Original { get; set; }

    /// <summary>Gets or sets the pipeline the step belongs to, or joins.</summary>
    public Guid PipelineId { get; set; }

    /// <summary>Gets the id sent to the server; empty creates a step.</summary>
    public Guid StageId => this.Original?.StageId ?? Guid.Empty;

    /// <summary>Gets or sets the typed name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the colour. An untouched colour from outside the palette is sent back unchanged.</summary>
    public uint ColorArgb { get; set; } = TagColor.Palette[0].Argb;
}
