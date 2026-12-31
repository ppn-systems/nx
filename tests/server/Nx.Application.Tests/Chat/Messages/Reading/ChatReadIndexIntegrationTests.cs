// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>Shows with <c>EXPLAIN</c> on filled tables that the partial chat indexes serve the statements they were added for.</summary>
[Trait("Category", "Integration")]
public sealed class ChatReadIndexIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task RoomSyncAndNotificationDelete_UseThePartialIndexes()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("idx", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        _ = await _db.AdminScalarAsync<long>(
            """
            WITH filled AS (
                INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, mention_all, created_at)
                SELECT $1, gen_random_uuid(), $2, s, s, $3, 0, 'x', s % 1000 = 0, now()
                FROM generate_series(1, 20000) AS s
                RETURNING 1
            )
            SELECT count(*) FROM filled
            """,
            organization.Value,
            room.Value,
            members[0].Value).ConfigureAwait(true);
        _ = await _db.AdminScalarAsync<long>(
            """
            WITH filled AS (
                INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, attempts, due_at, state)
                SELECT $1, gen_random_uuid(), $3, $2, s, 5, 0, now(), CASE WHEN s % 2 = 0 THEN 1 ELSE 3 END
                FROM generate_series(1, 20000) AS s
                RETURNING 1
            )
            SELECT count(*) FROM filled
            """,
            organization.Value,
            room.Value,
            members[1].Value).ConfigureAwait(true);
        await _db.ExecAdminAsync("ANALYZE room; ANALYZE room_member; ANALYZE message; ANALYZE notification_outbox;").ConfigureAwait(true);

        string sync = await this.ExplainAsync(RoomTimelineSql.SyncRooms, organization.Value, members[1].Value).ConfigureAwait(true);
        Assert.Contains("ix_message_mention_all", sync, StringComparison.Ordinal);

        string delete = await this.ExplainAsync(MessageMutationSql.DeletePendingNotificationsForMessage, organization.Value, room.Value, 500L).ConfigureAwait(true);
        Assert.Contains("ix_notification_outbox_message_pending", delete, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AttachmentReferenceCheck_UsesThePartialIndex()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("file", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        _ = await _db.AdminScalarAsync<long>(
            """
            WITH filled AS (
                INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_object_id, created_at)
                SELECT $1, gen_random_uuid(), $2, s, s, $3, 0, 'x', CASE WHEN s % 50 = 0 THEN gen_random_uuid() END, now()
                FROM generate_series(1, 20000) AS s
                RETURNING 1
            )
            SELECT count(*) FROM filled
            """,
            organization.Value,
            room.Value,
            members[0].Value).ConfigureAwait(true);
        await _db.ExecAdminAsync("ANALYZE message;").ConfigureAwait(true);

        string plan = await this.ExplainAsync(StorageSql.GetAttachmentSendFacts.TrimEnd().TrimEnd(';'), organization.Value, Guid.CreateVersion7(), members[0].Value, Guid.CreateVersion7()).ConfigureAwait(true);
        Assert.Contains("ix_message_attachment_object", plan, StringComparison.Ordinal);
    }

    private async Task<string> ExplainAsync(string sql, params object[] args)
    {
        List<object?[]> rows = await _db.AdminRowsAsync("EXPLAIN " + sql, args).ConfigureAwait(false);
        return string.Join('\n', rows.Select(static r => (string)r[0]!));
    }
}
