// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Orchestrates standalone password sign-in for pre-provisioned organizations and members,
/// opaque session token rotation, retired token-reuse theft revocation, and delegates account management.
/// </summary>
public sealed class IdentitySessionService : IIdentitySessionService
{
    private readonly IOrganizationStore _organizationStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly ConnectionAuthThrottle _authThrottle;
    private readonly IMemberPermissionResolver _permissionResolver;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly IMemberAccountService _memberAccountService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IdentitySessionService> _logger;
    private readonly string _dummyPasswordHash;
    private readonly IPushDeviceRegistry? _pushDevices;
    private readonly IIdentityAuditWriter? _auditWriter;

    /// <summary>Initializes a new <see cref="IdentitySessionService"/>.</summary>
    public IdentitySessionService(
        IOrganizationStore organizationStore,
        IMemberDirectoryReader memberDirectory,
        IDeviceSessionStore sessionStore,
        IMemberAccountService memberAccountService,
        ConnectionAuthThrottle authThrottle,
        IMemberPermissionResolver permissionResolver,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider,
        ILogger<IdentitySessionService> logger,
        IPushDeviceRegistry? pushDevices = null,
        IIdentityAuditWriter? auditWriter = null)
    {
        ArgumentNullException.ThrowIfNull(organizationStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(memberAccountService);
        ArgumentNullException.ThrowIfNull(authThrottle);
        ArgumentNullException.ThrowIfNull(permissionResolver);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _organizationStore = organizationStore;
        _memberDirectory = memberDirectory;
        _sessionStore = sessionStore;
        _memberAccountService = memberAccountService;
        _authThrottle = authThrottle;
        _permissionResolver = permissionResolver;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
        _logger = logger;
        _pushDevices = pushDevices;
        _auditWriter = auditWriter;
        _dummyPasswordHash = Pbkdf2.Encoded.Hash("nx-constant-time-dummy-password-guard");
    }

    /// <inheritdoc />
    public async Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        SignInWithPasswordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        string normalizedSlug = IdentityValidationPolicy.NormalizeSlug(command.OrganizationSlug);
        if (command.DeviceId == Guid.Empty
            || !IdentityValidationPolicy.IsValidSlug(normalizedSlug)
            || !EmailAddressNormalizer.TryNormalize(command.Email, out string normalizedEmail)
            || string.IsNullOrEmpty(command.Password)
            || command.Password.Length > IdentityValidationPolicy.MaxPasswordLength)
        {
            return new SignInWithPasswordOutcome { Succeeded = false, Failure = IdentityAuthFailure.InvalidRequest };
        }

        string accountKey = ConnectionAuthThrottle.BuildAccountKey(normalizedSlug, normalizedEmail);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_authThrottle.IsAccountLocked(accountKey, now))
        {
            return new SignInWithPasswordOutcome { Succeeded = false, Failure = IdentityAuthFailure.RateLimited };
        }

        OrganizationRecord? organization = await _organizationStore
            .GetOrganizationBySlugAsync(normalizedSlug, ct)
            .ConfigureAwait(false);

        MemberRecord? member = organization is null
            ? null
            : await _memberDirectory
                .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
                .ConfigureAwait(false);

