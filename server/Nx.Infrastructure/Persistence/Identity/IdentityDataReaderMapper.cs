// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// Maps <see cref="NpgsqlDataReader"/> rows into records of <c>Nx.Domain.Identity</c> and its sub-namespaces.
/// </summary>
internal static class IdentityDataReaderMapper
{
    public static async Task<OrganizationRoleDefinition> ReadRoleDefinitionAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new RoleId(reader.GetGuid(1)),
            Slug = reader.GetString(2),
            DisplayName = reader.GetString(3),
            Priority = reader.GetInt16(4),
            AuthorityTier = (PermissionLevel)(byte)Math.Clamp(reader.GetInt16(5), (short)PermissionLevel.GUEST, (short)PermissionLevel.OWNER),
            IsSystem = reader.GetBoolean(6),
            Permissions = GrantsStillValid(await reader.GetFieldValueAsync<string[]>(7, ct).ConfigureAwait(false)),
            Inherits = await reader.GetFieldValueAsync<string[]>(8, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
            Revision = reader.GetInt64(10),
        };

    // A row may keep a node that no longer exists, which would have the next save of the role refused. Leaving it out can
    // only take a grant away; the row loses it at that save.
    private static string[] GrantsStillValid(string[] stored)
        => Array.TrueForAll(stored, Permissions.IsValidGrantEntry) ? stored : Array.FindAll(stored, Permissions.IsValidGrantEntry);

    public static async Task<OrganizationRecord> ReadOrganizationAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            Id = new OrganizationId(reader.GetGuid(0)),
            Slug = reader.GetString(1),
            Name = reader.GetString(2),
            Status = (OrganizationStatus)reader.GetInt16(3),
            PermissionEpoch = reader.GetInt32(4),
            HomeWebSocketUrl = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(5),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
            ChatReceiptsEnabled = reader.GetBoolean(7),
            LogoObjectId = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false)
                ? null
                : new StorageObjectId(reader.GetGuid(8)),
            SignInRules = new SignInRules(reader.GetInt16(9), reader.GetInt16(10), reader.GetInt16(11), reader.GetInt16(12)),
            SignInRulesVersion = reader.GetInt32(13),
        };

    public static async Task<MemberRecord> ReadMemberAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        string? email = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false) ? null : reader.GetString(3);
        string? passwordHash = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false) ? null : reader.GetString(4);
        DateTimeOffset? lastSeenAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
        StorageObjectId? avatarObjectId = await reader.IsDBNullAsync(12, ct).ConfigureAwait(false)
            ? null
            : new StorageObjectId(reader.GetGuid(12));
        StorageObjectId? coverObjectId = await reader.IsDBNullAsync(13, ct).ConfigureAwait(false)
            ? null
            : new StorageObjectId(reader.GetGuid(13));

        return new MemberRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new MemberId(reader.GetGuid(1)),
            DisplayName = reader.GetString(2),
            EmailNormalized = email,
            PasswordHash = passwordHash,
            MustChangePassword = reader.GetBoolean(5),
            PermissionEpoch = reader.GetInt32(6),
            Role = (OrganizationRole)reader.GetInt16(7),
            Capabilities = (OrganizationCapabilities)reader.GetInt32(8),
            Status = (MemberStatus)(byte)reader.GetInt16(9),
            LastSeenAt = lastSeenAt,
            CreatedAt = createdAt,
            AvatarObjectId = avatarObjectId,
            CoverObjectId = coverObjectId,
            BioDescription = reader.GetString(14),
            Gender = (MemberGender)(byte)Math.Clamp((int)reader.GetInt16(15), 0, 3),
            BirthDay = (byte)Math.Clamp((int)reader.GetInt16(16), 0, 31),
            BirthMonth = (byte)Math.Clamp((int)reader.GetInt16(17), 0, 12),
            BirthYear = reader.GetInt16(18),
            PhoneNumber = reader.GetString(19),
        };
    }

    public static async Task<AdminMemberRow> ReadAdminMemberRowAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        string[] slugs = await reader.GetFieldValueAsync<string[]>(7, ct).ConfigureAwait(false);
        long[] expiries = await reader.GetFieldValueAsync<long[]>(9, ct).ConfigureAwait(false);
        MemberRoleGrant[] grants = new MemberRoleGrant[slugs.Length];
        for (int i = 0; i < grants.Length; i++)
        {
            grants[i] = new MemberRoleGrant(slugs[i], expiries[i] == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(expiries[i]));
        }

        return new()
        {
            Id = new MemberId(reader.GetGuid(0)),
            DisplayName = reader.GetString(1),
            EmailNormalized = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false) ? null : reader.GetString(2),
            Status = (MemberStatus)(byte)reader.GetInt16(3),
            MustChangePassword = reader.GetBoolean(4),
            LastSeenAt = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
            RoleGrants = grants,
            ActiveSessionCount = reader.GetInt32(8),
        };
    }

    public static async Task<DeviceSessionRecord> ReadDeviceSessionAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new DeviceSessionId(reader.GetGuid(1)),
            MemberId = new MemberId(reader.GetGuid(2)),
            DeviceId = reader.GetGuid(3),
            DeviceName = reader.GetString(4),
            TokenHash = await reader.GetFieldValueAsync<byte[]>(5, ct).ConfigureAwait(false),
            PrevTokenHash = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(6, ct).ConfigureAwait(false),
            PrevValidUntil = await reader.IsDBNullAsync(7, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
            RetiredHash3 = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(10, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false),
            LastSeenAt = await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false),
            IdleExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(13, ct).ConfigureAwait(false),
            AbsoluteExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(14, ct).ConfigureAwait(false),
            RevokedAt = await reader.IsDBNullAsync(15, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(15, ct).ConfigureAwait(false),
            RevokeReason = await reader.IsDBNullAsync(16, ct).ConfigureAwait(false)
                ? null
                : (SessionRevokeReason)reader.GetInt16(16),
            RevocationEpoch = reader.GetInt32(17),
        };

    public static string[] ToStringArray(IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return [];
        }

        string[] result = new string[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            result[i] = items[i];
        }

        return result;
    }

    public static async Task<AuditLogEntry> ReadAuditLogEntryAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? actorGuid = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false);
        Guid? targetGuid = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false);
        Guid? sessionGuid = await reader.ReadNullableGuidAsync(4, ct).ConfigureAwait(false);
        Guid? targetId = await reader.ReadNullableGuidAsync(9, ct).ConfigureAwait(false);
        string? detailJson = await reader.ReadNullableStringAsync(6, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false);

        return new AuditLogEntry
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            ActorMemberId = actorGuid is { } a ? new MemberId(a) : null,
            TargetMemberId = targetGuid is { } t ? new MemberId(t) : null,
            TargetSessionId = sessionGuid is { } s ? new DeviceSessionId(s) : null,
            Action = (AuditAction)(byte)reader.GetInt16(5),
            DetailJson = detailJson,
            CreatedAt = createdAt,
            TargetKind = (AuditTargetKind)(byte)reader.GetInt16(8),
            TargetId = targetId,
        };
    }

    public static async Task<AuditLogListItem> ReadAuditLogListItemAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        AuditLogEntry entry = await ReadAuditLogEntryAsync(reader, ct).ConfigureAwait(false);
        return new AuditLogListItem
        {
            Entry = entry,
            ActorDisplayName = reader.GetString(10),
            TargetMemberDisplayName = reader.GetString(11),
        };
    }
}
