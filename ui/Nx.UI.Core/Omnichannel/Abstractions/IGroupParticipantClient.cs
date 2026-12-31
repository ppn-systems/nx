// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Read-only access to the participants of a group conversation. Names are never cached by implementations.</summary>
public interface IGroupParticipantClient
{
    /// <summary>Reads the participants of one group conversation.</summary>
    Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default);
}
