// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace.Notices;

/// <summary>One running announcement as the banner and the settings list show it.</summary>
public sealed class AnnouncementItemViewModel
{
    internal AnnouncementItemViewModel(AnnouncementItem item, string endsFormat)
    {
        this.Item = item;
        this.Spans = MessageRichTextTokenizer.TokenizeLinks(item.Body);
        this.EndsText = string.Format(
            CultureInfo.CurrentCulture,
            endsFormat,
            item.EndsAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture));
    }

    internal AnnouncementItem Item { get; }

    /// <summary>Gets the title.</summary>
    public string Title => this.Item.Title;

    /// <summary>Gets a value indicating whether there is any text under the title.</summary>
    public bool HasBody => this.Item.Body.Length > 0;

    /// <summary>Gets the text, with its links marked; a link opens only when pressed.</summary>
    public IReadOnlyList<MessageTextSpan> Spans { get; }

    /// <summary>Gets a value indicating whether it is marked important.</summary>
    public bool IsImportant => this.Item.IsImportant;

    /// <summary>Gets the line that says until when it is shown.</summary>
    public string EndsText { get; }
}
