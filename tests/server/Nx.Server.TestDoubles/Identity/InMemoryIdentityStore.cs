// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Server.TestDoubles.Identity;

public sealed class InMemoryIdentityStore : IOrganizationStore, IMemberDirectoryReader, IMemberCredentialStore, IMemberAdministrationStore, IDeviceSessionStore, IOrganizationRoleStore, IMemberRoleBatchStore, IAuditLogReader, IPrivacyNoticeStore, IAuditLogWriter, ILocalDataKeyShareStore
{
    private readonly Lock _gate = new();
    private long _nextRoleRevision = 1;
    private readonly Dictionary<OrganizationId, OrganizationRecord> _organizations = new();
    private readonly Dictionary<(OrganizationId Organization, MemberId Member), MemberRecord> _members = new();
    private readonly HashSet<(OrganizationId Organization, MemberId Member)> _erased = [];
    private readonly Dictionary<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> _sessions = new();
    private readonly Dictionary<(OrganizationId Organization, RoleId Role), OrganizationRoleDefinition> _roles = new();
    private readonly Dictionary<(OrganizationId Organization, MemberId Member), List<MemberRoleAssignment>> _memberRoles = new();
    private readonly List<(string HashKey, OrganizationId Organization, DeviceSessionId Session)> _tokenLookup = [];
    private readonly Dictionary<(OrganizationId Organization, DeviceSessionId Session), byte[]?[]> _retiredSlots = new();
    private readonly List<AuditLogEntry> _audits = [];
    private readonly Dictionary<(OrganizationId Organization, MemberId Member, int Version), DateTimeOffset> _privacyAcks = new();
    private readonly Dictionary<(OrganizationId Organization, MemberId Member), byte[]> _localDataKeyShares = new();

    public Task<byte[]?> GetOrCreateAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        byte[] candidate,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        lock (_gate)
        {
            if (_organizations.GetValueOrDefault(organizationId)?.Status != OrganizationStatus.Active
                || !_members.TryGetValue((organizationId, memberId), out MemberRecord? member)
                || member.Status != MemberStatus.Active
                || member.MustChangePassword
                || !_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? session)
                || session.MemberId != memberId
                || !IsLive(session, nowUtc))
            {
                return Task.FromResult<byte[]?>(null);
            }

            if (!_localDataKeyShares.TryGetValue((organizationId, memberId), out byte[]? share))
            {
                share = [.. candidate];
                _localDataKeyShares.Add((organizationId, memberId), share);
            }

