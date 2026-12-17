// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Tests;

public sealed class InMemoryIdentityStore : IIdentityStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<OrganizationId, OrganizationRecord> _organizations = new();
    private readonly Dictionary<(OrganizationId Org, MemberId Member), MemberRecord> _members = new();
    private readonly Dictionary<(IdentityProviderKind Provider, string IssuerKey, string Subject), ExternalIdentityRecord> _identities = new();
    private readonly Dictionary<(OrganizationId Org, InviteId Invite), AccountInviteRecord> _invites = new();
    private readonly Dictionary<(OrganizationId Org, DeviceSessionId Session), DeviceSessionRecord> _sessions = new();
    private readonly List<(string HashKey, OrganizationId Org, DeviceSessionId Session)> _tokenLookup = [];
    private readonly List<AuditLogEntry> _audits = [];

    public Task<ExternalIdentityBinding?> FindExternalIdentityAsync(
        IdentityProviderKind provider,
        string issuerKey,
        string subject,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_identities.TryGetValue((provider, issuerKey, subject), out ExternalIdentityRecord? identity))
            {
                return Task.FromResult<ExternalIdentityBinding?>(null);
            }

            if (!_organizations.TryGetValue(identity.OrganizationId, out OrganizationRecord? org)
                || !_members.TryGetValue((identity.OrganizationId, identity.MemberId), out MemberRecord? member))
            {
                return Task.FromResult<ExternalIdentityBinding?>(null);
            }

            return Task.FromResult<ExternalIdentityBinding?>(new ExternalIdentityBinding(identity, org, member));
        }
    }

    public Task<IReadOnlyList<OrganizationRecord>> ListCandidateOrganizationsForSignInAsync(
        IdentityProviderKind provider,
        string? googleHostedDomain,
        string? entraTenantId,
        string? slugHint,
        CancellationToken ct = default)
    {
        _ = provider;
        _ = googleHostedDomain;
        _ = entraTenantId;

        lock (_gate)
        {
            IEnumerable<OrganizationRecord> query = _organizations.Values.OrderBy(static o => o.CreatedAt);
            if (!string.IsNullOrWhiteSpace(slugHint))
            {
                string trimmed = slugHint.Trim();
                query = query.Where(o => string.Equals(o.Slug, trimmed, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult<IReadOnlyList<OrganizationRecord>>([.. query]);
        }
    }

    public Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_organizations.GetValueOrDefault(organizationId));
        }
    }

    public Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        string key = Convert.ToHexString(tokenHash);
        lock (_gate)
        {
            for (int i = 0; i < _tokenLookup.Count; i++)
            {
                if (string.Equals(_tokenLookup[i].HashKey, key, StringComparison.Ordinal))
                {
                    return Task.FromResult<DeviceSessionTokenMatch?>(
                        new DeviceSessionTokenMatch(_tokenLookup[i].Org, _tokenLookup[i].Session));
                }
            }

            return Task.FromResult<DeviceSessionTokenMatch?>(null);
        }
    }

    public Task<MemberRecord?> GetMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_members.GetValueOrDefault((organizationId, memberId)));
        }
    }

    public Task<AccountInviteRecord?> FindPendingInviteByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            AccountInviteRecord? found = _invites.Values
                .Where(i => i.OrganizationId == organizationId
                    && string.Equals(i.EmailNormalized, normalizedEmail, StringComparison.Ordinal)
                    && i.ConsumedAt is null
                    && i.ExpiresAt > nowUtc)
                .OrderByDescending(static i => i.CreatedAt)
                .FirstOrDefault();

            return Task.FromResult(found);
        }
    }

    public Task<DeviceSessionRecord> CompleteFirstSignInFromInviteAsync(
        OrganizationId organizationId,
        InviteId inviteId,
        ExternalIdentityRecord identity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            AccountInviteRecord invite = _invites[(organizationId, inviteId)];
            _invites[(organizationId, inviteId)] = invite with { ConsumedAt = newSession.CreatedAt };

            MemberRecord member = _members[(organizationId, identity.MemberId)];
            _members[(organizationId, identity.MemberId)] = member with
            {
                Status = MemberStatus.Active,
                LastSeenAt = newSession.CreatedAt,
            };

            _identities[(identity.Provider, identity.IssuerKey, identity.Subject)] = identity;
            this.InsertSessionLocked(organizationId, newSession);
            _audits.Add(auditEntry);
            return Task.FromResult(newSession);
        }
    }

    public Task<DeviceSessionRecord> CreateOrReplaceDeviceSessionAsync(
        OrganizationId organizationId,
        ExternalIdentityRecord updatedIdentity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updatedIdentity);
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            _identities[(updatedIdentity.Provider, updatedIdentity.IssuerKey, updatedIdentity.Subject)] = updatedIdentity;
            MemberRecord member = _members[(organizationId, updatedIdentity.MemberId)];
            _members[(organizationId, updatedIdentity.MemberId)] = member with { LastSeenAt = updatedIdentity.LastSeenAt };
            this.InsertSessionLocked(organizationId, newSession);
            _audits.Add(auditEntry);
            return Task.FromResult(newSession);
        }
    }

    public Task<DeviceSessionRecord?> GetDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_sessions.GetValueOrDefault((organizationId, sessionId)));
        }
    }

    public Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] expectedCurrentTokenHash,
        byte[] newTokenHash,
        DateTimeOffset prevValidUntil,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? existing)
                || existing.RevokedAt is not null
                || !CryptographicOperations.FixedTimeEquals(existing.TokenHash, expectedCurrentTokenHash))
            {
                return Task.FromResult<DeviceSessionRecord?>(null);
            }

            if (existing.RetiredHash3 is not null)
            {
                string evictedHex = Convert.ToHexString(existing.RetiredHash3);
                _ = _tokenLookup.RemoveAll(t => t.Org == organizationId && t.Session == sessionId && string.Equals(t.HashKey, evictedHex, StringComparison.Ordinal));
            }

            DeviceSessionRecord rotated = existing with
            {
                RetiredHash3 = existing.RetiredHash2,
                RetiredHash2 = existing.RetiredHash1,
                RetiredHash1 = existing.PrevTokenHash,
                PrevTokenHash = existing.TokenHash,
                PrevValidUntil = prevValidUntil,
                TokenHash = newTokenHash,
                LastSeenAt = nowUtc,
                IdleExpiresAt = newIdleExpiresAt,
            };

            _sessions[(organizationId, sessionId)] = rotated;
            _tokenLookup.Add((Convert.ToHexString(newTokenHash), organizationId, sessionId));
            return Task.FromResult<DeviceSessionRecord?>(rotated);
        }
    }

    public Task TouchDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? existing)
                && existing.RevokedAt is null)
            {
                _sessions[(organizationId, sessionId)] = existing with
                {
                    LastSeenAt = nowUtc,
                    IdleExpiresAt = newIdleExpiresAt,
                };
            }

            return Task.CompletedTask;
        }
    }

    public Task<bool> RevokeDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        MemberId? requiredOwnerMemberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? existing)
                || existing.RevokedAt is not null)
            {
                return Task.FromResult(false);
            }

            if (requiredOwnerMemberId is { } owner && existing.MemberId != owner)
            {
                return Task.FromResult(false);
            }

            _sessions[(organizationId, sessionId)] = existing with
            {
                RevokedAt = nowUtc,
                RevokeReason = reason,
                RevocationEpoch = existing.RevocationEpoch + 1,
            };
            _ = _tokenLookup.RemoveAll(t => t.Org == organizationId && t.Session == sessionId);
            _audits.Add(auditEntry);
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            List<DeviceSessionId> revoked = [];
            foreach (KeyValuePair<(OrganizationId Org, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
            {
                if (kv.Key.Org == organizationId && kv.Value.MemberId == memberId && kv.Value.RevokedAt is null)
                {
                    _sessions[kv.Key] = kv.Value with
                    {
                        RevokedAt = nowUtc,
                        RevokeReason = reason,
                        RevocationEpoch = kv.Value.RevocationEpoch + 1,
                    };
                    _ = _tokenLookup.RemoveAll(t => t.Org == organizationId && t.Session == kv.Key.Session);
                    revoked.Add(kv.Key.Session);
                }
            }

            _audits.Add(auditEntry);
            return Task.FromResult<IReadOnlyList<DeviceSessionId>>(revoked);
        }
    }

    public Task<IReadOnlyList<(MemberId MemberId, DeviceSessionId SessionId)>> RevokeAllOrganizationSessionsAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            List<(MemberId MemberId, DeviceSessionId SessionId)> revoked = [];
            foreach (KeyValuePair<(OrganizationId Org, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
            {
                if (kv.Key.Org == organizationId && kv.Value.RevokedAt is null)
                {
                    _sessions[kv.Key] = kv.Value with
                    {
                        RevokedAt = nowUtc,
                        RevokeReason = reason,
                        RevocationEpoch = kv.Value.RevocationEpoch + 1,
                    };
                    _ = _tokenLookup.RemoveAll(t => t.Org == organizationId && t.Session == kv.Key.Session);
                    revoked.Add((kv.Value.MemberId, kv.Key.Session));
                }
            }

            return Task.FromResult<IReadOnlyList<(MemberId MemberId, DeviceSessionId SessionId)>>(revoked);
        }
    }

    public Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(organization);

        lock (_gate)
        {
            _organizations[organization.Id] = organization;
            return Task.CompletedTask;
        }
    }

    public Task CreateInvitedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        AccountInviteRecord invite,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(invite);

        lock (_gate)
        {
            _members[(organizationId, member.Id)] = member;
            _invites[(organizationId, invite.Id)] = invite;
            return Task.CompletedTask;
        }
    }

    public Task<IReadOnlyList<AuditLogEntry>> ListAuditLogsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<AuditLogEntry> result =
            [
                .. _audits
                    .Where(a => a.OrganizationId == organizationId)
                    .OrderByDescending(static a => a.CreatedAt)
                    .Take(limit),
            ];
            return Task.FromResult(result);
        }
    }

    private void InsertSessionLocked(OrganizationId organizationId, DeviceSessionRecord newSession)
    {
        foreach (KeyValuePair<(OrganizationId Org, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
        {
            if (kv.Key.Org == organizationId
                && kv.Value.MemberId == newSession.MemberId
                && kv.Value.DeviceId == newSession.DeviceId
                && kv.Value.RevokedAt is null)
            {
                _sessions[kv.Key] = kv.Value with
                {
                    RevokedAt = newSession.CreatedAt,
                    RevokeReason = SessionRevokeReason.UserSignOut,
                    RevocationEpoch = kv.Value.RevocationEpoch + 1,
                };
                _ = _tokenLookup.RemoveAll(t => t.Org == organizationId && t.Session == kv.Key.Session);
            }
        }

        _sessions[(organizationId, newSession.Id)] = newSession;
        _tokenLookup.Add((Convert.ToHexString(newSession.TokenHash), organizationId, newSession.Id));
    }
}
