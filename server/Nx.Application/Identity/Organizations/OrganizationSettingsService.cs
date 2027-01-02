// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Organizations;

/// <summary>
/// Organization settings administration (chat privacy, name, logo). Every operation first requires an authenticated organization context
/// and the explicit <see cref="Permissions.OrganizationSettingsManage"/> node, and only ever touches the context's organization.
/// </summary>
public sealed class OrganizationSettingsService : IOrganizationSettingsService
{
    private readonly IOrganizationStore _store;
    private readonly IOrganizationRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly IDeviceSessionStore _sessions;
    private readonly IOpenSessionConnections _connections;

    /// <summary>Initializes a new <see cref="OrganizationSettingsService"/>.</summary>
    public OrganizationSettingsService(
        IOrganizationStore store,
        IOrganizationRealtimeNotifier realtime,
        TimeProvider time,
        IDeviceSessionStore sessions,
        IOpenSessionConnections connections)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(connections);

        _store = store;
        _realtime = realtime;
        _time = time;
        _sessions = sessions;
        _connections = connections;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, SignInRules Rules, int Version)> GetSignInRulesAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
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
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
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
            return OpStatus.Stale;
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
            SignInRulesWrite.Stale => OpStatus.Stale,
            SignInRulesWrite.NotFound => OpStatus.NotFound,
            _ => OpStatus.Fault,
        };
    }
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
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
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
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        return await _store
            .SetChatReceiptsEnabledAsync(context.OrganizationId, context.MemberId, enabled, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RenameAsync(RequestContext context, string name, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        if (!OrganizationNamePolicy.TryNormalize(name, out string? normalized))
        {
            return OpStatus.Invalid;
        }

        (OpStatus status, OrganizationProfile? changed) = await _store
            .RenameOrganizationAsync(context.OrganizationId, context.MemberId, normalized, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, changed).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetLogoAsync(RequestContext context, StorageObjectId? logoObjectId, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationSettingsManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        (OpStatus status, OrganizationProfile? changed) = await _store
            .SetOrganizationLogoAsync(context.OrganizationId, context.MemberId, logoObjectId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, changed).ConfigureAwait(false);
        return status;
    }

    // The change has committed: a cancelled request must not leave the connected members with the old values.
    private Task PublishAsync(OrganizationId organizationId, OrganizationProfile? changed)
        => changed is null
            ? Task.CompletedTask
            : _realtime.PublishProfileChangedAsync(organizationId, changed, CancellationToken.None);
}