        // Exactly one PBKDF2 verification on every path (real hash or the dummy), never short-circuited,
        // so unknown organization / unknown email / disabled / suspended are indistinguishable by reply or timing.
        bool hashPresent = member is not null && !string.IsNullOrWhiteSpace(member.PasswordHash);
        bool passwordMatches = Pbkdf2.Encoded.Verify(command.Password, hashPresent ? member!.PasswordHash! : _dummyPasswordHash);
        if (!hashPresent || !passwordMatches || organization is null || member is null)
        {
            bool disconnect = _authThrottle.RecordFailedAttempt(command.ConnectionKey);
            TimeSpan lockout = _authThrottle.RecordAccountFailure(accountKey, now);
            if (organization is not null)
            {
                // Awaited on every path that has an organization (unknown e-mail included), so the write cost
                // does not reveal whether the address exists. Unknown organization slugs are never logged.
                await this.AppendSignInFailureAsync(organization.Id, member?.Id, IdentityAuthFailure.InvalidCredentials, lockout, now, ct).ConfigureAwait(false);
            }

            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailure.InvalidCredentials,
                ShouldDisconnect = disconnect,
            };
        }

        // The password is proven: only now may the account state be revealed.
        if (organization.Status == OrganizationStatus.Suspended)
        {
            await this.AppendSignInFailureAsync(organization.Id, member.Id, IdentityAuthFailure.OrganizationSuspended, TimeSpan.Zero, now, ct).ConfigureAwait(false);
            return new SignInWithPasswordOutcome { Succeeded = false, Failure = IdentityAuthFailure.OrganizationSuspended };
        }

        if (member.Status != MemberStatus.Active && member.Status != MemberStatus.Invited)
        {
            await this.AppendSignInFailureAsync(organization.Id, member.Id, IdentityAuthFailure.AccountDisabled, TimeSpan.Zero, now, ct).ConfigureAwait(false);
            return new SignInWithPasswordOutcome { Succeeded = false, Failure = IdentityAuthFailure.AccountDisabled };
        }

        _authThrottle.ClearConnection(command.ConnectionKey);
        _authThrottle.ClearAccount(accountKey);
        (string token, byte[] tokenHash) = SessionToken.Mint();
        DeviceSessionRecord newSession = DeviceSessionRecord.CreateNew(
            organization.Id,
            member.Id,
            command.DeviceId,
            command.DeviceName,
            tokenHash,
            now);

        AuditLogEntry audit = AuditLogEntry.Create(
            organization.Id,
            member.Id,
            AuditAction.PasswordSignInSucceeded,
            now,
            targetMemberId: member.Id,
            targetSessionId: newSession.Id);

        bool activateMember = member.Status == MemberStatus.Invited;
        DeviceSessionRecord persisted = await _sessionStore
            .CompletePasswordSignInAsync(organization.Id, member.Id, activateMember, newSession, audit, ct)
            .ConfigureAwait(false);

        EffectivePermissionSet permissions = await _permissionResolver
            .ResolveEffectivePermissionsAsync(member, ct)
            .ConfigureAwait(false);

        return new SignInWithPasswordOutcome
        {
            Succeeded = true,
            Failure = IdentityAuthFailure.None,
            SessionToken = token,
            OrganizationId = organization.Id,
            MemberId = member.Id,
            DeviceSessionId = persisted.Id,
            DeviceId = persisted.DeviceId,
            DisplayName = member.DisplayName,
            Role = permissions.ToSummaryRole(),
            Capabilities = permissions.ToSummaryCapabilities(),
            Permissions = permissions,
            MustChangePassword = member.MustChangePassword,
            RevocationEpoch = persisted.RevocationEpoch,
            HomeWebSocketUrl = organization.HomeWebSocketUrl ?? string.Empty,
        };
    }

    /// <summary>
    /// Appends the failed sign-in row (and a lockout row when <paramref name="lockout"/> is positive). Ids and integer
    /// codes only: never the e-mail, slug, password, device name, connection key or any hash. An audit outage must not
    /// change the sign-in reply, so non-cancellation failures are logged by exception type only.
    /// </summary>
    private async Task AppendSignInFailureAsync(
        OrganizationId organizationId,
        MemberId? memberId,
        IdentityAuthFailure failure,
        TimeSpan lockout,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (_auditWriter is null)
        {
            return;
        }

        try
        {
            string failedDetail = string.Create(CultureInfo.InvariantCulture, $"{{\"failure\":{(int)failure}}}");
            await _auditWriter
                .AppendAsync(
                    organizationId,
                    AuditLogEntry.Create(organizationId, memberId, AuditAction.PasswordSignInFailed, now, targetMemberId: memberId, detailJson: failedDetail),
                    ct)
                .ConfigureAwait(false);

            if (lockout > TimeSpan.Zero)
            {
                string lockedDetail = string.Create(CultureInfo.InvariantCulture, $"{{\"lockoutSeconds\":{(int)lockout.TotalSeconds}}}");
                await _auditWriter
                    .AppendAsync(
                        organizationId,
                        AuditLogEntry.Create(organizationId, memberId, AuditAction.SignInLockedOut, now, targetMemberId: memberId, detailJson: lockedDetail),
                        ct)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            s_signInAuditFailed(_logger, ex.GetType().Name, null);
        }
    }

    private static readonly Action<ILogger, string, Exception?> s_signInAuditFailed = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(2002, "SignInAuditFailed"),
        "Could not append the failed sign-in audit row ({ExceptionType}).");

    /// <inheritdoc />
    public async Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        if (deviceId == Guid.Empty || !SessionToken.TryHash(sessionToken, out byte[] presentedHash))
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.InvalidRequest };
        }

        DeviceSessionTokenMatch? match = await _sessionStore.ResolveSessionByTokenHashAsync(presentedHash, ct).ConfigureAwait(false);
        if (match is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionExpired };
        }

        OrganizationId organizationId = match.Value.OrganizationId;
        DeviceSessionId sessionId = match.Value.SessionId;

        // One tenant-scoped read-only transaction for the session row and everything resume checks after it.
        // The snapshot is null when the session row is not inside the organization of the token lookup (fail-closed).
        SessionResumeSnapshot? snapshot = await _organizationStore.LoadSessionResumeSnapshotAsync(organizationId, sessionId, ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionExpired };
        }

        DeviceSessionRecord session = snapshot.Session;

        if (session.RevokedAt is not null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionRevoked };
        }

        if (session.DeviceId != deviceId)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionRevoked };
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (session.IsExpiredAt(now))
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionExpired };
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

            _ = await _sessionStore.RevokeDeviceSessionAsync(
                organizationId,
                session.Id,
                requiredOwnerMemberId: null,
                SessionRevokeReason.TokenReuseDetected,
                now,
                theftAudit,
                ct).ConfigureAwait(false);

            if (_pushDevices is not null)
            {
                _ = await _pushDevices
                    .InvalidateDevicesForSessionAsync(organizationId, session.Id.Value, ct)
                    .ConfigureAwait(false);
            }

            await _realtimeControl.DisconnectDeviceSessionAsync(
                organizationId,
                session.MemberId,
                session.Id,
                SessionRevokeReason.TokenReuseDetected,
                ct).ConfigureAwait(false);

            _logger.TokenReuseDetected(organizationId.Value, session.MemberId.Value, session.Id.Value);
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionRevoked };
        }

        OrganizationRecord? organization = snapshot.Organization;
        MemberRecord? member = snapshot.Member;
        if (organization is null || member is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.NotProvisioned };
        }

        if (organization.Status == OrganizationStatus.Suspended)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.OrganizationSuspended };
        }

        if (member.Status != MemberStatus.Active)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.AccountDisabled };
        }

        EffectivePermissionSet permissions = MemberPermissionResolver.ComposeEffectivePermissions(member, snapshot.Permissions, _timeProvider.GetUtcNow());

        DateTimeOffset newIdleExpiresAt = session.ComputeClampedIdleExpiry(now);

        if (isValidOverlap)
        {
            await _sessionStore.TouchDeviceSessionAsync(organizationId, session.Id, now, newIdleExpiresAt, ct).ConfigureAwait(false);
            return new AuthenticateSessionOutcome
            {
                Succeeded = true,
                Failure = IdentityAuthFailure.None,
                RotatedSessionToken = string.Empty,
                OrganizationId = organizationId,
                MemberId = member.Id,
                DeviceSessionId = session.Id,
                DeviceId = session.DeviceId,
                DisplayName = member.DisplayName,
                Role = permissions.ToSummaryRole(),
                Capabilities = permissions.ToSummaryCapabilities(),
                Permissions = permissions,
                RevocationEpoch = session.RevocationEpoch,
            };
        }

        (string newToken, byte[] newTokenHash) = SessionToken.Mint();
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
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailure.SessionRevoked };
        }

        return new AuthenticateSessionOutcome
        {
            Succeeded = true,
            Failure = IdentityAuthFailure.None,
            RotatedSessionToken = newToken,
            OrganizationId = organizationId,
            MemberId = member.Id,
            DeviceSessionId = rotated.Id,
            DeviceId = rotated.DeviceId,
            DisplayName = member.DisplayName,
            Role = permissions.ToSummaryRole(),
            Capabilities = permissions.ToSummaryCapabilities(),
            Permissions = permissions,
            RevocationEpoch = rotated.RevocationEpoch,
        };
    }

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
            _ = await _sessionStore.RevokeAllMemberSessionsAsync(
                context.OrganizationId,
                context.MemberId,
                SessionRevokeReason.UserSignOut,
                now,
                audit,
                ct).ConfigureAwait(false);

            if (_pushDevices is not null)
            {
                _ = await _pushDevices
                    .InvalidateDevicesForMemberAsync(context.OrganizationId, context.MemberId, ct)
                    .ConfigureAwait(false);
            }

            await _realtimeControl.DisconnectMemberAsync(
                context.OrganizationId,
                context.MemberId,
                SessionRevokeReason.UserSignOut,
                ct).ConfigureAwait(false);
            return;
        }

        _ = await _sessionStore.RevokeDeviceSessionAsync(
            context.OrganizationId,
            context.DeviceSessionId,
            context.MemberId,
            SessionRevokeReason.UserSignOut,
            now,
            audit,
            ct).ConfigureAwait(false);

        if (_pushDevices is not null)
        {
            _ = await _pushDevices
                .InvalidateDevicesForSessionAsync(context.OrganizationId, context.DeviceSessionId.Value, ct)
                .ConfigureAwait(false);
        }

        await _realtimeControl.DisconnectDeviceSessionAsync(
            context.OrganizationId,
            context.MemberId,
            context.DeviceSessionId,
            SessionRevokeReason.UserSignOut,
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

            EffectivePermissionSet ownerPermissions = await _permissionResolver
                .ResolveEffectivePermissionsAsync(owner, ct)
                .ConfigureAwait(false);
            if (!RoleAuthorizationPolicy.HasStrictPriorityAuthority(context.Permissions, ownerPermissions.MaxPriority)
                || !RoleAuthorizationPolicy.CallerHoldsAllEffectivePermissions(context.Permissions, ownerPermissions))
            {
                return OpStatus.Forbidden;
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

        bool revoked = await _sessionStore.RevokeDeviceSessionAsync(
            context.OrganizationId,
            row.Id,
            row.MemberId,
            SessionRevokeReason.AdminRevoked,
            now,
            audit,
            ct).ConfigureAwait(false);

        if (!revoked)
        {
            return OpStatus.NotFound;
        }

        if (_pushDevices is not null)
        {
            _ = await _pushDevices
                .InvalidateDevicesForSessionAsync(context.OrganizationId, row.Id.Value, ct)
                .ConfigureAwait(false);
        }

        await _realtimeControl.DisconnectDeviceSessionAsync(
            context.OrganizationId,
            row.MemberId,
            row.Id,
            SessionRevokeReason.AdminRevoked,
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default)
        => _memberAccountService.ProvisionMemberAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default)
        => _memberAccountService.ChangeOwnPasswordAsync(context, command, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<MemberRecord> Members)> ListOrganizationMembersAsync(
        RequestContext context,
        CancellationToken ct = default)
        => _memberAccountService.ListOrganizationMembersAsync(context, ct);

    /// <inheritdoc />
    public Task<MemberProfileOutcome> GetMemberProfileAsync(
        RequestContext context,
        MemberId? targetMemberId,
        CancellationToken ct = default)
        => _memberAccountService.GetMemberProfileAsync(context, targetMemberId, ct);

    /// <inheritdoc />
    public Task<MemberProfileOutcome> UpdateOwnProfileAsync(
        RequestContext context,
        UpdateOwnProfileCommand command,
        CancellationToken ct = default)
        => _memberAccountService.UpdateOwnProfileAsync(context, command, ct);
}
