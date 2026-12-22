// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;

namespace Nx.UI.Core.Models;

/// <summary>
/// A canned omnichannel reply triggered by a <c>/shortcut</c>.
/// </summary>
/// <param name="Id">Server identifier.</param>
/// <param name="Scope">Organization-shared or personal.</param>
/// <param name="Shortcut">Slash shortcut.</param>
/// <param name="Title">Display title.</param>
/// <param name="Content">Reply body.</param>
/// <param name="IsMine">Whether the signed-in member owns the reply (personal) or may edit it.</param>
public sealed record QuickReplyTemplate(
    Guid Id,
    QuickReplyScope Scope,
    string Shortcut,
    string Title,
    string Content,
    bool IsMine)
{
    /// <summary>Initializes a personal template with a new id (offline showcase seed).</summary>
    public QuickReplyTemplate(string shortcut, string title, string content)
        : this(Guid.CreateVersion7(), QuickReplyScope.Personal, shortcut, title, content, true)
    {
    }
}

/// <summary>Typed outcome of loading quick replies.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Templates">Templates; the last known list (possibly empty) when the load failed.</param>
public sealed record LoadQuickRepliesResult(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates);
