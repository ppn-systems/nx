// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Oidc;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Registry;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Orchestrates OIDC sign-in, tenant registry verification, invite binding, opaque session token rotation,
/// retired token-reuse theft revocation, and per-organization device revocation.
/// </summary>
public sealed partial class IdentitySessionService : IIdentitySessionService
{
    private static readonly TimeSpan s_rotationOverlapWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_idleSessionLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan s_absoluteSessionLifetime = TimeSpan.FromDays(90);

    private readonly IIdentityStore _store;
    private readonly IOidcTokenVerifier _oidcVerifier;
    private readonly CachingTenantRegistryDecorator _tenantRegistry;
    private readonly ConnectionNonceStore _nonceStore;
    private readonly IRealtimePublisher _realtime;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IdentitySessionService> _logger;
    private readonly string _serverId;

    /// <summary>Initializes a new <see cref="IdentitySessionService"/>.</summary>
    public IdentitySessionService(
        IIdentityStore store,
        IOidcTokenVerifier oidcVerifier,
        CachingTenantRegistryDecorator tenantRegistry,
        ConnectionNonceStore nonceStore,
        IRealtimePublisher realtime,
        IIdGenerator ids,
        TimeProvider timeProvider,
        ILogger<IdentitySessionService> logger,
        string serverId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(oidcVerifier);
        ArgumentNullException.ThrowIfNull(tenantRegistry);
        ArgumentNullException.ThrowIfNull(nonceStore);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);

