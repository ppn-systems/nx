// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Omnichannel.Messages;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>The shared quick reply being created or edited.</summary>
public sealed class QuickReplyDraft
{
    /// <summary>Gets or sets the reply as it was when the editor opened; null for a new one.</summary>
    public QuickReplySnapshot? Original { get; set; }

    private string _shortcut = string.Empty;
    private string _title = string.Empty;
    private bool _shortcutTyped;

    /// <summary>Gets or sets the typed shortcut. Once set, it no longer follows the title.</summary>
    public string Shortcut
    {
        get => _shortcut;
        set
        {
            _shortcut = value;
            _shortcutTyped = true;
        }
    }

    /// <summary>Gets or sets the typed title. A new reply's short code follows it until the member writes one.</summary>
    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            if (!_shortcutTyped && this.Original is null)
            {
                _shortcut = QuickRepliesScreen.ShortcutFor(value);
            }
        }
    }

    /// <summary>Gets or sets the typed text.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Gets or sets the position in the list (lower comes first).</summary>
    public int SortOrder { get; set; }

    /// <summary>Gets the number of files the reply carries; they are sent back unchanged.</summary>
    public int AttachmentCount => this.Original?.AttachmentObjectIds.Count ?? 0;
}
