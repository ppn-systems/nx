// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Messages.Abstractions;

/// <summary>
/// Segregated workspace session port for editing and recalling existing chat messages. The row itself converges through the room timeline push.
/// </summary>
public interface IChatMessageActionWorkspaceSession
{
    /// <summary>Replaces the text of the caller's own message.</summary>
    Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default);

    /// <summary>Recalls a message, erasing its content for everyone.</summary>
    Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default);
}
