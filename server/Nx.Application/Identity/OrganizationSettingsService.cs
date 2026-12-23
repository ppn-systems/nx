// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Organization settings administration. Every operation first requires an authenticated organization context
/// and the explicit <see cref="Permissions.OrganizationSettingsManage"/> node, and only ever touches the context's organization.
/// </summary>
public sealed class OrganizationSettingsService : IOrganizationSettingsService
{
    private readonly IOrganizationStore _store;
    private readonly TimeProvider _time;
    private readonly IDeviceSessionStore _sessions;
    private readonly IOpenSessionConnections _connections;

    /// <summary>Initializes a new <see cref="OrganizationSettingsService"/>.</summary>
    public OrganizationSettingsService(
        IOrganizationStore store,
        TimeProvider time,
        IDeviceSessionStore sessions,
        IOpenSessionConnections connections)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(connections);

        _store = store;
        _time = time;
        _sessions = sessions;
        _connections = connections;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, SignInRules Rules, int Version)> GetSignInRulesAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, default, 0);
        }

        OrganizationRecord? organization = await _store.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return organization is null
            ? (OpStatus.NotFound, default, 0)
            : (OpStatus.Ok, organization.SignInRules, organization.SignInRulesVersion);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetSignInRulesAsync(
        RequestContext context,
        SignInRules rules,
        int expectedVersion,
        CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        if (!rules.IsValid)
        {
            return OpStatus.Invalid;
        }

        OrganizationRecord? organization = await _store.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        if (organization is null)
        {
            return OpStatus.NotFound;
        }

        if (organization.SignInRulesVersion != expectedVersion)
        {
            return StaleView;
        }

        if (rules.SessionIdleDays < organization.SignInRules.SessionIdleDays)
        {
            await this.RecordUseOfOpenSessionsAsync(context.OrganizationId, organization.SignInRules, ct).ConfigureAwait(false);
        }

        DateTimeOffset now = _time.GetUtcNow();
        SignInRulesWrite written = await _store
            .SetSignInRulesAsync(
                context.OrganizationId,
                rules,
                expectedVersion,
                previous => AuditLogEntry.Create(
                    context.OrganizationId,
                    context.MemberId,
                    AuditAction.SignInRulesChanged,
                    now,
                    detailJson: AuditDetail.SignInRules(previous, rules)),
                ct)
            .ConfigureAwait(false);

        return written switch
        {
            SignInRulesWrite.Saved => OpStatus.Ok,
            SignInRulesWrite.Stale => StaleView,
            SignInRulesWrite.NotFound => OpStatus.NotFound,
            _ => OpStatus.Fault,
        };
    }

    // The answer to a save from an older view. OpStatus.Stale arrives with PR #682 (issue #685); switch to it then.
    private const OpStatus StaleView = OpStatus.Conflict;

    // The last-seen time of an open connection is written about once a day, so a shorter idle rule could end a session
    // that is in use. An open connection counts as use: every open session is written as used now, before the rule.
    private async Task RecordUseOfOpenSessionsAsync(OrganizationId organizationId, SignInRules current, CancellationToken ct)
    {
        DeviceSessionId[] open = [.. _connections.ListOpenSessions()
            .Where(s => s.OrganizationId == organizationId)
            .Select(static s => s.SessionId)];
        if (open.Length == 0)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset renewed = now + current.IdleLifetime;
        _ = await _sessions.RenewOpenSessionsAsync(organizationId, open, now, renewed, renewed, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetChatSettingsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, false);
        }

        OrganizationRecord? organization = await _store.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return organization is null ? (OpStatus.NotFound, false) : (OpStatus.Ok, organization.ChatReceiptsEnabled);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetChatReceiptsEnabledAsync(RequestContext context, bool enabled, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        return await _store
            .SetChatReceiptsEnabledAsync(context.OrganizationId, context.MemberId, enabled, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationSettingsManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}
