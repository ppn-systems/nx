// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Orchestrates standalone password sign-in for pre-provisioned organizations and members,
/// opaque session token rotation, retired token-reuse theft revocation, member provisioning, and password self-service.
/// </summary>
public sealed partial class IdentitySessionService : IIdentitySessionService
{
    private static readonly TimeSpan s_rotationOverlapWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_idleSessionLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan s_absoluteSessionLifetime = TimeSpan.FromDays(90);

    private readonly IIdentityStore _store;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISessionTokenCodec _tokenCodec;
    private readonly IConnectionAuthThrottle _authThrottle;
    private readonly IOrganizationRbacService _rbac;
    private readonly IRealtimePublisher _realtime;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IdentitySessionService> _logger;
    private readonly string _dummyPasswordHash;

    /// <summary>Initializes a new <see cref="IdentitySessionService"/>.</summary>
    public IdentitySessionService(
        IIdentityStore store,
        IPasswordHasher passwordHasher,
        ISessionTokenCodec tokenCodec,
        IConnectionAuthThrottle authThrottle,
        IOrganizationRbacService rbacService,
        IRealtimePublisher realtime,
        IIdGenerator ids,
        TimeProvider timeProvider,
        ILogger<IdentitySessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(passwordHasher);
        ArgumentNullException.ThrowIfNull(tokenCodec);
        ArgumentNullException.ThrowIfNull(authThrottle);
        ArgumentNullException.ThrowIfNull(rbacService);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _passwordHasher = passwordHasher;
        _tokenCodec = tokenCodec;
        _authThrottle = authThrottle;
        _rbac = rbacService;
        _realtime = realtime;
        _ids = ids;
        _timeProvider = timeProvider;
        _logger = logger;
        _dummyPasswordHash = passwordHasher.HashPassword("nx-constant-time-dummy-password-guard");
    }

