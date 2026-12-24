// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class ConversationAudienceFanOut
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly IAudienceResolver _audienceResolver;
    private readonly RealtimeFailureLog _failures;

    public ConversationAudienceFanOut(
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        IAudienceResolver audienceResolver,
        RealtimeFailureLog? failures = null)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        ArgumentNullException.ThrowIfNull(audienceResolver);
        _audienceResolver = audienceResolver;
        _failures = failures ?? RealtimeFailureLog.Disabled;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort audience resolution; falls back to managers only and clients converge via SyncConversations.")]
    internal async Task<Audience> ResolveAudienceAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        // Fail closed: when the audience cannot be resolved nobody outside the managers receives the push
        // and clients converge through the sync operations.
        try
        {
            return await _audienceResolver.ResolveAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _failures.ReportAudienceResolutionFailed(organizationId, conversationId, ex);
            return new Audience(VisibilityMode.AssignedOnly, []);
        }
    }

    // One resolution for all conversations of one change; returns one audience per record, in the same order.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort audience resolution; falls back to managers only and clients converge via SyncConversations.")]
    internal async Task<IReadOnlyList<Audience>> ResolveAudiencesAsync(
        OrganizationId organizationId,
        IReadOnlyList<ConversationRecord> conversations,
        CancellationToken ct)
    {
        if (conversations.Count == 0)
        {
            return [];
        }

        // Fail closed: a failed batch, or a conversation the batch did not answer, reaches the managers only.
        IReadOnlyDictionary<Guid, Audience>? resolved = null;
        try
        {
            resolved = await _audienceResolver.ResolveManyAsync(organizationId, conversations, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _failures.ReportAudienceResolutionFailed(organizationId, conversations[0].Id, ex);
        }

        Audience[] audiences = new Audience[conversations.Count];
        for (int i = 0; i < audiences.Length; i++)
        {
            audiences[i] = resolved is not null && resolved.TryGetValue(conversations[i].Id, out Audience? audience)
                ? audience
                : new Audience(VisibilityMode.AssignedOnly, []);
        }

        return audiences;
    }

    // To those who could see the conversation before its assignees were replaced and cannot now; managers always can. An
    // audience that cannot be resolved tells nobody, so it is thrown to the caller instead of falling back. Returns
    // whether the assignees moved on while the packet was being sent.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Per-recipient isolation: one failing connection must not skip the remaining recipients.")]
    internal async Task<bool> SendRemovedAsync<TPacket>(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replaced,
        TPacket packet,
        CancellationToken ct)
        where TPacket : class, IPacket
    {
        Audience after = await _audienceResolver.ResolveAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (after.Visibility == VisibilityMode.All)
        {
            return false;
        }

        // With no assignee before, only AssignedAndUnassigned showed it to anybody: to everybody.
        IEnumerable<Guid> before = replaced.Count > 0
            ? replaced.Distinct()
            : after.Visibility == VisibilityMode.AssignedAndUnassigned
                ? _registry.ListOpenSessions()
                    .Where(session => session.OrganizationId == organizationId)
                    .Select(static session => session.MemberId.Value)
                    .Distinct()
                : [];

        bool sent = false;
        foreach (Guid member in before)
        {
            if (VisibilityPolicy.CanSee(after.Visibility, false, after.AssigneeMemberIds, member))
            {
                continue;
            }

            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, new MemberId(member));
            for (int i = 0; i < connections.Count; i++)
            {
                if (!this.ReadsWithoutAssigning(connections[i]))
                {
                    continue;
                }

                sent = true;
                try
                {
                    await connections[i].SendAsync(packet, true, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _failures.Report(RealtimeOperation.ConversationRemoved, organizationId, ex);
                }
            }
        }

        if (!sent)
        {
            return false;
        }

        Audience now = await _audienceResolver.ResolveAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        return !now.AssigneeMemberIds.ToHashSet().SetEquals(after.AssigneeMemberIds);
    }

    private bool ReadsWithoutAssigning(IConnection connection)
        => !connection.IsDisposed
            && _registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
            && principal is not null
            && principal.Permissions.HasPermission(Permissions.OmnichannelConversationRead)
            && !principal.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    // Per-connection visibility filtering: previews never reach agents outside the inbox visibility mode.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Per-recipient isolation: one failing connection must not skip the remaining recipients.")]
    internal async Task FanOutAsync<TPacket>(OrganizationId organizationId, Audience audience, TPacket packet, CancellationToken ct)
        where TPacket : class, IPacket
    {
        bool everyone = audience.Visibility == VisibilityMode.All
            || (audience.Visibility == VisibilityMode.AssignedAndUnassigned && audience.AssigneeMemberIds.Count == 0);
        if (everyone)
        {
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), packet, true, ct)
                .ConfigureAwait(false);
            return;
        }

        try
        {
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.OmnichannelManager(organizationId), packet, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _failures.Report(RealtimeOperation.AudienceFanOutManagers, organizationId, ex);
        }

        for (int i = 0; i < audience.AssigneeMemberIds.Count; i++)
        {
            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, new MemberId(audience.AssigneeMemberIds[i]));
            for (int j = 0; j < connections.Count; j++)
            {
                IConnection connection = connections[j];
                if (!this.ReadsWithoutAssigning(connection))
                {
                    // Managers already received the packet through their group.
                    continue;
                }

                try
                {
                    await connection.SendAsync(packet, true, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _failures.Report(RealtimeOperation.AudienceFanOutAssignee, organizationId, ex);
                }
            }
        }
    }
}
