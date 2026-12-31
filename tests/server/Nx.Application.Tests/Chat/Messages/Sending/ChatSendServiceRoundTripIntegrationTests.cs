// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Chat.Messages;
using Nx.Application.Chat.Messages;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Chat;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>The round trips of a whole send through the service, with every store it reads or writes behind the relay.</summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class ChatSendServiceRoundTripIntegrationTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private RoomMessagingService _messaging = null!;

    public ChatSendServiceRoundTripIntegrationTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _messaging = new RoomMessagingService(
            new PostgresRoomAccessStore(_relayed),
            new PostgresRoomTimelineStore(_relayed),
            new SendPathHarness.NoopNotifier(),
            _harness.Time,
            NullLogger.Instance,
            new PostgresStorageObjectStore(_relayed),
            new PostgresRoomSendPrecheckStore(_relayed),
            new SilentPresenceNotifier());
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Send_IntoAChannel_ADirectRoom_AndWithAFile_TakesThePinnedNumberOfRoundTrips()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("send-turns", 3).ConfigureAwait(true);
        RoomId channel = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        RoomId direct = await _harness.OpenDirectAsync(organization, members[0], members[1]).ConfigureAwait(true);
        await _harness.ExecAdminAsync($"UPDATE member SET allow_stranger_messages = true WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);

        int channelTurns = await this.MeasureAsync(organization, members[0], channel, file: false).ConfigureAwait(true);
        int directTurns = await this.MeasureAsync(organization, members[0], direct, file: false).ConfigureAwait(true);
        int fileTurns = await this.MeasureAsync(organization, members[0], channel, file: true).ConfigureAwait(true);
        _output.WriteLine($"turns: channel send = {channelTurns}, direct message = {directTurns}, message with a file = {fileTurns}");

        Assert.Equal((5, 5, 6), (channelTurns, directTurns, fileTurns));
    }

    private async Task<int> MeasureAsync(OrganizationId organization, MemberId sender, RoomId room, bool file)
    {
        _ = await this.SendAsync(organization, sender, room, file).ConfigureAwait(false);
        return await this.SendAsync(organization, sender, room, file).ConfigureAwait(false);
    }

    private async Task<int> SendAsync(OrganizationId organization, MemberId sender, RoomId room, bool file)
    {
        StorageObjectId? attachment = file ? await this.CommitFileAsync(organization, sender, room).ConfigureAwait(false) : null;
        SendMessageCommand command = new()
        {
            RoomId = room,
            ClientMessageId = Guid.CreateVersion7(),
            Body = "hello",
            AttachmentObjectId = attachment,
        };

        _relay.Reset();
        SendMessageResult result = await _messaging.SendMessageAsync(_harness.Context(organization, sender), command).ConfigureAwait(false);
        int turns = _relay.Turns;
        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(attachment, result.Message!.AttachmentObjectId);
        return turns;
    }

    private async Task<StorageObjectId> CommitFileAsync(OrganizationId organization, MemberId uploader, RoomId room)
    {
        Guid id = Guid.CreateVersion7();
        await _harness.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{id}', '{uploader.Value}', '{room.Value}', {(short)StorageObjectPurpose.ChatAttachment}, 'k/{id}', 'plan.pdf', 'application/pdf', 10, {(short)StorageObjectStatus.Committed}, now(), now());
            """).ConfigureAwait(false);
        return new StorageObjectId(id);
    }
}
