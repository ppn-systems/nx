// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for omnichannel routing: per-account settings, the agent pool, the persisted weighted cycle,
/// agent availability and the transactional auto-assignment. Every method is scoped by <see cref="OrganizationId"/>.
/// </summary>
public interface IRoutingStore
{
    /// <summary>Gets the settings of a channel account; a missing row yields <see cref="RoutingSettings.CreateDefault"/>.</summary>
    Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Lists the routing pool of a channel account ordered by sort order.</summary>
    Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>
    /// Upserts the settings and replaces the agent pool in one transaction, bumping the version; optionally resets
    /// the weighted cycle. Returns <see langword="null"/> when the channel account does not exist.
    /// </summary>
    Task<RoutingSettings?> SaveSettingsAsync(
        OrganizationId organizationId,
        RoutingSettings settings,
        IReadOnlyList<RoutingAgent> agents,
        bool resetCycle,
        MemberId updatedBy,
        CancellationToken ct = default);

    /// <summary>Deletes the persisted cycle so the next assignment refills it with the current weights.</summary>
    Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Gets the persisted cycle (diagnostics and tests).</summary>
    Task<IReadOnlyList<CycleSlot>> GetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Gets the receive status of one member; members without a row are <see cref="AgentAvailability.Available"/>.</summary>
    Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Sets the receive status of one member.</summary>
    Task SetAvailabilityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AgentAvailability availability,
        MemberId updatedBy,
        CancellationToken ct = default);

    /// <summary>Lists the explicit receive statuses of the organization (members without a row are available).</summary>
    Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Counts open-assigned and unreplied conversations for the given members.</summary>
    Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Assigns one unassigned open conversation under <c>pg_advisory_xact_lock</c> of the channel account: re-checks the
    /// conversation, applies the strategy, updates assignees, the cycle and <c>last_assigned_at</c>. Idempotent: an
    /// already assigned or non-open conversation yields no assignee.
    /// </summary>
    Task<AutoAssignResult> TryAutoAssignAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Adds one extra assignee to an assigned open conversation (escalation), keeping the original assignees and
    /// incrementing <c>escalation_count</c>. Candidates already assigned are skipped.
    /// </summary>
    Task<AutoAssignResult> TryEscalateAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        CancellationToken ct = default);

    /// <summary>Lists unassigned open conversations, oldest waiting first.</summary>
    Task<IReadOnlyList<QueuedConversation>> ListQueuedConversationsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists channel accounts of the organization with routing mode round-robin or load-balanced.</summary>
    Task<IReadOnlyList<Guid>> ListAutoRoutedAccountsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Lists open assigned conversations whose assignees did not read them within the configured escalation delay.</summary>
    Task<IReadOnlyList<EscalationCandidate>> ListEscalationCandidatesAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default);
}
