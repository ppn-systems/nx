// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Self-claim of a conversation by the caller.</summary>
public interface IConversationTakeService
{
    /// <summary>Lets the caller take an unassigned conversation (or any conversation with the assign permission).</summary>
    Task<OpStatus> TakeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);
}
