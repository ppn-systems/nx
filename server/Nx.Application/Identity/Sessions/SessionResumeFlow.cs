// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Internal;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Sessions;

/// <summary>Session-token resume: overlap acceptance, rotation, and retired token-reuse theft revocation.</summary>
internal sealed class SessionResumeFlow
{
    private const int RotationKeyByteLength = 32;

    // Derives each replacement token from the token it replaces. Lives only in this process's memory: never stored,
    // logged or configured. After a restart, an overlap resume answers with an empty token.
    private readonly byte[] _rotationKey = new byte[RotationKeyByteLength];

    private readonly IOrganizationStore _organizationStore;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly SessionRevoker _revoker;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public SessionResumeFlow(
        IOrganizationStore organizationStore,
        IDeviceSessionStore sessionStore,
        SessionRevoker revoker,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _organizationStore = organizationStore;
        _sessionStore = sessionStore;
        _revoker = revoker;
        _timeProvider = timeProvider;
        _logger = logger;
        Csprng.Fill(_rotationKey);
    }

    public async Task<AuthenticateSessionOutcome> ResumeAsync(string sessionToken, Guid deviceId, CancellationToken ct)
    {
        if (deviceId == Guid.Empty || !SessionToken.TryHash(sessionToken, out byte[] presentedHash))
        {
            return Failed(IdentityAuthFailure.InvalidRequest);
        }

        DeviceSessionTokenMatch? match = await _sessionStore.ResolveSessionByTokenHashAsync(presentedHash, ct).ConfigureAwait(false);
        if (match is null)
        {
            return Failed(IdentityAuthFailure.SessionExpired);
        }

        OrganizationId organizationId = match.Value.OrganizationId;
        DeviceSessionId sessionId = match.Value.SessionId;

        // One tenant-scoped read-only transaction for the session row and everything resume checks after it.
        // The snapshot is null when the session row is not inside the organization of the token lookup (fail-closed).
        SessionResumeSnapshot? snapshot = await _organizationStore.LoadSessionResumeSnapshotAsync(organizationId, sessionId, ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return Failed(IdentityAuthFailure.SessionExpired);
        }

        DeviceSessionRecord session = snapshot.Session;

        if (session.RevokedAt is not null)
        {
            return Failed(IdentityAuthFailure.SessionRevoked);
        }

        if (session.DeviceId != deviceId)
        {
            return Failed(IdentityAuthFailure.SessionRevoked);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        // The organization is read with the session; its rules can end a session before the stored end.
        SignInRules rules = snapshot.Organization?.SignInRules ?? SignInRules.Default;
        if (session.IsExpiredAt(now, rules))
        {
            return Failed(IdentityAuthFailure.SessionExpired);
        }

        bool isCurrentToken = BitwiseOperations.FixedTimeEquals(presentedHash, session.TokenHash);
        bool isValidOverlap = !isCurrentToken
            && session.PrevTokenHash is not null
            && session.PrevValidUntil is not null
            && session.PrevValidUntil > now
            && BitwiseOperations.FixedTimeEquals(presentedHash, session.PrevTokenHash);

        if (!isCurrentToken && !isValidOverlap)
        {
            AuditLogEntry theftAudit = AuditLogEntry.Create(
                organizationId,
                session.MemberId,
                AuditAction.TokenReuseDetected,
                now,
                targetMemberId: session.MemberId,
                targetSessionId: session.Id);

            _ = await _revoker.RevokeSessionAsync(
                organizationId,
                session.MemberId,
                session.Id,
                requiredOwnerMemberId: null,
                SessionRevokeReason.TokenReuseDetected,
                now,
                theftAudit,
                stopWhenNothingRevoked: false,
                ct).ConfigureAwait(false);

            _logger.TokenReuseDetected(organizationId.Value, session.MemberId.Value, session.Id.Value);
            return Failed(IdentityAuthFailure.SessionRevoked);
        }

        OrganizationRecord? organization = snapshot.Organization;
        MemberRecord? member = snapshot.Member;
        if (organization is null || member is null)
        {
            return Failed(IdentityAuthFailure.NotProvisioned);
        }

        IdentityAuthFailure resumeGate = AccountAccessPolicy.EvaluateSessionResume(organization.Status, member.Status);
        if (resumeGate != IdentityAuthFailure.None)
        {
            return Failed(resumeGate);
        }

        EffectivePermissionSet permissions = MemberPermissionComposer.Compose(member.OrganizationId, member.Role, member.Capabilities, snapshot.Permissions, _timeProvider.GetUtcNow());

        DateTimeOffset newIdleExpiresAt = session.ComputeClampedIdleExpiry(now, rules);

        if (isValidOverlap)
        {
            // The reply that carried the replacement may be lost. It is derived again, never rotated again, and given
            // out only while it is still the current token.
            (string replacement, byte[] replacementHash) = SessionToken.Derive(_rotationKey, session.Id, sessionToken);
            if (BitwiseOperations.FixedTimeEquals(replacementHash, session.TokenHash))
            {
                // Each time it is given out again is audited, in the transaction of the touch: no row, no token.
                AuditLogEntry reissueAudit = AuditLogEntry.Create(
                    organizationId,
                    session.MemberId,
                    AuditAction.SessionTokenReissued,
                    now,
                    targetMemberId: session.MemberId,
                    targetSessionId: session.Id);
                bool recorded = await _sessionStore
                    .TouchDeviceSessionForReissueAsync(organizationId, session.Id, replacementHash, now, newIdleExpiresAt, reissueAudit, ct)
                    .ConfigureAwait(false);
                return Succeeded(organization, member, session, permissions, recorded ? replacement : string.Empty);
            }

            await _sessionStore.TouchDeviceSessionAsync(organizationId, session.Id, now, newIdleExpiresAt, ct).ConfigureAwait(false);
            return Succeeded(organization, member, session, permissions, rotatedSessionToken: string.Empty);
        }

        (string newToken, byte[] newTokenHash) = SessionToken.Derive(_rotationKey, session.Id, sessionToken);
        DeviceSessionRecord? rotated = await _sessionStore.RotateDeviceSessionTokenAsync(
            organizationId,
            session.Id,
            presentedHash,
            newTokenHash,
            now + DeviceSessionRecord.RotationOverlapWindow,
            now,
            newIdleExpiresAt,
            ct).ConfigureAwait(false);

        if (rotated is null)
        {
            return Failed(IdentityAuthFailure.SessionRevoked);
        }

        return Succeeded(organization, member, rotated, permissions, newToken);
    }

    private static AuthenticateSessionOutcome Failed(IdentityAuthFailure failure)
        => new() { Succeeded = false, Failure = failure };

    private static AuthenticateSessionOutcome Succeeded(
        OrganizationRecord organization,
        MemberRecord member,
        DeviceSessionRecord session,
        EffectivePermissionSet permissions,
        string rotatedSessionToken)
        => new()
        {
            Succeeded = true,
            Failure = IdentityAuthFailure.None,
            RotatedSessionToken = rotatedSessionToken,
            OrganizationId = organization.Id,
            OrganizationName = organization.Name,
            OrganizationLogoObjectId = organization.LogoObjectId,
            MemberId = member.Id,
            DeviceSessionId = session.Id,
            DeviceId = session.DeviceId,
            DisplayName = member.DisplayName,
            Role = permissions.ToSummaryRole(),
            Capabilities = permissions.ToSummaryCapabilities(),
            Permissions = permissions,
            RevocationEpoch = session.RevocationEpoch,
            MustChangePassword = member.MustChangePassword,
        };
}