            return Task.FromResult<byte[]?>([.. share]);
        }
    }

    public Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_organizations.GetValueOrDefault(organizationId));
        }
    }

    public Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slug);
        string normalized = slug.Trim();
        lock (_gate)
        {
            OrganizationRecord? match = _organizations.Values.FirstOrDefault(
                o => string.Equals(o.Slug, normalized, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(match);
        }
    }

    public Task<MemberRecord?> FindMemberByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(normalizedEmail);
        string target = normalizedEmail.Trim();
        lock (_gate)
        {
            MemberRecord? match = _members.Values.FirstOrDefault(
                m => m.OrganizationId == organizationId
                    && string.Equals(m.EmailNormalized, target, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(match);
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
                        new DeviceSessionTokenMatch(_tokenLookup[i].Organization, _tokenLookup[i].Session));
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

    public Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        lock (_gate)
        {
            Dictionary<MemberId, StorageObjectId> pictures = [];
            for (int i = 0; i < memberIds.Count; i++)
            {
                if (!_erased.Contains((organizationId, memberIds[i]))
                    && _members.TryGetValue((organizationId, memberIds[i]), out MemberRecord? member)
                    && member.AvatarObjectId is { } picture)
                {
                    pictures[memberIds[i]] = picture;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<MemberId, StorageObjectId>>(pictures);
        }
    }

    public Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        lock (_gate)
        {
            Dictionary<MemberId, MemberStatus> statuses = [];
            for (int i = 0; i < memberIds.Count; i++)
            {
                if (_members.TryGetValue((organizationId, memberIds[i]), out MemberRecord? member))
                {
                    statuses[memberIds[i]] = member.Status;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<MemberId, MemberStatus>>(statuses);
        }
    }

    public Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(
        OrganizationId organizationId,
        string text,
        MemberSearchCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        ArgumentNullException.ThrowIfNull(text);
        string needle = Fold(text);
        lock (_gate)
        {
            List<MemberSearchRow> rows =
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId && m.Status == MemberStatus.Active)
                    .Select(static m => new MemberSearchRow(m, Fold(m.DisplayName)))
                    .Where(r => r.SortName.Contains(needle, StringComparison.Ordinal)
                        || Fold(r.Member.EmailNormalized ?? string.Empty).Contains(needle, StringComparison.Ordinal))
                    .Where(r => after is not { } cursor
                        || string.CompareOrdinal(r.SortName, cursor.SortName) > 0
                        || (r.SortName == cursor.SortName && r.Member.Id.Value.CompareTo(cursor.MemberId.Value) > 0))
                    .OrderBy(static r => r.SortName, StringComparer.Ordinal)
                    .ThenBy(static r => r.Member.Id.Value)
                    .Take(limit),
            ];
            return Task.FromResult<IReadOnlyList<MemberSearchRow>>(rows);
        }
    }

    // Stands in for lower(nx_unaccent(...)) on the names tests use.
    private static string Fold(string value)
    {
        StringBuilder folded = new(value.Length);
        foreach (char c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                _ = folded.Append(char.ToLowerInvariant(c) == 'đ' ? 'd' : char.ToLowerInvariant(c));
            }
        }

        return folded.ToString();
    }

    public Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<AdminMemberRow> rows =
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId)
                    .OrderBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static m => m.Id.Value)
                    .Select(m => new AdminMemberRow
                    {
                        Id = m.Id,
                        DisplayName = m.DisplayName,
                        EmailNormalized = m.EmailNormalized,
                        Status = m.Status,
                        MustChangePassword = m.MustChangePassword,
                        RoleGrants = this.RoleGrantsLocked(organizationId, m.Id, nowUtc),
                        LastSeenAt = this.LastSeenLocked(m),
                        CreatedAt = m.CreatedAt,
                        ActiveSessionCount = _sessions.Values.Count(s =>
                            s.OrganizationId == organizationId
                            && s.MemberId == m.Id
                            && IsLive(s, nowUtc)),
                    }),
            ];
            return Task.FromResult<IReadOnlyList<AdminMemberRow>>(rows);
        }
    }

    private DateTimeOffset? LastSeenLocked(MemberRecord member)
    {
        if (_erased.Contains((member.OrganizationId, member.Id)))
        {
            return null;
        }

        DateTimeOffset? session = _sessions.Values
            .Where(s => s.OrganizationId == member.OrganizationId && s.MemberId == member.Id)
            .Max(static s => (DateTimeOffset?)s.LastSeenAt);
        return session > member.LastSeenAt || member.LastSeenAt is null ? session : member.LastSeenAt;
    }

    public Task<IReadOnlyList<DeviceSessionRecord>> ListActiveDeviceSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<DeviceSessionRecord> list =
            [
                .. _sessions.Values
                    .Where(s => s.OrganizationId == organizationId && s.MemberId == memberId && IsLive(s, nowUtc))
                    .OrderByDescending(static s => s.LastSeenAt)
                    .ThenByDescending(static s => s.Id.Value)
                    .Take(Math.Clamp(limit, 1, 500)),
            ];
            return Task.FromResult<IReadOnlyList<DeviceSessionRecord>>(list);
        }
    }

    public Task<MemberMutationOutcome> DisableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.NotFound));
            }

            if (member.Status == MemberStatus.Disabled)
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Unchanged));
            }

            if (this.IsLastPermanentOwnerLocked(organizationId, memberId, nowUtc))
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Conflict));
            }

            _members[(organizationId, memberId)] = member with { Status = MemberStatus.Disabled };
            List<DeviceSessionId> revoked = this.RevokeAllLocked(organizationId, memberId, reason, nowUtc);
            _audits.Add(auditEntry);
            return Task.FromResult(new MemberMutationOutcome(MemberMutationStatus.Applied, revoked));
        }
    }

    public Task<MemberMutationOutcome> EnableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.NotFound));
            }

            if (member.Status != MemberStatus.Disabled)
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Unchanged));
            }

            _members[(organizationId, memberId)] = member with { Status = MemberStatus.Active };
            _audits.Add(auditEntry);
            return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Applied));
        }
    }

    public Task<MemberMutationOutcome> UpdateMemberIdentityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string? displayName,
        string? emailNormalized,
        Func<bool, bool, AuditLogEntry> auditFor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditFor);
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.NotFound));
            }

            bool nameChanges = displayName is not null && !string.Equals(member.DisplayName, displayName, StringComparison.Ordinal);
            bool emailChanges = emailNormalized is not null && !string.Equals(member.EmailNormalized, emailNormalized, StringComparison.Ordinal);
            if (!nameChanges && !emailChanges)
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Unchanged));
            }

            bool duplicate = emailChanges && _members.Values.Any(m =>
                m.OrganizationId == organizationId
                && m.Id != memberId
                && string.Equals(m.EmailNormalized, emailNormalized, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Conflict));
            }

            _members[(organizationId, memberId)] = member with
            {
                DisplayName = nameChanges ? displayName! : member.DisplayName,
                EmailNormalized = emailChanges ? emailNormalized! : member.EmailNormalized,
            };
            _audits.Add(auditFor(nameChanges, emailChanges));
            return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.Applied));
        }
    }

    public Task<MemberMutationOutcome> ResetMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
            {
                return Task.FromResult(MemberMutationOutcome.Of(MemberMutationStatus.NotFound));
            }

            _members[(organizationId, memberId)] = member with { PasswordHash = newPasswordHash, MustChangePassword = true };
            List<DeviceSessionId> revoked = this.RevokeAllLocked(organizationId, memberId, reason, nowUtc);
            _audits.Add(auditEntry);
            return Task.FromResult(new MemberMutationOutcome(MemberMutationStatus.Applied, revoked));
        }
    }

    private static bool IsLive(DeviceSessionRecord session, DateTimeOffset nowUtc)
        => session.RevokedAt is null && session.IdleExpiresAt > nowUtc && session.AbsoluteExpiresAt > nowUtc;

    private List<MemberRoleGrant> RoleGrantsLocked(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc)
    {
        List<MemberRoleGrant> grants = [];
        if (_memberRoles.TryGetValue((organizationId, memberId), out List<MemberRoleAssignment>? assignments))
        {
            foreach (MemberRoleAssignment assignment in assignments)
            {
                if (assignment.IsLiveAt(nowUtc) && _roles.TryGetValue((organizationId, assignment.RoleId), out OrganizationRoleDefinition? role))
                {
                    grants.Add(new MemberRoleGrant(role.Slug, assignment.ExpiresAtUtc));
                }
            }
        }

        return [.. grants.OrderByDescending(g => _roles.Values.First(r => r.OrganizationId == organizationId && r.Slug == g.Slug).Priority).ThenBy(static g => g.Slug, StringComparer.Ordinal)];
    }

    private List<string> EffectiveRoleSlugsLocked(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc)
    {
        List<string> slugs = [];
        if (_memberRoles.TryGetValue((organizationId, memberId), out List<MemberRoleAssignment>? assignments))
        {
            List<OrganizationRoleDefinition> roles = [];
            for (int i = 0; i < assignments.Count; i++)
            {
                if ((assignments[i].ExpiresAtUtc is not { } expires || expires > nowUtc)
                    && _roles.TryGetValue((organizationId, assignments[i].RoleId), out OrganizationRoleDefinition? def))
                {
                    roles.Add(def);
                }
            }

            slugs.AddRange(roles.OrderByDescending(static r => r.Priority).ThenBy(static r => r.Slug, StringComparer.Ordinal).Select(static r => r.Slug));
        }

        return slugs;
    }

    private List<DeviceSessionId> RevokeAllLocked(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc)
    {
        List<DeviceSessionId> revoked = [];
        foreach (KeyValuePair<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
        {
            if (kv.Key.Organization == organizationId && kv.Value.MemberId == memberId && kv.Value.RevokedAt is null)
            {
                _sessions[kv.Key] = kv.Value with
                {
                    RevokedAt = nowUtc,
                    RevokeReason = reason,
                    RevocationEpoch = kv.Value.RevocationEpoch + 1,
                };
                _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == kv.Key.Session);
                revoked.Add(kv.Key.Session);
            }
        }

        return revoked;
    }

    public Task<(OpStatus Status, MemberRecord? Member)> UpdateMemberProfileAsync(
        OrganizationId organizationId,
        MemberRecord updatedMember,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updatedMember);
        _ = ct;
        lock (_gate)
        {
            if (!_members.ContainsKey((organizationId, updatedMember.Id)))
            {
                return Task.FromResult<(OpStatus, MemberRecord?)>((OpStatus.NotFound, null));
            }

            _members[(organizationId, updatedMember.Id)] = updatedMember;
            return Task.FromResult<(OpStatus, MemberRecord?)>((OpStatus.Ok, updatedMember));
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
                || !BitwiseOperations.FixedTimeEquals(existing.TokenHash, expectedCurrentTokenHash))
            {
                return Task.FromResult<DeviceSessionRecord?>(null);
            }

            if (existing.RetiredHash3 is not null)
            {
                string evictedHex = Convert.ToHexString(existing.RetiredHash3);
                _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == sessionId && string.Equals(t.HashKey, evictedHex, StringComparison.Ordinal));
            }

            // Double-only shift history (newest first); the record exposes only the oldest slot.
            byte[]?[] slots = _retiredSlots.GetValueOrDefault((organizationId, sessionId)) ?? new byte[]?[3];
            byte[]?[] shifted = [existing.PrevTokenHash, slots[0], slots[1]];
            _retiredSlots[(organizationId, sessionId)] = shifted;

            DeviceSessionRecord rotated = existing with
            {
                RetiredHash3 = slots[1],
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

    /// <summary>When set, a re-issue fails as it does when its audit row cannot be written: nothing changes.</summary>
    public bool FailReissueAudit { get; set; }

    public Task<bool> TouchDeviceSessionForReissueAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] currentTokenHash,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? existing)
                || existing.RevokedAt is not null
                || !BitwiseOperations.FixedTimeEquals(existing.TokenHash, currentTokenHash))
            {
                return Task.FromResult(false);
            }

            if (this.FailReissueAudit)
            {
                throw new InvalidOperationException("The audit row could not be written.");
            }

            _sessions[(organizationId, sessionId)] = existing with
            {
                LastSeenAt = nowUtc,
                IdleExpiresAt = newIdleExpiresAt,
            };
            _audits.Add(auditEntry);
            return Task.FromResult(true);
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

    public Task<IReadOnlyList<DeviceSessionId>> RenewOpenSessionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<DeviceSessionId> sessionIds,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        DateTimeOffset renewIfExpiringBefore,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        lock (_gate)
        {
            List<DeviceSessionId> live = [];
            foreach (DeviceSessionId sessionId in sessionIds)
            {
                if (!_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? existing) || !IsLive(existing, nowUtc))
                {
                    continue;
                }

                live.Add(sessionId);
                DateTimeOffset renewBefore = renewIfExpiringBefore < existing.AbsoluteExpiresAt ? renewIfExpiringBefore : existing.AbsoluteExpiresAt;
                // Once clamped to the absolute expiry only last_seen_at moves, after the same time as before.
                bool clampedDue = existing.IdleExpiresAt >= existing.AbsoluteExpiresAt
                    && existing.LastSeenAt < nowUtc - (newIdleExpiresAt - renewIfExpiringBefore);
                if (existing.IdleExpiresAt < renewBefore || clampedDue)
                {
                    _sessions[(organizationId, sessionId)] = existing with
                    {
                        LastSeenAt = nowUtc,
                        IdleExpiresAt = newIdleExpiresAt < existing.AbsoluteExpiresAt ? newIdleExpiresAt : existing.AbsoluteExpiresAt,
                    };
                }
            }

            return Task.FromResult<IReadOnlyList<DeviceSessionId>>(live);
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
            _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == sessionId);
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
            foreach (KeyValuePair<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
            {
                if (kv.Key.Organization == organizationId && kv.Value.MemberId == memberId && kv.Value.RevokedAt is null)
                {
                    _sessions[kv.Key] = kv.Value with
                    {
                        RevokedAt = nowUtc,
                        RevokeReason = reason,
                        RevocationEpoch = kv.Value.RevocationEpoch + 1,
                    };
                    _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == kv.Key.Session);
                    revoked.Add(kv.Key.Session);
                }
            }

            _audits.Add(auditEntry);
            return Task.FromResult<IReadOnlyList<DeviceSessionId>>(revoked);
        }
    }

    public Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(organization);

        lock (_gate)
        {
            if (!_organizations.Values.Any(o => o.Id != organization.Id && string.Equals(o.Slug, organization.Slug, StringComparison.Ordinal)))
            {
                // As the SQL upsert: it never writes the sign-in rules.
                OrganizationRecord? stored = _organizations.GetValueOrDefault(organization.Id);
                _organizations[organization.Id] = organization with
                {
                    SignInRules = stored?.SignInRules ?? SignInRules.Default,
                    SignInRulesVersion = stored?.SignInRulesVersion ?? 0,
                };
            }

            return Task.CompletedTask;
        }
    }

    public Task<SignInRulesWrite> SetSignInRulesAsync(
        OrganizationId organizationId,
        SignInRules rules,
        int expectedVersion,
        Func<SignInRules, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            if (!_organizations.TryGetValue(organizationId, out OrganizationRecord? organization))
            {
                return Task.FromResult(SignInRulesWrite.NotFound);
            }

            if (organization.SignInRulesVersion != expectedVersion)
            {
                return Task.FromResult(SignInRulesWrite.Stale);
            }

            if (organization.SignInRules == rules)
            {
                return Task.FromResult(SignInRulesWrite.Saved);
            }

            _organizations[organizationId] = organization with { SignInRules = rules, SignInRulesVersion = expectedVersion + 1 };
            foreach (KeyValuePair<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
            {
                if (kv.Key.Organization == organizationId && kv.Value.RevokedAt is null)
                {
                    _sessions[kv.Key] = Shortened(kv.Value, rules);
                }
            }

            _audits.Add(audit(organization.SignInRules));
            return Task.FromResult(SignInRulesWrite.Saved);
        }
    }

    public Task<(OpStatus Status, OrganizationProfile? Changed)> RenameOrganizationAsync(
        OrganizationId organizationId,
        MemberId actorId,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_organizations.TryGetValue(organizationId, out OrganizationRecord? organization))
            {
                return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.NotFound, null));
            }

            if (organization.Name == name)
            {
                return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.Ok, null));
            }

            _organizations[organizationId] = organization with { Name = name };
            _audits.Add(AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationRenamed, nowUtc));
            return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.Ok, new OrganizationProfile(name, organization.LogoObjectId)));
        }
    }

    /// <summary>Accepts any object id: the committed-object check and the deletion queue are PostgreSQL's.</summary>
    public Task<(OpStatus Status, OrganizationProfile? Changed)> SetOrganizationLogoAsync(
        OrganizationId organizationId,
        MemberId actorId,
        StorageObjectId? logoObjectId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_organizations.TryGetValue(organizationId, out OrganizationRecord? organization))
            {
                return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.NotFound, null));
            }

            if (organization.LogoObjectId == logoObjectId)
            {
                return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.Ok, null));
            }

            _organizations[organizationId] = organization with { LogoObjectId = logoObjectId };
            _audits.Add(AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationLogoChanged, nowUtc));
            return Task.FromResult<(OpStatus, OrganizationProfile?)>((OpStatus.Ok, new OrganizationProfile(organization.Name, logoObjectId)));
        }
    }

    public Task<OpStatus> SetChatReceiptsEnabledAsync(
        OrganizationId organizationId,
        MemberId actorId,
        bool enabled,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_organizations.TryGetValue(organizationId, out OrganizationRecord? organization))
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            if (organization.ChatReceiptsEnabled != enabled)
            {
                _organizations[organizationId] = organization with { ChatReceiptsEnabled = enabled };
                _audits.Add(AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    enabled ? AuditAction.ChatReceiptsEnabled : AuditAction.ChatReceiptsDisabled,
                    nowUtc));
            }

            return Task.FromResult(OpStatus.Ok);
        }
    }

    // PostgreSQL orders uuid byte-wise (big-endian); Guid.CompareTo does not, so compare bytes explicitly.
    private static int CompareUuid(Guid left, Guid right)
    {
        Span<byte> l = stackalloc byte[16];
        Span<byte> r = stackalloc byte[16];
        _ = left.TryWriteBytes(l, bigEndian: true, out _);
        _ = right.TryWriteBytes(r, bigEndian: true, out _);
        return l.SequenceCompareTo(r);
    }

    public Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _audits.Add(entry with { OrganizationId = organizationId });
        }

        return Task.CompletedTask;
    }

    public Task<PrivacyAckRecord?> GetLatestAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            PrivacyAckRecord? latest = null;
            foreach (KeyValuePair<(OrganizationId Organization, MemberId Member, int Version), DateTimeOffset> pair in _privacyAcks)
            {
                if (pair.Key.Organization == organizationId && pair.Key.Member == memberId
                    && (latest is null || pair.Key.Version > latest.Version))
                {
                    latest = new PrivacyAckRecord(pair.Key.Version, pair.Value);
                }
            }

            return Task.FromResult(latest);
        }
    }

    public Task<bool> AcknowledgeAsync(OrganizationId organizationId, MemberId memberId, int version, DateTimeOffset at, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_privacyAcks.TryAdd((organizationId, memberId, version), at));
        }
    }

    /// <summary>Snapshot of every audit entry appended so far, for assertions.</summary>
    public IReadOnlyList<AuditLogEntry> AuditEntriesSnapshot()
    {
        lock (_gate)
        {
            return [.. _audits];
        }
    }

    public Task<AuditLogPage> ListAuditLogAsync(
        OrganizationId organizationId,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        lock (_gate)
        {
            int limit = Math.Clamp(query.Limit, 1, 101);
            List<AuditLogListItem> result = [];
            List<AuditLogEntry> matching = [.. _audits
                .Where(a => a.OrganizationId == organizationId
                    && (query.ActorMemberId is null || a.ActorMemberId == query.ActorMemberId)
                    && (query.Actions.Count == 0 || query.Actions.Contains(a.Action))
                    && (query.TargetMemberId is null || a.TargetMemberId == query.TargetMemberId)
                    && (query.FromUtc is null || a.CreatedAt >= query.FromUtc)
                    && (query.ToUtc is null || a.CreatedAt < query.ToUtc))
                .OrderByDescending(static a => a.Id, Comparer<Guid>.Create(CompareUuid))];
            IEnumerable<AuditLogEntry> page = query.AfterId is { } after
                ? matching.Where(a => CompareUuid(a.Id, after) > 0).TakeLast(limit)
                : matching.Where(a => query.BeforeId is null || CompareUuid(a.Id, query.BeforeId.Value) < 0).Take(limit);
            foreach (AuditLogEntry a in page)
            {
                result.Add(new AuditLogListItem
                {
                    Entry = a,
                    ActorDisplayName = a.ActorMemberId is { } actor && _members.TryGetValue((organizationId, actor), out MemberRecord? am) ? am.DisplayName : string.Empty,
                    TargetMemberDisplayName = a.TargetMemberId is { } tm && _members.TryGetValue((organizationId, tm), out MemberRecord? tmr) ? tmr.DisplayName : string.Empty,
                });
            }

            return Task.FromResult(new AuditLogPage(result, PageTotal.Of(matching.Count, query.CountCap)));
        }
    }

    public Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            _members[(organizationId, member.Id)] = member;
            _memberRoles[(organizationId, member.Id)] = [.. roleAssignments.DistinctBy(static a => a.RoleId)];
            _audits.Add(auditEntry);
            return Task.CompletedTask;
        }
    }

    private bool HasEmailLocked(OrganizationId organizationId, string? email)
        => email is not null && _members.Values.Any(m => m.OrganizationId == organizationId && string.Equals(m.EmailNormalized, email, StringComparison.Ordinal));

    public Task<OpStatus> TryCreateMemberWithDecidedRolesAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        RoleCatalogStamp decidedOn,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (this.CatalogChangedLocked(organizationId, decidedOn))
            {
                return Task.FromResult(OpStatus.Stale);
            }

            if (this.HasEmailLocked(organizationId, member?.EmailNormalized))
            {
                return Task.FromResult(OpStatus.Conflict);
            }

            _ = this.CreateProvisionedMemberAsync(organizationId, member!, roleAssignments, auditEntry, ct);
            return Task.FromResult(OpStatus.Ok);
        }
    }

    public Task<bool> TryCreateFirstMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_members.Keys.Any(k => k.Organization == organizationId))
            {
                return Task.FromResult(false);
            }

            _ = this.CreateProvisionedMemberAsync(organizationId, member!, roleAssignments, auditEntry, ct);
            return Task.FromResult(true);
        }
    }

    public Task<bool> HasAnyMemberAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_members.Keys.Any(k => k.Organization == organizationId));
        }
    }

    public Task<PasswordSignInWrite?> CompletePasswordSignInAsync(
        OrganizationId organizationId,
        MemberRecord verifiedMember,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        IReadOnlyList<DeviceSessionId> openSessions,
        Func<DeviceSessionId, AuditLogEntry> endedAudit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verifiedMember);
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);
        ArgumentNullException.ThrowIfNull(openSessions);
        ArgumentNullException.ThrowIfNull(endedAudit);

        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, verifiedMember.Id), out MemberRecord? member)
                || member.Status != verifiedMember.Status
                || !string.Equals(member.PasswordHash, verifiedMember.PasswordHash, StringComparison.Ordinal))
            {
                return Task.FromResult<PasswordSignInWrite?>(null);
            }

            if (member.Status == MemberStatus.Invited)
            {
                _members[(organizationId, member.Id)] = member with
                {
                    Status = MemberStatus.Active,
                };
            }

            SignInRules rules = _organizations.GetValueOrDefault(organizationId)?.SignInRules ?? SignInRules.Default;
            DeviceSessionRecord stored = Shortened(newSession, rules);
            this.InsertSessionLocked(organizationId, stored);
            _audits.Add(auditEntry);
            List<DeviceSessionId> ended = this.EndSessionsOverDeviceLimitLocked(organizationId, stored, rules.MaxDevices, openSessions);
            foreach (DeviceSessionId sessionId in ended)
            {
                _audits.Add(endedAudit(sessionId));
            }

            return Task.FromResult<PasswordSignInWrite?>(new PasswordSignInWrite(stored, ended));
        }
    }

    public Task<IReadOnlyList<DeviceSessionId>?> ChangeOwnPasswordAsync(
        OrganizationId organizationId,
        MemberRecord verifiedMember,
        string newPasswordHash,
        DeviceSessionId? keptSessionId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verifiedMember);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, verifiedMember.Id), out MemberRecord? member)
                || member.Status != MemberStatus.Active
                || !string.Equals(member.PasswordHash, verifiedMember.PasswordHash, StringComparison.Ordinal))
            {
                return Task.FromResult<IReadOnlyList<DeviceSessionId>?>(null);
            }

            _members[(organizationId, member.Id)] = member with
            {
                PasswordHash = newPasswordHash,
                MustChangePassword = false,
            };

            List<DeviceSessionId> revoked = [];
            if (keptSessionId is { } kept)
            {
                foreach (KeyValuePair<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
                {
                    if (kv.Key.Organization == organizationId
                        && kv.Value.MemberId == member.Id
                        && kv.Key.Session != kept
                        && kv.Value.RevokedAt is null)
                    {
                        _sessions[kv.Key] = kv.Value with
                        {
                            RevokedAt = nowUtc,
                            RevokeReason = reason,
                            RevocationEpoch = kv.Value.RevocationEpoch + 1,
                        };
                        _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == kv.Key.Session);
                        revoked.Add(kv.Key.Session);
                    }
                }
            }

            _audits.Add(auditEntry);
            return Task.FromResult<IReadOnlyList<DeviceSessionId>?>(revoked);
        }
    }

    public Task EnsureSystemRolesSeededAsync(
        OrganizationId organizationId,
        IReadOnlyList<OrganizationRoleDefinition> systemRoles,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(systemRoles);

        lock (_gate)
        {
            for (int i = 0; i < systemRoles.Count; i++)
            {
                OrganizationRoleDefinition role = systemRoles[i];
                bool exists = _roles.Values.Any(
                    r => r.OrganizationId == organizationId
                        && string.Equals(r.Slug, role.Slug, StringComparison.OrdinalIgnoreCase));
                if (!exists)
                {
                    _roles[(organizationId, role.Id)] = role with { Revision = ++_nextRoleRevision };
                }
            }

            return Task.CompletedTask;
        }
    }

    public Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OrganizationRoleDefinition> result =
            [
                .. _roles.Values
                    .Where(r => r.OrganizationId == organizationId)
                    .OrderByDescending(static r => r.Priority)
                    .ThenBy(static r => r.Slug, StringComparer.Ordinal),
            ];
            return Task.FromResult(result);
        }
    }

    public Task<MemberPermissionInputs> LoadMemberPermissionInputsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(this.ReadPermissionInputsLocked(organizationId, memberId));
        }
    }

    public Task<SessionResumeSnapshot?> LoadSessionResumeSnapshotAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue((organizationId, sessionId), out DeviceSessionRecord? session))
            {
                return Task.FromResult<SessionResumeSnapshot?>(null);
            }

            MemberRecord? member = _members.GetValueOrDefault((organizationId, session.MemberId));
            return Task.FromResult<SessionResumeSnapshot?>(new SessionResumeSnapshot
            {
                Session = session,
                Organization = _organizations.GetValueOrDefault(organizationId),
                Member = member,
                Permissions = member is null
                    ? new MemberPermissionInputs { Assignments = [], Catalog = [] }
                    : this.ReadPermissionInputsLocked(organizationId, memberId: session.MemberId),
            });
        }
    }

    public Task<IReadOnlyList<MemberPermissionRefresh>> RefreshMemberRoleSummariesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        bool keepSummaryWithoutAssignments,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        lock (_gate)
        {
            List<MemberPermissionRefresh> result = new(memberIds.Count);
            foreach (MemberId memberId in memberIds.Distinct())
            {
                if (!_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
                {
                    continue;
                }

                MemberPermissionInputs inputs = this.ReadPermissionInputsLocked(organizationId, memberId);
                EffectivePermissionSet? next = inputs.Assignments.Count > 0
                    ? EffectivePermissionSet.FromAssignedRoles(inputs.Assignments, inputs.Catalog, nowUtc)
                    : keepSummaryWithoutAssignments ? null : EffectivePermissionSet.Empty;
                int nextEpoch = member.PermissionEpoch + 1;
                _members[(organizationId, memberId)] = member with
                {
                    Role = next?.ToSummaryRole() ?? member.Role,
                    Capabilities = next?.ToSummaryCapabilities() ?? member.Capabilities,
                    PermissionEpoch = nextEpoch,
                };
                result.Add(new MemberPermissionRefresh(memberId, next, nextEpoch));
            }

            return Task.FromResult<IReadOnlyList<MemberPermissionRefresh>>(result);
        }
    }

    public Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoleId> roleIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        HashSet<RoleId> targetSet = [.. roleIds];

        lock (_gate)
        {
            List<MemberId> matches = [];
            foreach (KeyValuePair<(OrganizationId Organization, MemberId Member), List<MemberRoleAssignment>> kv in _memberRoles)
            {
                if (kv.Key.Organization != organizationId)
                {
                    continue;
                }

                for (int i = 0; i < kv.Value.Count; i++)
                {
                    MemberRoleAssignment a = kv.Value[i];
                    if (targetSet.Contains(a.RoleId) && a.IsLiveAt(nowUtc))
                    {
                        matches.Add(kv.Key.Member);
                        break;
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<MemberId>>(matches);
        }
    }

    private bool CatalogChangedLocked(OrganizationId organizationId, RoleCatalogStamp? decidedOn)
        => decidedOn is { } expected
            && expected != RoleCatalogStamp.Of([.. _roles.Values.Where(r => r.OrganizationId == organizationId)]);

    public Task<RoleUpsertOutcome> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            if (this.CatalogChangedLocked(organizationId, decidedOn))
            {
                return Task.FromResult(new RoleUpsertOutcome(CatalogChanged: true, Saved: null));
            }

            OrganizationRoleDefinition? existing = _roles.Values.FirstOrDefault(
                r => r.OrganizationId == organizationId
                    && string.Equals(r.Slug, role.Slug, StringComparison.OrdinalIgnoreCase));

            if (role.Revision == 0 ? existing is not null : existing is null || existing.IsSystem || existing.Revision != role.Revision)
            {
                return Task.FromResult(new RoleUpsertOutcome(CatalogChanged: false, Saved: null));
            }

            OrganizationRoleDefinition stored = existing is not null
                ? role with { Id = existing.Id, IsSystem = existing.IsSystem, CreatedAt = existing.CreatedAt }
                : role;
            stored = stored with { Revision = ++_nextRoleRevision };

            _roles[(organizationId, stored.Id)] = stored;
            _audits.Add(auditEntry);
            return Task.FromResult(new RoleUpsertOutcome(CatalogChanged: false, stored));
        }
    }

    public Task<RoleDeleteOutcome> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        RoleId roleId,
        string slug,
        long revision,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            if (this.CatalogChangedLocked(organizationId, decidedOn))
            {
                return Task.FromResult(new RoleDeleteOutcome(CatalogChanged: true, Holders: null));
            }

            OrganizationRoleDefinition? existing = _roles.Values.FirstOrDefault(
                r => r.OrganizationId == organizationId
                    && string.Equals(r.Slug, slug, StringComparison.OrdinalIgnoreCase));

            if (existing is null || existing.IsSystem || existing.Revision != revision)
            {
                return Task.FromResult(new RoleDeleteOutcome(CatalogChanged: false, Holders: null));
            }

            List<MemberId> holders =
            [
                .. _memberRoles
                    .Where(p => p.Key.Organization == organizationId
                        && p.Value.Any(a => a.RoleId == roleId && (a.ExpiresAtUtc is null || a.ExpiresAtUtc > nowUtc)))
                    .Select(static p => p.Key.Member),
            ];

            _ = _roles.Remove((organizationId, existing.Id));
            foreach (List<MemberRoleAssignment> assigned in _memberRoles.Values)
            {
                _ = assigned.RemoveAll(a => a.RoleId == existing.Id);
            }

            _audits.Add(auditEntry);
            return Task.FromResult(new RoleDeleteOutcome(CatalogChanged: false, holders));
        }
    }

    private List<MemberId> ActiveOwnerIdsLocked(OrganizationId organizationId, DateTimeOffset nowUtc)
        => [
            .. _members.Values
                .Where(m => m.OrganizationId == organizationId
                    && m.Status == MemberStatus.Active
                    && this.EffectiveRoleSlugsLocked(organizationId, m.Id, nowUtc).Contains(SystemRoleCatalog.OwnerSlug))
                .Select(static m => m.Id),
        ];

    /// <summary>True when taking the owner role from the member would leave no active owner without an expiry.</summary>
    public bool IsLastPermanentOwner(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return this.IsLastPermanentOwnerLocked(organizationId, memberId, nowUtc);
        }
    }

    /// <summary>The identity half of an erasure: refused for the last permanent owner, else disabled and without roles.</summary>
    internal bool TryEraseMember(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            if (this.IsLastPermanentOwnerLocked(organizationId, memberId, nowUtc))
            {
                return false;
            }

            if (_members.TryGetValue((organizationId, memberId), out MemberRecord? member))
            {
                _members[(organizationId, memberId)] = member with { Status = MemberStatus.Disabled };
                _ = _memberRoles.Remove((organizationId, memberId));
                _ = _erased.Add((organizationId, memberId));
            }

            return true;
        }
    }

    private bool IsLastPermanentOwnerLocked(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc)
    {
        List<MemberId> owners = this.ActiveOwnerIdsLocked(organizationId, nowUtc);
        return owners.Contains(memberId)
            && !owners.Any(owner => owner != memberId
                && _memberRoles[(organizationId, owner)].Any(a => a.ExpiresAtUtc is null
                    && _roles.TryGetValue((organizationId, a.RoleId), out OrganizationRoleDefinition? role)
                    && role.Slug == SystemRoleCatalog.OwnerSlug));
    }

    public Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        bool keepsPermanentOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        IReadOnlyList<MemberRoleGrant>? basedOn,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, targetMemberId), out MemberRecord? member))
            {
                return Task.FromResult(new SetMemberRolesOutcome(MemberMutationStatus.NotFound, 0));
            }

            if (basedOn is not null && !MemberRoleGrant.HoldSameLiveGrants(this.RoleGrantsLocked(organizationId, targetMemberId, nowUtc), basedOn, nowUtc))
            {
                return Task.FromResult(new SetMemberRolesOutcome(MemberMutationStatus.Stale, 0));
            }

            if (this.CatalogChangedLocked(organizationId, decidedOn))
            {
                return Task.FromResult(new SetMemberRolesOutcome(MemberMutationStatus.CatalogChanged, 0));
            }

            if (!keepsPermanentOwnerRole && this.IsLastPermanentOwnerLocked(organizationId, targetMemberId, nowUtc))
            {
                return Task.FromResult(new SetMemberRolesOutcome(MemberMutationStatus.Conflict, 0));
            }

            int nextEpoch = member.PermissionEpoch + 1;
            _memberRoles[(organizationId, targetMemberId)] = [.. roleAssignments.DistinctBy(static a => a.RoleId)];
            MemberPermissionInputs inputs = this.ReadPermissionInputsLocked(organizationId, targetMemberId);
            EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(inputs.Assignments, inputs.Catalog, nowUtc);
            _members[(organizationId, targetMemberId)] = member with
            {
                Role = effective.ToSummaryRole(),
                Capabilities = effective.ToSummaryCapabilities(),
                PermissionEpoch = nextEpoch,
            };
            _audits.Add(auditEntry);
            return Task.FromResult(new SetMemberRolesOutcome(MemberMutationStatus.Applied, nextEpoch, effective));
        }
    }

    private MemberPermissionInputs ReadPermissionInputsLocked(OrganizationId organizationId, MemberId memberId)
    {
        List<MemberAssignedRole> assignments = [];
        if (_memberRoles.TryGetValue((organizationId, memberId), out List<MemberRoleAssignment>? stored))
        {
            for (int i = 0; i < stored.Count; i++)
            {
                if (_roles.TryGetValue((organizationId, stored[i].RoleId), out OrganizationRoleDefinition? def))
                {
                    assignments.Add(new MemberAssignedRole(def, stored[i].ExpiresAtUtc));
                }
            }
        }

        if (assignments.Count == 0)
        {
            return new MemberPermissionInputs { Assignments = [], Catalog = [] };
        }

        return new MemberPermissionInputs
        {
            Assignments =
            [
                .. assignments
                    .OrderByDescending(static r => r.Role.Priority)
                    .ThenBy(static r => r.Role.Slug, StringComparer.Ordinal),
            ],
            Catalog =
            [
                .. _roles.Values
                    .Where(r => r.OrganizationId == organizationId)
                    .OrderByDescending(static r => r.Priority)
                    .ThenBy(static r => r.Slug, StringComparer.Ordinal),
            ],
        };
    }

    private static DeviceSessionRecord Shortened(DeviceSessionRecord session, SignInRules rules)
    {
        DateTimeOffset idle = session.LastSeenAt + rules.IdleLifetime;
        DateTimeOffset absolute = session.CreatedAt + rules.AbsoluteLifetime;
        return session with
        {
            IdleExpiresAt = session.IdleExpiresAt < idle ? session.IdleExpiresAt : idle,
            AbsoluteExpiresAt = session.AbsoluteExpiresAt < absolute ? session.AbsoluteExpiresAt : absolute,
        };
    }

    private List<DeviceSessionId> EndSessionsOverDeviceLimitLocked(
        OrganizationId organizationId,
        DeviceSessionRecord newSession,
        int maxDevices,
        IReadOnlyList<DeviceSessionId> openSessions)
    {
        if (maxDevices == SignInRules.UnlimitedDevices)
        {
            return [];
        }

        DateTimeOffset nowUtc = newSession.CreatedAt;
        List<DeviceSessionId> ended =
        [
            .. _sessions
                .Where(kv => kv.Key.Organization == organizationId
                    && kv.Value.MemberId == newSession.MemberId
                    && kv.Key.Session != newSession.Id
                    && IsLive(kv.Value, nowUtc))
                .OrderByDescending(kv => openSessions.Contains(kv.Key.Session))
                .ThenByDescending(static kv => kv.Value.LastSeenAt)
                .ThenByDescending(static kv => kv.Key.Session.Value, Comparer<Guid>.Create(CompareUuid))
                .Skip(maxDevices - 1)
                .Select(static kv => kv.Key.Session),
        ];

        foreach (DeviceSessionId sessionId in ended)
        {
            DeviceSessionRecord session = _sessions[(organizationId, sessionId)];
            _sessions[(organizationId, sessionId)] = session with
            {
                RevokedAt = nowUtc,
                RevokeReason = SessionRevokeReason.DeviceLimit,
                RevocationEpoch = session.RevocationEpoch + 1,
            };
            _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == sessionId);
        }

        return ended;
    }

    private void InsertSessionLocked(OrganizationId organizationId, DeviceSessionRecord newSession)
    {
        foreach (KeyValuePair<(OrganizationId Organization, DeviceSessionId Session), DeviceSessionRecord> kv in _sessions.ToArray())
        {
            if (kv.Key.Organization == organizationId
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
                _ = _tokenLookup.RemoveAll(t => t.Organization == organizationId && t.Session == kv.Key.Session);
            }
        }

        _sessions[(organizationId, newSession.Id)] = newSession;
        _tokenLookup.Add((Convert.ToHexString(newSession.TokenHash), organizationId, newSession.Id));
    }
}
