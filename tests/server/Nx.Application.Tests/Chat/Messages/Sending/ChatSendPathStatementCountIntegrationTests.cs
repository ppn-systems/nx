// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>
/// Counts the SQL statements one <see cref="RoomMessagingService.SendMessageAsync"/> issues, using <c>pg_stat_statements</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChatSendPathStatementCountIntegrationTests : IAsyncLifetime
{
    private static readonly string[] s_plumbingPrefixes = ["BEGIN", "COMMIT", "ROLLBACK", "SELECT set_config", "DISCARD", "RESET", "DEALLOCATE", "UNLISTEN", "SELECT pg_advisory_unlock_all", "SET SESSION AUTHORIZATION", "CLOSE ALL"];

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync(withStatements: true, withDevices: true).ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SendMessage_StatementCount_IsConstantInRoomSize()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("cnt", 30).ConfigureAwait(true);
        RoomId small = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members[..3]).ConfigureAwait(true);
        RoomId large = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        (int smallCount, _, _) = await this.MeasureAsync(organization, members[0], small).ConfigureAwait(true);
        (int largeCount, _, _) = await this.MeasureAsync(organization, members[0], large).ConfigureAwait(true);

        Assert.Equal(smallCount, largeCount);
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", small.Value).ConfigureAwait(true));
        Assert.Equal(29L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", large.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SendMessage_StatementCount_MatchesDesign()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("des", 4).ConfigureAwait(true);
        MemberId sender = members[0];

        // The direct-message switch is in the precheck batch of every room; outside a direct room it returns no row.
        RoomId channel = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, members).ConfigureAwait(true);
        (int channelCount, int channelPins, string channelReport) = await this.MeasureAsync(organization, sender, channel).ConfigureAwait(true);
        Assert.True(channelCount == 9, channelReport);
        Assert.Equal(2, channelPins);

        RoomId direct = await _db.OpenDirectAsync(organization, sender, members[1]).ConfigureAwait(true);
        (int directCount, int directPins, string directReport) = await this.MeasureAsync(organization, sender, direct).ConfigureAwait(true);
        Assert.True(directCount == 9, directReport);
        Assert.Equal(2, directPins);

        RoomId alone = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, [sender]).ConfigureAwait(true);
        (int aloneCount, int alonePins, string aloneReport) = await this.MeasureAsync(organization, sender, alone).ConfigureAwait(true);
        Assert.True(aloneCount == 8, aloneReport);
        Assert.Equal(2, alonePins);

        ChatStoreAppendResult target = await _db.Timeline.AppendMessageAsync(organization, _db.Request(channel, members[1], "to-quote")).ConfigureAwait(true);
        (int replyCount, int replyPins, string replyReport) = await this.MeasureAsync(organization, sender, channel, target.Message!.Id).ConfigureAwait(true);
        Assert.True(replyCount == 10, replyReport);
        Assert.Equal(2, replyPins);
    }

    private async Task<(int Statements, int Pins, string Report)> MeasureAsync(OrganizationId organization, MemberId sender, RoomId room, MessageId? replyTo = null)
    {
        RoomMessagingService service = _db.CreateMessaging();
        _ = await _db.AdminScalarAsync<string>("SELECT 'x' FROM pg_stat_statements_reset() LIMIT 1").ConfigureAwait(false);

        SendMessageResult result = await service.SendMessageAsync(
            _db.Context(organization, sender),
            new SendMessageCommand { RoomId = room, ClientMessageId = Guid.CreateVersion7(), Body = "hello", ReplyToMessageId = replyTo }).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, result.Status);

        List<object?[]> rows = await _db.AdminRowsAsync(
            """
            SELECT query, calls
            FROM pg_stat_statements
            WHERE userid = (SELECT usesysid FROM pg_user WHERE usename = 'nx_runtime')
              AND dbid = (SELECT oid FROM pg_database WHERE datname = current_database());
            """).ConfigureAwait(false);

        int statements = 0;
        int pins = 0;
        List<string> report = [];
        foreach (object?[] row in rows)
        {
            string query = ((string)row[0]!).TrimStart();
            int calls = (int)(long)row[1]!;
            bool plumbing = s_plumbingPrefixes.Any(p => query.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            if (query.StartsWith("SELECT set_config", StringComparison.OrdinalIgnoreCase))
            {
                pins += calls;
            }

            if (!plumbing)
            {
                statements += calls;
            }

            report.Add($"{(plumbing ? "plumbing" : "statement")} x{calls}: {query.Split('\n')[0]}");
        }

        return (statements, pins, $"counted {statements} statements, {pins} pins:\n" + string.Join('\n', report));
    }
}
