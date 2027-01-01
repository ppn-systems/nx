// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Omnichannel.Conversations;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>The tag being created or edited.</summary>
public sealed class TagDraft
{
    /// <summary>Gets or sets the tag as it was when the editor opened; null for a new tag.</summary>
    public TagSnapshot? Original { get; set; }

    /// <summary>Gets the id sent to the server; empty creates a tag.</summary>
    public Guid TagId => this.Original?.TagId ?? Guid.Empty;

    /// <summary>Gets or sets the typed name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the colour. An untouched colour from outside the palette is sent back unchanged.</summary>
    public uint ColorArgb { get; set; } = TagColor.Palette[0].Argb;
}
