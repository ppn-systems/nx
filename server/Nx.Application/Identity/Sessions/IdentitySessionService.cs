// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Sessions;

/// <summary>
/// Orchestrates standalone password sign-in for pre-provisioned organizations and members,
/// opaque session token rotation, and retired token-reuse theft revocation.
/// </summary>
public sealed class IdentitySessionService : IIdentitySessionService
{
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly IMemberPermissionResolver _permissionResolver;
    private readonly TimeProvider _timeProvider;
    private readonly PasswordSignInFlow _passwordSignIn;
    private readonly SessionResumeFlow _sessionResume;
    private readonly SessionRevoker _revoker;

    /// <summary>Initializes a new <see cref="IdentitySessionService"/>.</summary>
    public IdentitySessionService(
        IOrganizationStore organizationStore,
        IMemberDirectoryReader memberDirectory,
        IDeviceSessionStore sessionStore,
        ConnectionAuthThrottle authThrottle,
        IMemberPermissionResolver permissionResolver,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider,
        ILogger<IdentitySessionService> logger,
        IPushDeviceRegistry pushDevices,
        IIdentityAuditWriter auditWriter,
        IOpenSessionConnections? openSessions = null)
    {
        ArgumentNullException.ThrowIfNull(organizationStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(authThrottle);
        ArgumentNullException.ThrowIfNull(permissionResolver);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(pushDevices);
        ArgumentNullException.ThrowIfNull(auditWriter);

        _memberDirectory = memberDirectory;
        _sessionStore = sessionStore;
        _permissionResolver = permissionResolver;
        _timeProvider = timeProvider;
        _revoker = new SessionRevoker(sessionStore, realtimeControl, pushDevices);
        _passwordSignIn = new PasswordSignInFlow(
            organizationStore,
            memberDirectory,
            sessionStore,
            authThrottle,
            permissionResolver,
            timeProvider,
            logger,
            auditWriter,
            _revoker,
            openSessions);
        _sessionResume = new SessionResumeFlow(organizationStore, sessionStore, _revoker, timeProvider, logger);
    }

    /// <inheritdoc />
    public Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        SignInWithPasswordCommand command,
        CancellationToken ct = default)
        => _passwordSignIn.SignInAsync(command, ct);

    /// <inheritdoc />
    public Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
        => _sessionResume.ResumeAsync(sessionToken, deviceId, ct);

    /// <inheritdoc />
    public async Task SignOutAsync(RequestContext context, bool allDevices, CancellationToken ct = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.SessionRevoked,
            now,
            targetMemberId: context.MemberId,
            targetSessionId: allDevices ? null : context.DeviceSessionId);

        if (allDevices)
        {
            await _revoker.RevokeAllSessionsAsync(
                context.OrganizationId,
                context.MemberId,
                SessionRevokeReason.UserSignOut,
                now,
                audit,
                ct).ConfigureAwait(false);
            return;
        }

        _ = await _revoker.RevokeSessionAsync(
            context.OrganizationId,
            context.MemberId,
            context.DeviceSessionId,
            context.MemberId,
            SessionRevokeReason.UserSignOut,
            now,
            audit,
            stopWhenNothingRevoked: false,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RevokeDeviceSessionAsync(
        RequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default)
    {
        if (targetSessionId.IsEmpty)
        {
            return OpStatus.NotFound;
        }

        MemberId claimedOwner = targetMemberId.IsEmpty ? context.MemberId : targetMemberId;
        bool claimsSelf = claimedOwner == context.MemberId;
        if (!claimsSelf && !context.Permissions.HasPermission(Permissions.OrganizationSessionRevokeAny))
        {
            return OpStatus.Forbidden;
        }

        DeviceSessionRecord? row = await _sessionStore
            .GetDeviceSessionAsync(context.OrganizationId, targetSessionId, ct)
            .ConfigureAwait(false);
        if (row is null || row.MemberId != claimedOwner)
        {
            // Unknown session or a mismatched/probing owner claim: change nothing, write no audit row.
            return OpStatus.NotFound;
        }

        if (row.MemberId != context.MemberId)
        {
            MemberRecord? owner = await _memberDirectory
                .GetMemberAsync(context.OrganizationId, row.MemberId, ct)
                .ConfigureAwait(false);
            if (owner is null)
            {
                return OpStatus.NotFound;
            }

            OpStatus authority = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_permissionResolver, context.Permissions, owner, ct)
                .ConfigureAwait(false);
            if (authority != OpStatus.Ok)
            {
                return authority;
            }
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.SessionRevoked,
            now,
            targetMemberId: row.MemberId,
            targetSessionId: row.Id);

        bool revoked = await _revoker.RevokeSessionAsync(
            context.OrganizationId,
            row.MemberId,
            row.Id,
            row.MemberId,
            SessionRevokeReason.AdminRevoked,
            now,
            audit,
            stopWhenNothingRevoked: true,
            ct).ConfigureAwait(false);

        return revoked ? OpStatus.Ok : OpStatus.NotFound;
    }
}
