// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="NpgsqlDataReader"/> rows into <c>Nx.Domain.Identity</c> records.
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
            Permissions = await reader.GetFieldValueAsync<string[]>(7, ct).ConfigureAwait(false),
            Inherits = await reader.GetFieldValueAsync<string[]>(8, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
        };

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
        };

    public static async Task<MemberRecord> ReadMemberAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new MemberId(reader.GetGuid(1)),
            DisplayName = reader.GetString(2),
            EmailNormalized = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(3),
            PasswordHash = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(4),
            MustChangePassword = reader.GetBoolean(5),
            PermissionEpoch = reader.GetInt32(6),
            Role = (OrganizationRole)reader.GetInt16(7),
            Capabilities = (OrganizationCapabilities)reader.GetInt32(8),
            Status = (MemberStatus)reader.GetInt16(9),
            LastSeenAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false),
        };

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
            RetiredHash1 = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(8, ct).ConfigureAwait(false),
            RetiredHash2 = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(9, ct).ConfigureAwait(false),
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
}
