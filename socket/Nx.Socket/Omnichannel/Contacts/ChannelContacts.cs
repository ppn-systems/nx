// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>Immutable copy of a contact profile (identities are not surfaced).</summary>
public sealed record ChannelContactSnapshot(
    Guid ContactId,
    string DisplayName,
    string Phone);

/// <summary>Client outcome of <c>GetContact</c>.</summary>
public sealed record GetChannelContactOutcome(OpStatus Status, ChannelContactSnapshot? Contact)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Another contact with the same phone number, and the newest conversation of it that the caller may see.</summary>
public sealed record PhoneDuplicateSnapshot(
    Guid ContactId,
    string DisplayName,
    Guid ConversationId,
    Guid ChannelAccountId,
    ChannelKind ChannelKind);

/// <summary>Client outcome of <c>ListPhoneDuplicates</c>.</summary>
public sealed record ListPhoneDuplicatesOutcome(OpStatus Status, IReadOnlyList<PhoneDuplicateSnapshot> Duplicates);
