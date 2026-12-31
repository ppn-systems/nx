// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Runtime.Outbound;

namespace Nx.Satellites.Runtime.Ports;

/// <summary>Capability: delivers claimed outbound jobs to the provider.</summary>
public interface IMessageSender : IChannelConnector
{
    /// <summary>Starts one claim pass for an account: the adapter loads its account and per-pass state here.</summary>
    Task<IMessageSendBatch> BeginBatchAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct);
}

/// <summary>One claim pass. Called once per claimed job, in order.</summary>
public interface IMessageSendBatch
{
    /// <summary>Delivers one job and records its outcome through the shared ledger.</summary>
    Task DeliverAsync(OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct);
}