        _store = store;
        _oidcVerifier = oidcVerifier;
        _tenantRegistry = tenantRegistry;
        _nonceStore = nonceStore;
        _realtime = realtime;
        _ids = ids;
        _timeProvider = timeProvider;
        _logger = logger;
        _serverId = serverId;
    }

    /// <inheritdoc />
    public BeginOidcSignInOutcome BeginOidcSignIn(ulong connectionKey)
    {
        if (!_nonceStore.TryIssueNonce(connectionKey, out string nonce, out DateTimeOffset expiresAtUtc))
        {
            return new BeginOidcSignInOutcome(false, IdentityAuthFailureReason.RateLimited, string.Empty, default);
        }

        return new BeginOidcSignInOutcome(true, IdentityAuthFailureReason.None, nonce, expiresAtUtc);
    }

    /// <inheritdoc />
    public async Task<CompleteOidcSignInOutcome> CompleteOidcSignInAsync(
        CompleteOidcSignInCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.DeviceId == Guid.Empty
            || (string.IsNullOrWhiteSpace(command.IdToken) && string.IsNullOrWhiteSpace(command.AuthorizationCode)))
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.InvalidRequest };
        }

        IReadOnlyList<string> activeNonces = _nonceStore.GetActiveNonces(command.ConnectionKey);
        if (activeNonces.Count == 0)
        {
            bool shouldDisconnect = _nonceStore.RecordFailedAttempt(command.ConnectionKey);
            return new CompleteOidcSignInOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.NonceMismatch,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        OidcVerificationOutcome verification = await _oidcVerifier.VerifyAsync(
            new OidcVerificationRequest
            {
                Provider = command.Provider,
                AllowedNonces = activeNonces,
                IdToken = command.IdToken,
                AuthorizationCode = command.AuthorizationCode,
                CodeVerifier = command.CodeVerifier,
                RedirectUri = command.RedirectUri,
            },
            ct).ConfigureAwait(false);

        if (verification.Status != OidcVerificationStatus.Verified || verification.Claims is null)
        {
            bool shouldDisconnect = _nonceStore.RecordFailedAttempt(command.ConnectionKey);
            return new CompleteOidcSignInOutcome
            {
                Succeeded = false,
                Failure = MapOidcFailure(verification.Status),
                ShouldDisconnect = shouldDisconnect,
            };
        }

        VerifiedOidcClaims claims = verification.Claims;
        if (!_nonceStore.TryConsumeNonce(command.ConnectionKey, claims.Nonce))
        {
            bool shouldDisconnect = _nonceStore.RecordFailedAttempt(command.ConnectionKey);
            return new CompleteOidcSignInOutcome
            {
                Succeeded = false,
                Failure = IdentityAuthFailureReason.NonceMismatch,
                ShouldDisconnect = shouldDisconnect,
            };
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ExternalIdentityBinding? binding = await _store
            .FindExternalIdentityAsync(claims.Provider, claims.IssuerKey, claims.Subject, ct)
            .ConfigureAwait(false);

        if (binding is not null)
        {
            return await this.CompleteExistingBindingSignInAsync(binding, claims, command, now, ct).ConfigureAwait(false);
        }

        return await this.CompleteFirstSignInFromInviteAsync(claims, command, now, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        if (deviceId == Guid.Empty || !SessionTokenCodec.TryHashToken(sessionToken, out byte[] presentedHash))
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

        bool isCurrentToken = SessionTokenCodec.HashesEqual(presentedHash, session.TokenHash);
        bool isValidOverlap = !isCurrentToken
            && session.PrevTokenHash is not null
            && session.PrevValidUntil is not null
            && session.PrevValidUntil > now
            && SessionTokenCodec.HashesEqual(presentedHash, session.PrevTokenHash);

        if (!isCurrentToken && !isValidOverlap)
        {
            // Either expired prev_token_hash or retired_hash_1..3 reuse -> treat as token theft and revoke immediately.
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

        RegistrySessionEvaluation registryEval = await _tenantRegistry.EvaluateExistingSessionAsync(
            new RegistryOrganizationQuery
            {
                RegistryOrganizationId = organization.RegistryOrganizationId,
                ServerId = _serverId,
            },
            new RegistryAccountQuery
            {
                RegistryOrganizationId = organization.RegistryOrganizationId,
                Provider = "session",
                IssuerKey = organization.RegistryOrganizationId,
                Subject = member.Id.Value.ToString("D"),
            },
            ct).ConfigureAwait(false);

        if (registryEval.Verdict == RegistrySessionVerdict.Suspended)
        {
            _ = await _store.RevokeAllOrganizationSessionsAsync(organizationId, SessionRevokeReason.OrganizationSuspended, now, ct).ConfigureAwait(false);
            await _realtime.DisconnectOrganizationAsync(organizationId, SessionRevokeReason.OrganizationSuspended, ct).ConfigureAwait(false);
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.OrganizationSuspended };
        }

        if (registryEval.Verdict == RegistrySessionVerdict.NotRegistered)
        {
            _ = await _store.RevokeAllMemberSessionsAsync(
                organizationId,
                member.Id,
                SessionRevokeReason.AccountDisabled,
                now,
                new AuditLogEntry
                {
                    OrganizationId = organizationId,
                    Id = _ids.NewId(),
                    TargetMemberId = member.Id,
                    Action = AuditActionKind.AccountDisabled,
                    CreatedAt = now,
                },
                ct).ConfigureAwait(false);
            await _realtime.DisconnectMemberAsync(organizationId, member.Id, SessionRevokeReason.AccountDisabled, ct).ConfigureAwait(false);
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.AccountDisabled };
        }

        if (registryEval.Verdict is not (RegistrySessionVerdict.Allowed or RegistrySessionVerdict.AllowedViaGrace))
        {
            return new AuthenticateSessionOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.RegistryUnavailable };
        }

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
                Role = member.Role,
                Capabilities = member.Capabilities,
                RevocationEpoch = session.RevocationEpoch,
            };
        }

        (string newToken, byte[] newTokenHash) = SessionTokenCodec.MintToken();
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
            Role = member.Role,
            Capabilities = member.Capabilities,
            RevocationEpoch = rotated.RevocationEpoch,
        };
    }

    /// <inheritdoc />
    public async Task SignOutAsync(NxRequestContext context, bool allDevices, CancellationToken ct = default)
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
        NxRequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default)
    {
        if (targetSessionId.IsEmpty)
        {
            return RevokeSessionStatus.NotFound;
        }

        bool isSelf = targetMemberId.IsEmpty || targetMemberId == context.MemberId;
        if (!isSelf && !RolePermissions.HasPermission(context.Role, context.Capabilities, NxPermissionKind.SessionRevokeAny))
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

    private async Task<CompleteOidcSignInOutcome> CompleteExistingBindingSignInAsync(
        ExternalIdentityBinding binding,
        VerifiedOidcClaims claims,
        CompleteOidcSignInCommand command,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationRecord organization = binding.Organization;
        MemberRecord member = binding.Member;

        if (!string.IsNullOrWhiteSpace(command.OrganizationSlugHint)
            && !string.Equals(command.OrganizationSlugHint.Trim(), organization.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.NotProvisioned };
        }

        if (!IsIdpAllowedForOrganization(organization, claims))
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.TenantNotAllowed };
        }

        if (organization.Status == OrganizationStatus.Suspended)
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.OrganizationSuspended };
        }

        if (member.Status != MemberStatus.Active)
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.AccountDisabled };
        }

        CompleteOidcSignInOutcome? registryFailure = await this.VerifyRegistryForNewSignInAsync(organization, member.Id, claims, now, ct).ConfigureAwait(false);
        if (registryFailure is not null)
        {
            return registryFailure;
        }

        (string token, byte[] tokenHash) = SessionTokenCodec.MintToken();
        DeviceSessionRecord newSession = CreateNewDeviceSession(organization.Id, member.Id, command, _ids.NewId(), tokenHash, now);
        ExternalIdentityRecord updatedIdentity = binding.Identity with { LastSeenAt = now };
        AuditLogEntry audit = new()
        {
            OrganizationId = organization.Id,
            Id = _ids.NewId(),
            ActorMemberId = member.Id,
            TargetMemberId = member.Id,
            TargetSessionId = newSession.Id,
            Action = AuditActionKind.SignInSucceeded,
            CreatedAt = now,
        };

        DeviceSessionRecord persisted = await _store
            .CreateOrReplaceDeviceSessionAsync(organization.Id, updatedIdentity, newSession, audit, ct)
            .ConfigureAwait(false);

        return BuildSignInSuccessOutcome(organization, member, persisted, token);
    }

    private async Task<CompleteOidcSignInOutcome> CompleteFirstSignInFromInviteAsync(
        VerifiedOidcClaims claims,
        CompleteOidcSignInCommand command,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (!claims.EmailVerified || !EmailAddressNormalizer.TryNormalize(claims.EmailNormalized, out string normalizedEmail))
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.NotProvisioned };
        }

        string? slugHint = string.IsNullOrWhiteSpace(command.OrganizationSlugHint) ? null : command.OrganizationSlugHint.Trim();
        IReadOnlyList<OrganizationRecord> candidates = await _store
            .ListCandidateOrganizationsForSignInAsync(claims.Provider, claims.GoogleHostedDomain, claims.EntraTenantId, slugHint, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < candidates.Count; i++)
        {
            OrganizationRecord organization = candidates[i];
            if (!IsIdpAllowedForOrganization(organization, claims))
            {
                continue;
            }

            AccountInviteRecord? invite = await _store
                .FindPendingInviteByEmailAsync(organization.Id, normalizedEmail, now, ct)
                .ConfigureAwait(false);
            if (invite is null)
            {
                continue;
            }

            MemberRecord? member = await _store.GetMemberAsync(organization.Id, invite.MemberId, ct).ConfigureAwait(false);
            if (member is null || member.Status != MemberStatus.Invited)
            {
                continue;
            }

            if (organization.Status == OrganizationStatus.Suspended)
            {
                return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.OrganizationSuspended };
            }

            CompleteOidcSignInOutcome? registryFailure = await this.VerifyRegistryForNewSignInAsync(organization, member.Id, claims, now, ct).ConfigureAwait(false);
            if (registryFailure is not null)
            {
                return registryFailure;
            }

            (string token, byte[] tokenHash) = SessionTokenCodec.MintToken();
            DeviceSessionRecord newSession = CreateNewDeviceSession(organization.Id, member.Id, command, _ids.NewId(), tokenHash, now);
            ExternalIdentityRecord identity = new()
            {
                Provider = claims.Provider,
                IssuerKey = claims.IssuerKey,
                Subject = claims.Subject,
                OrganizationId = organization.Id,
                MemberId = member.Id,
                BoundAt = now,
                LastSeenAt = now,
            };
            AuditLogEntry audit = new()
            {
                OrganizationId = organization.Id,
                Id = _ids.NewId(),
                ActorMemberId = member.Id,
                TargetMemberId = member.Id,
                TargetSessionId = newSession.Id,
                Action = AuditActionKind.InviteBound,
                CreatedAt = now,
            };

            DeviceSessionRecord persisted = await _store
                .CompleteFirstSignInFromInviteAsync(organization.Id, invite.Id, identity, newSession, audit, ct)
                .ConfigureAwait(false);

            MemberRecord activeMember = member with { Status = MemberStatus.Active };
            return BuildSignInSuccessOutcome(organization, activeMember, persisted, token);
        }

        return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.NotProvisioned };
    }

    private async Task<CompleteOidcSignInOutcome?> VerifyRegistryForNewSignInAsync(
        OrganizationRecord organization,
        MemberId memberId,
        VerifiedOidcClaims claims,
        DateTimeOffset now,
        CancellationToken ct)
    {
        RegistryResult<RegistryOrganization> orgCheck = await _tenantRegistry.CheckOrganizationAsync(
            new RegistryOrganizationQuery
            {
                RegistryOrganizationId = organization.RegistryOrganizationId,
                IdpIssuerKey = claims.IssuerKey,
                GoogleHostedDomain = claims.GoogleHostedDomain,
                ServerId = _serverId,
            },
            ct).ConfigureAwait(false);

        if (!orgCheck.IsSuccess)
        {
            IdentityAuthFailureReason reason = MapRegistryErrorToAuthFailure(orgCheck.Error);
            if (orgCheck.Error?.Code == RegistryErrorCode.Suspended)
            {
                _ = await _store.RevokeAllOrganizationSessionsAsync(organization.Id, SessionRevokeReason.OrganizationSuspended, now, ct).ConfigureAwait(false);
                await _realtime.DisconnectOrganizationAsync(organization.Id, SessionRevokeReason.OrganizationSuspended, ct).ConfigureAwait(false);
            }

            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = reason };
        }

        if (orgCheck.Value!.Status != RegistryOrganizationStatus.Registered)
        {
            if (orgCheck.Value.Status == RegistryOrganizationStatus.Suspended)
            {
                _ = await _store.RevokeAllOrganizationSessionsAsync(organization.Id, SessionRevokeReason.OrganizationSuspended, now, ct).ConfigureAwait(false);
                await _realtime.DisconnectOrganizationAsync(organization.Id, SessionRevokeReason.OrganizationSuspended, ct).ConfigureAwait(false);
                return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.OrganizationSuspended };
            }

            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = IdentityAuthFailureReason.NotProvisioned };
        }

        RegistryResult<RegistryAccount> accountCheck = await _tenantRegistry.CheckAccountAsync(
            new RegistryAccountQuery
            {
                RegistryOrganizationId = organization.RegistryOrganizationId,
                Provider = claims.Provider == IdentityProviderKind.Google ? "google" : "entra",
                IssuerKey = claims.IssuerKey,
                Subject = claims.Subject,
                NormalizedEmail = claims.EmailNormalized,
            },
            ct).ConfigureAwait(false);

        if (!accountCheck.IsSuccess)
        {
            return new CompleteOidcSignInOutcome { Succeeded = false, Failure = MapRegistryErrorToAuthFailure(accountCheck.Error) };
        }

        if (accountCheck.Value!.Status == RegistryAccountStatus.Registered)
        {
            return null;
        }

        _ = await _store.RevokeAllMemberSessionsAsync(
            organization.Id,
            memberId,
            SessionRevokeReason.AccountDisabled,
            now,
            new AuditLogEntry
            {
                OrganizationId = organization.Id,
                Id = _ids.NewId(),
                TargetMemberId = memberId,
                Action = AuditActionKind.AccountDisabled,
                CreatedAt = now,
            },
            ct).ConfigureAwait(false);
        await _realtime.DisconnectMemberAsync(organization.Id, memberId, SessionRevokeReason.AccountDisabled, ct).ConfigureAwait(false);

        return new CompleteOidcSignInOutcome
        {
            Succeeded = false,
            Failure = accountCheck.Value.Status == RegistryAccountStatus.Disabled
                ? IdentityAuthFailureReason.AccountDisabled
                : IdentityAuthFailureReason.NotProvisioned,
        };
    }

    private static bool IsIdpAllowedForOrganization(OrganizationRecord organization, VerifiedOidcClaims claims)
    {
        if (claims.Provider == IdentityProviderKind.Google)
        {
            if (!claims.EmailVerified)
            {
                return false;
            }

            if (organization.AllowedGoogleDomains.Count == 0)
            {
                return organization.AllowConsumerGoogle;
            }

            if (!string.IsNullOrWhiteSpace(claims.GoogleHostedDomain))
            {
                for (int i = 0; i < organization.AllowedGoogleDomains.Count; i++)
                {
                    if (string.Equals(organization.AllowedGoogleDomains[i], claims.GoogleHostedDomain, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            return organization.AllowConsumerGoogle;
        }

        if (string.IsNullOrWhiteSpace(claims.EntraTenantId) || organization.AllowedEntraTenants.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < organization.AllowedEntraTenants.Count; i++)
        {
            if (string.Equals(organization.AllowedEntraTenants[i], claims.EntraTenantId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static DeviceSessionRecord CreateNewDeviceSession(
        OrganizationId organizationId,
        MemberId memberId,
        CompleteOidcSignInCommand command,
        Guid sessionGuid,
        byte[] tokenHash,
        DateTimeOffset now)
        => new()
        {
            OrganizationId = organizationId,
            Id = new DeviceSessionId(sessionGuid),
            MemberId = memberId,
            DeviceId = command.DeviceId,
            DeviceName = string.IsNullOrWhiteSpace(command.DeviceName) ? "Nx Client" : command.DeviceName.Trim(),
            TokenHash = tokenHash,
            CreatedAt = now,
            LastSeenAt = now,
            IdleExpiresAt = now + s_idleSessionLifetime,
            AbsoluteExpiresAt = now + s_absoluteSessionLifetime,
            RevocationEpoch = 1,
        };

    private static CompleteOidcSignInOutcome BuildSignInSuccessOutcome(
        OrganizationRecord organization,
        MemberRecord member,
        DeviceSessionRecord session,
        string token)
        => new()
        {
            Succeeded = true,
            Failure = IdentityAuthFailureReason.None,
            SessionToken = token,
            OrganizationId = organization.Id,
            MemberId = member.Id,
            DeviceSessionId = session.Id,
            DeviceId = session.DeviceId,
            DisplayName = member.DisplayName,
            Role = member.Role,
            Capabilities = member.Capabilities,
            RevocationEpoch = session.RevocationEpoch,
            HomeWebSocketUrl = organization.HomeWebSocketUrl ?? string.Empty,
        };

    private static IdentityAuthFailureReason MapOidcFailure(OidcVerificationStatus status)
        => status switch
        {
            OidcVerificationStatus.NonceMismatch => IdentityAuthFailureReason.NonceMismatch,
            OidcVerificationStatus.TenantNotAllowed => IdentityAuthFailureReason.TenantNotAllowed,
            OidcVerificationStatus.ProviderUnavailable => IdentityAuthFailureReason.RegistryUnavailable,
            OidcVerificationStatus.Verified or OidcVerificationStatus.InvalidToken => IdentityAuthFailureReason.InvalidToken,
            _ => IdentityAuthFailureReason.InvalidToken,
        };

    private static IdentityAuthFailureReason MapRegistryErrorToAuthFailure(RegistryError? error)
        => error?.Code switch
        {
            RegistryErrorCode.Suspended => IdentityAuthFailureReason.OrganizationSuspended,
            RegistryErrorCode.NotRegistered => IdentityAuthFailureReason.NotProvisioned,
            RegistryErrorCode.RateLimited or RegistryErrorCode.Unavailable => IdentityAuthFailureReason.RegistryUnavailable,
            RegistryErrorCode.Expired or RegistryErrorCode.InvalidRequest or RegistryErrorCode.Unauthorized or null => IdentityAuthFailureReason.ServerUnactivated,
            _ => IdentityAuthFailureReason.ServerUnactivated,
        };

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Warning,
        Message = "Detected retired token reuse for organization {OrganizationId}, member {MemberId}, session {SessionId}; revoked session.")]
    private static partial void LogTokenReuseDetected(ILogger logger, Guid organizationId, Guid memberId, Guid sessionId);
}