    /// <inheritdoc />
    public async Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        SignInWithPasswordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.DeviceId == Guid.Empty
            || string.IsNullOrWhiteSpace(command.OrganizationSlug)
            || !EmailAddressNormalizer.TryNormalize(command.Email, out string normalizedEmail)
            || string.IsNullOrEmpty(command.Password))
        {
            return new SignInWithPasswordOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.InvalidRequest };
        }

        OrganizationRecord? organization = await _store
            .GetOrganizationBySlugAsync(command.OrganizationSlug.Trim(), ct)
            .ConfigureAwait(false);

        if (organization is null)
        {
            _ = _passwordHasher.VerifyPassword(command.Password, _dummyPasswordHash);
            bool shouldDisconnect = _authThrottle.RecordFailedAttempt(command.ConnectionKey);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.NotProvisioned,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        if (organization.Status == OrganizationStatus.Suspended)
        {
            _ = _passwordHasher.VerifyPassword(command.Password, _dummyPasswordHash);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.OrganizationSuspended,
            };
        }

        MemberRecord? member = await _store
            .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
            .ConfigureAwait(false);

        if (member is null)
        {
            _ = _passwordHasher.VerifyPassword(command.Password, _dummyPasswordHash);
            bool shouldDisconnect = _authThrottle.RecordFailedAttempt(command.ConnectionKey);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.NotProvisioned,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        if (member.Status is MemberStatus.Disabled or MemberStatus.Deleted)
        {
            _ = _passwordHasher.VerifyPassword(command.Password, _dummyPasswordHash);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.AccountDisabled,
            };
        }

        if (string.IsNullOrWhiteSpace(member.PasswordHash))
        {
            _ = _passwordHasher.VerifyPassword(command.Password, _dummyPasswordHash);
            bool shouldDisconnect = _authThrottle.RecordFailedAttempt(command.ConnectionKey);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.InvalidCredentials,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        if (!_passwordHasher.VerifyPassword(command.Password, member.PasswordHash))
        {
            bool shouldDisconnect = _authThrottle.RecordFailedAttempt(command.ConnectionKey);
            return new SignInWithPasswordOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.InvalidCredentials,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        _authThrottle.ResetAttempts(command.ConnectionKey);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        (string token, byte[] tokenHash) = _tokenCodec.MintToken();
        DeviceSessionRecord newSession = CreateNewDeviceSession(
            organization.Id,
            member.Id,
            command.DeviceId,
            command.DeviceName,
            _ids.NewId(),
            tokenHash,
            now);

        AuditLogEntry audit = new()
        {
            OrganizationId = organization.Id,
            Id = _ids.NewId(),
            ActorMemberId = member.Id,
            TargetMemberId = member.Id,
            TargetSessionId = newSession.Id,
            Action = AuditActionKind.PasswordSignInSucceeded,
            CreatedAt = now,
        };

        bool activateMember = member.Status == MemberStatus.Invited;
        DeviceSessionRecord persisted = await _store
            .CompletePasswordSignInAsync(organization.Id, member.Id, activateMember, newSession, audit, ct)
            .ConfigureAwait(false);

        EffectivePermissionSet permissions = await _rbac.ResolveEffectivePermissionsAsync(member, ct).ConfigureAwait(false);

        return new SignInWithPasswordOutcome
        {
            Succeeded = true,
            Failure = IdentityAuthFailureReason.None,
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

    /// <inheritdoc />
    public async Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        if (deviceId == Guid.Empty || !_tokenCodec.TryHashToken(sessionToken, out byte[] presentedHash))
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.InvalidRequest };
        }

        DeviceSessionTokenMatch? match = await _store.ResolveSessionByTokenHashAsync(presentedHash, ct).ConfigureAwait(false);
        if (match is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionExpired };
        }

        OrganizationId organizationId = match.Value.OrganizationId;
        DeviceSessionId sessionId = match.Value.SessionId;

        DeviceSessionRecord? session = await _store.GetDeviceSessionAsync(organizationId, sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionExpired };
        }

        if (session.RevokedAt is not null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionRevoked };
        }

        if (session.DeviceId != deviceId)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionRevoked };
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (session.IdleExpiresAt <= now || session.AbsoluteExpiresAt <= now)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionExpired };
        }

        bool isCurrentToken = _tokenCodec.HashesEqual(presentedHash, session.TokenHash);
        bool isValidOverlap = !isCurrentToken
            && session.PrevTokenHash is not null
            && session.PrevValidUntil is not null
            && session.PrevValidUntil > now
            && _tokenCodec.HashesEqual(presentedHash, session.PrevTokenHash);

        if (!isCurrentToken && !isValidOverlap)
        {
            AuditLogEntry theftAudit = new()
            {
                OrganizationId = organizationId,
                Id = _ids.NewId(),
                ActorMemberId = session.MemberId,
                TargetMemberId = session.MemberId,
                TargetSessionId = session.Id,
                Action = AuditActionKind.TokenReuseDetected,
                CreatedAt = now,
            };

            _ = await _store.RevokeDeviceSessionAsync(
                organizationId,
                session.Id,
                requiredOwnerMemberId: null,
                SessionRevokeReason.TokenReuseDetected,
                now,
                theftAudit,
                ct).ConfigureAwait(false);

            await _realtime.DisconnectDeviceSessionAsync(
                organizationId,
                session.MemberId,
                session.Id,
                SessionRevokeReason.TokenReuseDetected,
                ct).ConfigureAwait(false);

            LogTokenReuseDetected(_logger, organizationId.Value, session.MemberId.Value, session.Id.Value);
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionRevoked };
        }

        OrganizationRecord? organization = await _store.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        MemberRecord? member = await _store.GetMemberAsync(organizationId, session.MemberId, ct).ConfigureAwait(false);
        if (organization is null || member is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.NotProvisioned };
        }

        if (organization.Status == OrganizationStatus.Suspended)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.OrganizationSuspended };
        }

        if (member.Status != MemberStatus.Active)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.AccountDisabled };
        }

        EffectivePermissionSet permissions = await _rbac.ResolveEffectivePermissionsAsync(member, ct).ConfigureAwait(false);

        DateTimeOffset newIdleExpiresAt = now + s_idleSessionLifetime;
        if (newIdleExpiresAt > session.AbsoluteExpiresAt)
        {
            newIdleExpiresAt = session.AbsoluteExpiresAt;
        }

        if (isValidOverlap)
        {
            await _store.TouchDeviceSessionAsync(organizationId, session.Id, now, newIdleExpiresAt, ct).ConfigureAwait(false);
            return new AuthenticateSessionOutcome
            {
                Succeeded = true,
                Failure = IdentityAuthFailureReason.None,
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

        (string newToken, byte[] newTokenHash) = _tokenCodec.MintToken();
        DeviceSessionRecord? rotated = await _store.RotateDeviceSessionTokenAsync(
            organizationId,
            session.Id,
            presentedHash,
            newTokenHash,
            now + s_rotationOverlapWindow,
            now,
            newIdleExpiresAt,
            ct).ConfigureAwait(false);

        if (rotated is null)
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.SessionRevoked };
        }

        return new AuthenticateSessionOutcome
        {
            Succeeded = true,
            Failure = IdentityAuthFailureReason.None,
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
        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            TargetMemberId = context.MemberId,
            TargetSessionId = allDevices ? null : context.DeviceSessionId,
            Action = AuditActionKind.SessionRevoked,
            CreatedAt = now,
        };

        if (allDevices)
        {
            _ = await _store.RevokeAllMemberSessionsAsync(
                context.OrganizationId,
                context.MemberId,
                SessionRevokeReason.UserSignOut,
                now,
                audit,
                ct).ConfigureAwait(false);
            return;
        }

        _ = await _store.RevokeDeviceSessionAsync(
            context.OrganizationId,
            context.DeviceSessionId,
            context.MemberId,
            SessionRevokeReason.UserSignOut,
            now,
            audit,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RevokeSessionStatus> RevokeDeviceSessionAsync(
        RequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default)
    {
        if (targetSessionId.IsEmpty)
        {
            return RevokeSessionStatus.NotFound;
        }

        bool isSelf = targetMemberId.IsEmpty || targetMemberId == context.MemberId;
        if (!isSelf && !context.Permissions.HasPermission(Permissions.OrganizationSessionRevokeAny))
        {
            return RevokeSessionStatus.Forbidden;
        }

        MemberId effectiveTarget = isSelf ? context.MemberId : targetMemberId;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            TargetMemberId = effectiveTarget,
            TargetSessionId = targetSessionId,
            Action = AuditActionKind.SessionRevoked,
            CreatedAt = now,
        };

        bool revoked = await _store.RevokeDeviceSessionAsync(
            context.OrganizationId,
            targetSessionId,
            isSelf ? context.MemberId : null,
            isSelf ? SessionRevokeReason.UserSignOut : SessionRevokeReason.AdminRevoked,
            now,
            audit,
            ct).ConfigureAwait(false);

        if (!revoked)
        {
            return RevokeSessionStatus.NotFound;
        }

        await _realtime.DisconnectDeviceSessionAsync(
            context.OrganizationId,
            effectiveTarget,
            targetSessionId,
            isSelf ? SessionRevokeReason.UserSignOut : SessionRevokeReason.AdminRevoked,
            ct).ConfigureAwait(false);

        return RevokeSessionStatus.Revoked;
    }

    /// <inheritdoc />
    public async Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberCreate))
        {
            return new ProvisionMemberOutcome(RbacOperationStatus.Forbidden, default);
        }

        if (!EmailAddressNormalizer.TryNormalize(command.Email, out string normalizedEmail)
            || string.IsNullOrWhiteSpace(command.DisplayName)
            || command.DisplayName.Trim().Length > 80
            || string.IsNullOrEmpty(command.InitialPassword)
            || command.InitialPassword.Length < 8)
        {
            return new ProvisionMemberOutcome(RbacOperationStatus.Invalid, default);
        }

        MemberRecord? duplicate = await _store
            .FindMemberByEmailAsync(context.OrganizationId, normalizedEmail, ct)
            .ConfigureAwait(false);
        if (duplicate is not null)
        {
            return new ProvisionMemberOutcome(RbacOperationStatus.Conflict, default);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _store
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> catalog = await _store
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        IReadOnlyList<string> requestedSlugs = command.RoleSlugs.Count == 0
            ? [SystemRoleCatalog.MemberSlug]
            : command.RoleSlugs;

        IReadOnlyList<DateTimeOffset?>? requestedExpires = command.RoleSlugs.Count == 0
            ? null
            : command.RoleExpiresAtUtc;

        (RbacOperationStatus resolveStatus, List<MemberRoleAssignment> assignments, List<MemberAssignedRole> assignedRoles) =
            OrganizationRbacService.ResolveAssignableRoles(context.Permissions, catalog, requestedSlugs, requestedExpires, now);

        if (resolveStatus != RbacOperationStatus.Ok)
        {
            return new ProvisionMemberOutcome(resolveStatus, default);
        }

        EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(assignedRoles, catalog, now);

        MemberId memberId = new(_ids.NewId());
        MemberRecord member = new()
        {
            OrganizationId = context.OrganizationId,
            Id = memberId,
            DisplayName = command.DisplayName.Trim(),
            EmailNormalized = normalizedEmail,
            PasswordHash = _passwordHasher.HashPassword(command.InitialPassword),
            MustChangePassword = command.MustChangePassword,
            PermissionEpoch = 1,
            Role = effective.ToSummaryRole(),
            Capabilities = effective.ToSummaryCapabilities(),
            Status = MemberStatus.Active,
            CreatedAt = now,
        };

        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            TargetMemberId = memberId,
            Action = AuditActionKind.MemberProvisioned,
            CreatedAt = now,
        };

        await _store
            .CreateProvisionedMemberAsync(context.OrganizationId, member, assignments, audit, ct)
            .ConfigureAwait(false);

        return new ProvisionMemberOutcome(RbacOperationStatus.Ok, memberId);
    }

    /// <inheritdoc />
    public async Task<RbacOperationStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.PasswordChangeOwn))
        {
            return RbacOperationStatus.Forbidden;
        }

        if (string.IsNullOrWhiteSpace(command.NewPassword) || command.NewPassword.Length < 8)
        {
            return RbacOperationStatus.Invalid;
        }

        MemberRecord? member = await _store
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (member is null || member.Status != MemberStatus.Active)
        {
            return RbacOperationStatus.NotFound;
        }

        if (!string.IsNullOrWhiteSpace(member.PasswordHash)
            && !_passwordHasher.VerifyPassword(command.CurrentPassword, member.PasswordHash))
        {
            return RbacOperationStatus.Forbidden;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string newHash = _passwordHasher.HashPassword(command.NewPassword);
        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = _ids.NewId(),
            ActorMemberId = context.MemberId,
            TargetMemberId = context.MemberId,
            Action = AuditActionKind.PasswordChanged,
            CreatedAt = now,
        };

        await _store
            .UpdateMemberPasswordAsync(context.OrganizationId, context.MemberId, newHash, mustChangePassword: false, audit, ct)
            .ConfigureAwait(false);

        return RbacOperationStatus.Ok;
    }

    private static DeviceSessionRecord CreateNewDeviceSession(
        OrganizationId organizationId,
        MemberId memberId,
        Guid deviceId,
        string deviceName,
        Guid sessionGuid,
        byte[] tokenHash,
        DateTimeOffset now)
        => new()
        {
            OrganizationId = organizationId,
            Id = new DeviceSessionId(sessionGuid),
            MemberId = memberId,
            DeviceId = deviceId,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Nx Client" : deviceName.Trim(),
            TokenHash = tokenHash,
            CreatedAt = now,
            LastSeenAt = now,
            IdleExpiresAt = now + s_idleSessionLifetime,
            AbsoluteExpiresAt = now + s_absoluteSessionLifetime,
            RevocationEpoch = 1,
        };

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Warning,
        Message = "Detected retired token reuse for organization {OrganizationId}, member {MemberId}, session {SessionId}; revoked session.")]
    private static partial void LogTokenReuseDetected(ILogger logger, Guid organizationId, Guid memberId, Guid sessionId);
}
