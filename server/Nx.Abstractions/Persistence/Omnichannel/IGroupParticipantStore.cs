// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Read port listing the people who have written in a group conversation. Nothing is stored for it: the list is derived from inbound group messages.
/// </summary>
public interface IGroupParticipantStore
{
    /// <summary>
    /// Lists the participants of one conversation of kind group in the organization, newest activity first, one row per sender.
    /// An anonymised sender is never listed. Any other conversation kind or organization yields an empty list.
    /// </summary>
    Task<IReadOnlyList<GroupParticipant>> ListAsync(
        OrganizationId organizationId,
        Guid conversationId,
        int limit,
        CancellationToken ct = default);
}
