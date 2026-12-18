// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>Immutable copy of a contact profile (identities are not surfaced).</summary>
public sealed record ChannelContactSnapshot(
    Guid ContactId,
    string DisplayName,
    string ProviderDisplayName,
    string Phone,
    Guid AvatarObjectId,
    IReadOnlyList<Guid> ConversationIds,
    long UpdatedAtUnixMs);

/// <summary>Client outcome of <c>GetContact</c>.</summary>
public sealed record GetChannelContactOutcome(OpStatus Status, ChannelContactSnapshot? Contact)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
