// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Contacts;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Read-only listing of the people who have written in a group conversation.</summary>
public interface IGroupParticipantSocketClient
{
    /// <summary>Reads the participants of one group conversation.</summary>
    Task<GroupParticipantsOutcome> GetGroupParticipantsAsync(Guid conversationId, CancellationToken ct = default);
}
