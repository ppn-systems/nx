// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Sessions;

/// <summary>Email and password sign-in: validate, look up, verify, then reject or complete.</summary>
internal sealed class PasswordSignInFlow
{
    private static readonly Action<ILogger, string, Exception?> s_signInAuditFailed = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(2002, "SignInAuditFailed"),
        "Could not append the failed sign-in audit row ({ExceptionType}).");

    private const int MaxAttempts = 2;

    private readonly IOrganizationStore _organizationStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly ConnectionAuthThrottle _authThrottle;
    private readonly IMemberPermissionResolver _permissionResolver;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly IAuditLogWriter _auditWriter;
    private readonly string _dummyPasswordHash;
    private readonly SessionRevoker _revoker;
    private readonly IOpenSessionConnections? _openSessions;

    public PasswordSignInFlow(
        IOrganizationStore organizationStore,
        IMemberDirectoryReader memberDirectory,
        IDeviceSessionStore sessionStore,
        ConnectionAuthThrottle authThrottle,
        IMemberPermissionResolver permissionResolver,
        TimeProvider timeProvider,
        ILogger logger,
        IAuditLogWriter auditWriter,
        SessionRevoker revoker,
        IOpenSessionConnections? openSessions)
    {
        _revoker = revoker;
        _openSessions = openSessions;
        _organizationStore = organizationStore;
        _memberDirectory = memberDirectory;
        _sessionStore = sessionStore;
        _authThrottle = authThrottle;
        _permissionResolver = permissionResolver;
        _timeProvider = timeProvider;
        _logger = logger;
        _auditWriter = auditWriter;
        _dummyPasswordHash = Pbkdf2.Encoded.Hash("nx-constant-time-dummy-password-guard");
    }

    public async Task<SignInWithPasswordOutcome> SignInAsync(SignInWithPasswordCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!TryValidate(command, out string normalizedSlug, out string normalizedEmail))
        {
            return Failed(IdentityAuthFailure.InvalidRequest);
        }

        string accountKey = ConnectionAuthThrottle.BuildAccountKey(normalizedSlug, normalizedEmail);

        // The member can change between the verification and the session write. The write then refuses, and the sign-in
        // is judged again against the account as it is now.
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            SignInWithPasswordOutcome? outcome = await this.AttemptAsync(command, accountKey, normalizedSlug, normalizedEmail, ct).ConfigureAwait(false);
            if (outcome is not null)
            {
                return outcome;
            }
        }

        // The account changed under every attempt: the caller has to try again later.
        return Failed(IdentityAuthFailure.RateLimited);
    }

    /// <summary>One verification and session write; <see langword="null"/> when the member changed in between.</summary>
    private async Task<SignInWithPasswordOutcome?> AttemptAsync(
        SignInWithPasswordCommand command,
        string accountKey,
        string normalizedSlug,
        string normalizedEmail,
        CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_authThrottle.IsAccountLocked(accountKey, now))
        {
            return Failed(IdentityAuthFailure.RateLimited);
        }

        (OrganizationRecord? organization, MemberRecord? member) = await this.LookUpAsync(normalizedSlug, normalizedEmail, ct).ConfigureAwait(false);

        if (!this.VerifyPassword(command.Password, member) || organization is null || member is null)
        {
            return await this.RejectCredentialsAsync(command.ConnectionKey, accountKey, organization, member, now, ct).ConfigureAwait(false);
        }

        // The password is proven: only now may the account state be revealed.
        IdentityAuthFailure signInGate = AccountAccessPolicy.EvaluateSignIn(organization.Status, member.Status);
        if (signInGate != IdentityAuthFailure.None)
        {
            await this.AppendSignInFailureAsync(organization.Id, member.Id, signInGate, TimeSpan.Zero, now, ct).ConfigureAwait(false);
            return Failed(signInGate);
        }

        return await this.CompleteAsync(command, accountKey, organization, member, now, ct).ConfigureAwait(false);
    }

    private static SignInWithPasswordOutcome Failed(IdentityAuthFailure failure)
        => new() { Succeeded = false, Failure = failure };

    private static bool TryValidate(SignInWithPasswordCommand command, out string normalizedSlug, out string normalizedEmail)
    {
        normalizedEmail = string.Empty;
        normalizedSlug = IdentityValidationPolicy.NormalizeSlug(command.OrganizationSlug);
        return command.DeviceId != Guid.Empty
            && IdentityValidationPolicy.IsValidSlug(normalizedSlug)
            && EmailAddressNormalizer.TryNormalize(command.Email, out normalizedEmail)
            && !string.IsNullOrEmpty(command.Password)
            && command.Password.Length <= IdentityValidationPolicy.MaxPasswordLength;
    }

    private async Task<(OrganizationRecord? Organization, MemberRecord? Member)> LookUpAsync(
        string normalizedSlug,
        string normalizedEmail,
        CancellationToken ct)
    {
        OrganizationRecord? organization = await _organizationStore
            .GetOrganizationBySlugAsync(normalizedSlug, ct)
            .ConfigureAwait(false);

        MemberRecord? member = organization is null
            ? null
            : await _memberDirectory
                .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
                .ConfigureAwait(false);

        return (organization, member);
    }

    // Exactly one PBKDF2 verification on every path (real hash or the dummy), never short-circuited,
    // so unknown organization / unknown email / disabled / suspended are indistinguishable by reply or timing.
    private bool VerifyPassword(string password, MemberRecord? member)
    {
        bool hashPresent = member is not null && !string.IsNullOrWhiteSpace(member.PasswordHash);
        bool passwordMatches = Pbkdf2.Encoded.Verify(password, hashPresent ? member!.PasswordHash! : _dummyPasswordHash);
        return hashPresent && passwordMatches;
    }

    private async Task<SignInWithPasswordOutcome> RejectCredentialsAsync(
        ulong connectionKey,
        string accountKey,
        OrganizationRecord? organization,
        MemberRecord? member,
        DateTimeOffset now,
        CancellationToken ct)
    {
        bool disconnect = _authThrottle.RecordFailedAttempt(connectionKey);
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

    private async Task<SignInWithPasswordOutcome?> CompleteAsync(
        SignInWithPasswordCommand command,
        string accountKey,
        OrganizationRecord organization,
        MemberRecord member,
        DateTimeOffset now,
        CancellationToken ct)
    {
        (string token, byte[] tokenHash) = SessionToken.Mint();
        DeviceSessionRecord newSession = DeviceSessionRecord.CreateNew(
            organization.Id,
            member.Id,
            command.DeviceId,
            command.DeviceName,
            tokenHash,
            now,
            organization.SignInRules);

        AuditLogEntry audit = AuditLogEntry.Create(
            organization.Id,
            member.Id,
            AuditAction.PasswordSignInSucceeded,
            now,
            targetMemberId: member.Id,
            targetSessionId: newSession.Id);

        DeviceSessionId[] openSessions = _openSessions is null
            ? []
            : [.. _openSessions.ListOpenSessions()
                .Where(s => s.OrganizationId == organization.Id && s.MemberId == member.Id)
                .Select(static s => s.SessionId)];

        PasswordSignInWrite? written = await _sessionStore
            .CompletePasswordSignInAsync(
                organization.Id,
                member,
                newSession,
                audit,
                openSessions,
                ended => AuditLogEntry.Create(
                    organization.Id,
                    member.Id,
                    AuditAction.SessionRevoked,
                    now,
                    targetMemberId: member.Id,
                    targetSessionId: ended,
                    detailJson: AuditDetail.SessionEnded((int)SessionRevokeReason.DeviceLimit)),
                ct)
            .ConfigureAwait(false);
        if (written is null)
        {
            return null;
        }

        DeviceSessionRecord persisted = written.Session;

        // After the commit: push invalidation and disconnect of the devices the limit ended.
        await _revoker.DisconnectRevokedSessionsAsync(organization.Id, member.Id, written.EndedSessions, SessionRevokeReason.DeviceLimit, ct).ConfigureAwait(false);

        _authThrottle.ClearConnection(command.ConnectionKey);
        _authThrottle.ClearAccount(accountKey);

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
            OrganizationName = organization.Name,
            OrganizationLogoObjectId = organization.LogoObjectId,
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
}
