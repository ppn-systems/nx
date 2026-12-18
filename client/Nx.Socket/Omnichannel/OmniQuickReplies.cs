// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel;

/// <summary>Immutable copy of one quick reply. Topic and attachment ids are carried so an edit can echo them back unchanged.</summary>
public sealed record OmniQuickReplySnapshot(
    Guid Id,
    QuickReplyScope Scope,
    Guid OwnerMemberId,
    Guid TopicId,
    string Shortcut,
    string Title,
    string Body,
    bool SendImmediately,
    int SortOrder,
    long UpdatedAtUnixMs,
    IReadOnlyList<Guid> AttachmentObjectIds);

/// <summary>Client outcome of <c>ListQuickReplies</c>.</summary>
public sealed record ListOmniQuickRepliesOutcome(OpStatus Status, IReadOnlyList<OmniQuickReplySnapshot> QuickReplies)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertQuickReply</c>.</summary>
public sealed record UpsertOmniQuickReplyOutcome(OpStatus Status, Guid Id)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
