// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>The shared quick reply being created or edited.</summary>
public sealed class QuickReplyDraft
{
    /// <summary>Gets or sets the reply as it was when the editor opened; null for a new one.</summary>
    public QuickReplySnapshot? Original { get; set; }

    /// <summary>Gets or sets the typed shortcut.</summary>
    public string Shortcut { get; set; } = string.Empty;

    /// <summary>Gets or sets the typed title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the typed text.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Gets or sets the "send at once" mark.</summary>
    public bool SendImmediately { get; set; }

    /// <summary>Gets or sets the position in the list (lower comes first).</summary>
    public int SortOrder { get; set; }

    /// <summary>Gets the number of files the reply carries; they are sent back unchanged.</summary>
    public int AttachmentCount => this.Original?.AttachmentObjectIds.Count ?? 0;
}
