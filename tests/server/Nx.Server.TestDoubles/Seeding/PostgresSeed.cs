// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Server.TestDoubles.Seeding;

/// <summary>
/// Writes the plain rows a database test starts from: only the columns that have no default. A test that depends on
/// another column writes its own statement. Use the superuser's data source, which row-level security does not apply to,
/// and name the organization of every row.
/// </summary>
public static class PostgresSeed
{
    /// <summary>Writes an active organization.</summary>
    public static Task OrganizationAsync(NpgsqlDataSource source, Guid organization, string slug, string name)
        => InsertAsync(
            source,
            "INSERT INTO organization (id, slug, name, status) VALUES ($1, $2, $3, 1)",
            organization, slug, name);

    /// <summary>Writes a member without an e-mail address or a password.</summary>
    public static Task MemberAsync(
        NpgsqlDataSource source, Guid organization, Guid member, string displayName, OrganizationRole role, MemberStatus status)
        => InsertAsync(
            source,
            "INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ($1, $2, $3, $4, $5)",
            organization, member, displayName, (short)role, (short)status);

    /// <summary>Writes a room without members.</summary>
    public static Task RoomAsync(NpgsqlDataSource source, Guid organization, Guid room, RoomKind kind, string name, Guid createdBy)
        => InsertAsync(
            source,
            "INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ($1, $2, $3, $4, $5)",
            organization, room, (short)kind, name, createdBy);

    /// <summary>Puts a member in a room, with the defaults of the table.</summary>
    public static Task RoomMemberAsync(NpgsqlDataSource source, Guid organization, Guid room, Guid member)
        => InsertAsync(
            source,
            "INSERT INTO room_member (organization_id, room_id, member_id) VALUES ($1, $2, $3)",
            organization, room, member);

    /// <summary>Writes a channel account.</summary>
    public static Task ChannelAccountAsync(
        NpgsqlDataSource source, Guid organization, Guid account, ChannelKind kind, string displayName, ChannelAccountState state, Guid createdBy)
        => InsertAsync(
            source,
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ($1, $2, $3, $4, $5, $6)",
            organization, account, (short)kind, displayName, (short)state, createdBy);

    /// <summary>Writes a customer.</summary>
    public static Task ContactAsync(NpgsqlDataSource source, Guid organization, Guid contact, string displayName)
        => InsertAsync(
            source,
            "INSERT INTO omni_contact (organization_id, id, display_name) VALUES ($1, $2, $3)",
            organization, contact, displayName);

    /// <summary>Writes a conversation; <paramref name="kind"/> is the stored number, 0 unless given.</summary>
    public static Task ConversationAsync(
        NpgsqlDataSource source,
        Guid organization,
        Guid conversation,
        Guid account,
        Guid contact,
        string providerThreadId,
        ConversationState state,
        short kind = 0)
        => InsertAsync(
            source,
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES ($1, $2, $3, $4, $5, $6, $7)",
            organization, conversation, account, contact, providerThreadId, (short)state, kind);

    private static async Task InsertAsync(NpgsqlDataSource source, string sql, params object[] values)
    {
        ArgumentNullException.ThrowIfNull(source);
        NpgsqlCommand command = source.CreateCommand(sql);
        await using (command.ConfigureAwait(false))
        {
            foreach (object value in values)
            {
                _ = command.Parameters.AddWithValue(value);
            }

            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
