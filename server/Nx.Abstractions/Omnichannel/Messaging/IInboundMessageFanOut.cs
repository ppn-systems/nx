// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Abstractions.Omnichannel.Messaging;

/// <summary>
/// Post-commit effects of one created inbound message. Called only after the apply committed and the inbound event was
/// marked processed, and only for a message this call created (never for a replay). Runs the auto-assign trigger,
/// publishes the message and the conversation summary, then (only when <see cref="ApplyInboundResult.ContactChanged"/>)
/// the changed contact, in that order. Every stage is best-effort and isolated from the others. Never throws except
/// <see cref="System.OperationCanceledException"/> and <see cref="System.OutOfMemoryException"/>, and returns nothing the
/// caller may use to retry ingest.
/// </summary>
public interface IInboundMessageFanOut
{
    /// <summary>Fans out one committed inbound message of <paramref name="organizationId"/>.</summary>
    Task PublishCommittedAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct = default);
}
