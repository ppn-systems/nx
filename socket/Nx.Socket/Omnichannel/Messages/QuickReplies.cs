// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;

namespace Nx.Socket.Omnichannel.Messages;

/// <summary>Immutable copy of one quick reply. Attachment ids are carried so an edit can echo them back unchanged.</summary>
public sealed record QuickReplySnapshot(
    Guid Id,
    QuickReplyScope Scope,
    Guid OwnerMemberId,
    string Shortcut,
    string Title,
    string Body,
    bool SendImmediately,
    int SortOrder,
    long UpdatedAtUnixMs,
    IReadOnlyList<Guid> AttachmentObjectIds);

/// <summary>Client outcome of <c>ListQuickReplies</c>.</summary>
public sealed record ListQuickRepliesOutcome(OpStatus Status, IReadOnlyList<QuickReplySnapshot> QuickReplies)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertQuickReplyTemplate</c>.</summary>
public sealed record UpsertQuickReplyTemplateOutcome(OpStatus Status, Guid Id)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
