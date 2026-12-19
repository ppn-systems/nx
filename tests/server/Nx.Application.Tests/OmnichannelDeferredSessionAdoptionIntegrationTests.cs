// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Tags;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Proves that the omnichannel, routing and storage stores that adopted <see cref="OrganizationDbSession.OpenDeferredAsync"/> save one
/// client-to-server turn per call (measured on a test-local TCP relay), keep tenant isolation and keep their empty-result meanings.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class OmnichannelDeferredSessionAdoptionIntegrationTests : IAsyncLifetime
{
    private const int Repeats = 5;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresOmnichannelTestStores _stores = null!;
    private PostgresRoutingSettingsStore _settings = null!;
    private PostgresAgentAvailabilityStore _availability = null!;
    private PostgresAutoAssignStore _autoAssign = null!;
    private PostgresRoutingQueueStore _queue = null!;
    private PostgresInboxQueryStore _inbox = null!;
    private PostgresQuickReplyStore _quickReplies = null!;
    private PostgresTagStore _tags = null!;
    private PostgresStorageObjectStore _storage = null!;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _memberA;
    private Guid _account;
    private Guid _conversation;
    private Guid _message;
    private Guid _job;
    private Guid _command;
    private Guid _inboundEventId;
    private Guid _topic;
    private Guid _tag;
    private Guid _quickReply;
    private Guid _mediaObject;
    private StorageObjectId _pendingObject;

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
        _stores = new PostgresOmnichannelTestStores(_relayed);
        _settings = new PostgresRoutingSettingsStore(_relayed);
        _availability = new PostgresAgentAvailabilityStore(_relayed);
        _autoAssign = new PostgresAutoAssignStore(_relayed);
        _queue = new PostgresRoutingQueueStore(_relayed);
        _inbox = new PostgresInboxQueryStore(_relayed);
        _quickReplies = new PostgresQuickReplyStore(_relayed);
        _tags = new PostgresTagStore(_relayed);
        _storage = new PostgresStorageObjectStore(_relayed);

        (OrganizationId organizationA, List<MemberId> membersA) = await _harness.SeedOrganizationAsync("omni-def-a", 2).ConfigureAwait(false);
        (OrganizationId organizationB, _) = await _harness.SeedOrganizationAsync("omni-def-b", 1).ConfigureAwait(false);
        _organizationA = organizationA;
        _organizationB = organizationB;
        _memberA = membersA[0];

        await this.SeedAsync(membersA).ConfigureAwait(false);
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

    // ---- Round trips: one fewer client-to-server turn than the OpenAsync reference of the same SQL. ----

    [Fact]
    public async Task ListAutoRoutedAccounts_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p) => _ = p.AddWithValue(_organizationA.Value);

        await this.AssertSavesOneTurnAsync(RoutingSql.ListAutoRoutedAccounts, Bind, commit: false, () => _queue.ListAutoRoutedAccountsAsync(_organizationA)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetAvailability_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_memberA.Value);
        }

        await this.AssertSavesOneTurnAsync(RoutingSql.GetAvailability, Bind, commit: false, () => _availability.GetAvailabilityAsync(_organizationA, _memberA)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetConversation_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_conversation);
        }

        await this.AssertSavesOneTurnAsync(OmnichannelSql.GetConversation, Bind, commit: false, () => _stores.Conversations.GetConversationAsync(_organizationA, _conversation)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetChannelAccount_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_account);
        }

        await this.AssertSavesOneTurnAsync(OmnichannelSql.GetChannelAccount, Bind, commit: false, () => _stores.Accounts.GetChannelAccountAsync(_organizationA, _account)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetRows_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        Guid[] ids = [_conversation];
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_memberA.Value);
            _ = p.AddWithValue(ids);
        }

        await this.AssertSavesOneTurnAsync(InboxQuerySql.GetRows, Bind, commit: false, () => _inbox.GetRowsAsync(_organizationA, _memberA, ids)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetTopic_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_topic);
        }

        await this.AssertSavesOneTurnAsync(QuickReplySql.GetTopic, Bind, commit: false, () => _quickReplies.GetTopicAsync(_organizationA, _topic)).ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkRecalled_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        DateTimeOffset at = DateTimeOffset.UtcNow;
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_message);
            _ = p.AddWithValue(at);
        }

        // The seeded message is inbound, so the recall marks it on the first call only; the SQL is the same either way.
        await this.AssertSavesOneTurnAsync(OmnichannelSql.MarkRecalled, Bind, commit: true, () => _stores.MessageStates.MarkRecalledAsync(_organizationA, _message, at)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetObject_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_pendingObject.Value);
        }

        await this.AssertSavesOneTurnAsync(StorageSql.GetObjectById, Bind, commit: false, () => _storage.GetObjectAsync(_organizationA, _pendingObject)).ConfigureAwait(true);
    }

    // ---- RLS fail-closed: organization B against organization A's ids. ----

    [Fact]
    public async Task SaveSettings_OtherOrganizationAccount_ReturnsNullAndWritesNothing()
    {
        RoutingSettings foreign = new() { ChannelAccountId = _account, Mode = RoutingMode.RoundRobin };
        long before = await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_routing_settings WHERE channel_account_id = $1 AND organization_id = $2;", _account, _organizationA.Value).ConfigureAwait(true);

        RoutingSettings? saved = await _settings.SaveSettingsAsync(_organizationB, foreign, [], false, MemberId.NewVersion7()).ConfigureAwait(true);

        Assert.Null(saved);
        long after = await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_routing_settings WHERE channel_account_id = $1 AND organization_id = $2;", _account, _organizationA.Value).ConfigureAwait(true);
        Assert.Equal(before, after);
        Assert.Equal(0, await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_routing_settings WHERE organization_id = $1;", _organizationB.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListAvailability_OtherOrganization_ReturnsEmpty()
    {
        await _availability.SetAvailabilityAsync(_organizationA, _memberA, AgentAvailability.Away, _memberA).ConfigureAwait(true);

        Assert.Empty(await _availability.ListAvailabilityAsync(_organizationB).ConfigureAwait(true));
        Assert.NotEmpty(await _availability.ListAvailabilityAsync(_organizationA).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryAutoAssign_OtherOrganizationConversation_AssignsNothing()
    {
        string before = await _harness.AdminScalarAsync<string>("SELECT assignee_member_ids::text FROM omni_conversation WHERE id = $1;", _conversation).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [Guid.CreateVersion7()] };

        AutoAssignResult result = await _autoAssign.TryAutoAssignAsync(_organizationB, _conversation, request).ConfigureAwait(true);

        Assert.Null(result.AssignedMemberId);
        Assert.Equal(before, await _harness.AdminScalarAsync<string>("SELECT assignee_member_ids::text FROM omni_conversation WHERE id = $1;", _conversation).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListQueuedConversations_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _queue.ListQueuedConversationsAsync(_organizationB, _account, 10).ConfigureAwait(true));

    [Fact]
    public async Task GetChannelAccount_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.Accounts.GetChannelAccountAsync(_organizationB, _account).ConfigureAwait(true));

    [Fact]
    public async Task SetChannelAccountState_OtherOrganization_ChangesNothing()
    {
        short before = await _harness.AdminScalarAsync<short>("SELECT state FROM omni_channel_account WHERE id = $1;", _account).ConfigureAwait(true);

        await _stores.Accounts.SetChannelAccountStateAsync(_organizationB, _account, ChannelAccountState.Disabled, "other organization").ConfigureAwait(true);

        Assert.Equal(before, await _harness.AdminScalarAsync<short>("SELECT state FROM omni_channel_account WHERE id = $1;", _account).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetConnectorCommand_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.Commands.GetConnectorCommandAsync(_organizationB, _command).ConfigureAwait(true));

    [Fact]
    public async Task UpdateConnectorCommand_OtherOrganization_ChangesNothing()
    {
        short before = await _harness.AdminScalarAsync<short>("SELECT state FROM omni_connector_command WHERE id = $1;", _command).ConfigureAwait(true);

        await _stores.Commands.UpdateConnectorCommandAsync(_organizationB, _command, ConnectorCommandState.Failed, "{}").ConfigureAwait(true);

        Assert.Equal(before, await _harness.AdminScalarAsync<short>("SELECT state FROM omni_connector_command WHERE id = $1;", _command).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetContactAvatarState_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(_organizationB, _account, "u").ConfigureAwait(true));

    [Fact]
    public async Task GetConversation_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.Conversations.GetConversationAsync(_organizationB, _conversation).ConfigureAwait(true));

    [Fact]
    public async Task MarkInboundEventProcessed_OtherOrganization_ChangesNothing()
    {
        bool before = await _harness.AdminScalarAsync<bool>("SELECT processed_at IS NULL FROM omni_inbound_event WHERE id = $1;", _inboundEventId).ConfigureAwait(true);

        await _stores.InboundEvents.MarkInboundEventProcessedAsync(_organizationB, _inboundEventId).ConfigureAwait(true);

        Assert.True(before);
        Assert.True(await _harness.AdminScalarAsync<bool>("SELECT processed_at IS NULL FROM omni_inbound_event WHERE id = $1;", _inboundEventId).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetRows_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _inbox.GetRowsAsync(_organizationB, MemberId.NewVersion7(), [_conversation]).ConfigureAwait(true));

    [Fact]
    public async Task BulkMarkRead_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _inbox.BulkMarkReadAsync(_organizationB, MemberId.NewVersion7(), [_conversation]).ConfigureAwait(true));

    [Fact]
    public async Task GetMediaObject_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.Media.GetMediaObjectAsync(_organizationB, _mediaObject).ConfigureAwait(true));

    [Fact]
    public async Task GetActionDispatch_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.MessageActions.GetActionDispatchAsync(_organizationB, _job).ConfigureAwait(true));

    [Fact]
    public async Task EnqueueReaction_OtherOrganizationMessage_ReturnsNullAndEnqueuesNothing()
    {
        long before = await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_outbound_job;").ConfigureAwait(true);

        EnqueueActionResult? result = await _stores.MessageActions.EnqueueReactionAsync(_organizationB, _conversation, _message, MemberId.NewVersion7(), Reaction.Like, DateTimeOffset.UtcNow).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Equal(before, await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_outbound_job;").ConfigureAwait(true));
    }

    [Fact]
    public async Task MarkRecalled_OtherOrganization_ReturnsFalse()
        => Assert.False(await _stores.MessageStates.MarkRecalledAsync(_organizationB, _message, DateTimeOffset.UtcNow).ConfigureAwait(true));

    [Fact]
    public async Task GetMessage_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.Messages.GetMessageAsync(_organizationB, _message).ConfigureAwait(true));

    [Fact]
    public async Task GetOutboundDispatch_OtherOrganization_ReturnsNull()
        => Assert.Null(await _stores.OutboundJobs.GetOutboundDispatchAsync(_organizationB, _job).ConfigureAwait(true));

    [Fact]
    public async Task MarkOutboundSendStarted_OtherOrganization_ReturnsFalse()
        => Assert.False(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(_organizationB, _job).ConfigureAwait(true));

    [Fact]
    public async Task GetTopic_OtherOrganization_ReturnsNull()
        => Assert.Null(await _quickReplies.GetTopicAsync(_organizationB, _topic).ConfigureAwait(true));

    [Fact]
    public async Task Delete_OtherOrganizationQuickReply_ReturnsFalseAndKeepsRow()
    {
        Assert.False(await _quickReplies.DeleteAsync(_organizationB, _quickReply).ConfigureAwait(true));

        Assert.Equal(1, await _harness.AdminScalarAsync<long>("SELECT count(*) FROM omni_quick_reply WHERE id = $1;", _quickReply).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reorder_OtherOrganizationTags_ReturnsFalseAndKeepsOrder()
    {
        int before = await _harness.AdminScalarAsync<int>("SELECT sort_order FROM omni_tag WHERE id = $1;", _tag).ConfigureAwait(true);

        Assert.False(await _tags.ReorderAsync(_organizationB, [_tag], DateTimeOffset.UtcNow).ConfigureAwait(true));

        Assert.Equal(before, await _harness.AdminScalarAsync<int>("SELECT sort_order FROM omni_tag WHERE id = $1;", _tag).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetConversationTagIds_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _tags.GetConversationTagIdsAsync(_organizationB, [_conversation]).ConfigureAwait(true));

    [Fact]
    public async Task GetObject_OtherOrganization_ReturnsNull()
        => Assert.Null(await _storage.GetObjectAsync(_organizationB, _pendingObject).ConfigureAwait(true));

    [Fact]
    public async Task CommitObject_OtherOrganization_ReturnsFalse()
        => Assert.False(await _storage.CommitObjectAsync(_organizationB, _pendingObject, _memberA, DateTimeOffset.UtcNow).ConfigureAwait(true));

    // ---- Empty-result meanings survive. ----

    [Fact]
    public async Task GetConversation_UnknownId_ReturnsNull()
        => Assert.Null(await _stores.Conversations.GetConversationAsync(_organizationA, Guid.CreateVersion7()).ConfigureAwait(true));

    [Fact]
    public async Task MarkOutboundSendStarted_UnknownJob_ReturnsFalse()
        => Assert.False(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(_organizationA, Guid.CreateVersion7()).ConfigureAwait(true));

    [Fact]
    public async Task GetAvailability_UnknownMember_ReturnsAvailable()
        => Assert.Equal(AgentAvailability.Available, await _availability.GetAvailabilityAsync(_organizationA, MemberId.NewVersion7()).ConfigureAwait(true));

    // ---- The pin is not left behind. ----

    [Fact]
    public async Task GetConversation_AfterDeferredStoreCall_PooledConnectionCarriesNoContext()
    {
        _ = await _stores.Conversations.GetConversationAsync(_organizationA, _conversation).ConfigureAwait(true);

        NpgsqlConnection conn = await _relayed.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM omni_conversation;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    private async Task SeedAsync(List<MemberId> membersA)
    {
        NpgsqlDataSource runtime = _harness.Runtime;
        PostgresOmnichannelTestStores seed = new(runtime);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        _account = Guid.CreateVersion7();
        _ = await seed.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = _account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _memberA,
        }).ConfigureAwait(false);

        ApplyInboundResult inbound = await seed.InboundMessages.ApplyInboundMessageAsync(_organizationA, new InboundMessageInput
        {
            ChannelAccountId = _account,
            ProviderThreadId = "def-thread",
            ProviderUserId = "def-user",
            DisplayName = "Nguyễn Văn A",
            ProviderMessageId = "def-msg-1",
            Body = "xin chào",
            SentAt = now,
        }).ConfigureAwait(false);
        _conversation = inbound.ConversationId;
        _message = inbound.MessageId;

        AppendOutboundResult? outbound = await seed.OutboundMessages.AppendOutboundMessageAsync(_organizationA, _conversation, Guid.CreateVersion7(), _memberA, "trả lời", null).ConfigureAwait(false);
        _job = outbound!.Value.JobId!.Value;

        _command = Guid.CreateVersion7();
        _ = await seed.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = _organizationA,
            Id = _command,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.StartQrLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = _memberA,
            ExpiresAt = now.AddMinutes(5),
        }).ConfigureAwait(false);

        _ = await seed.InboundEvents.TryEnqueueInboundEventAsync(_organizationA, _account, "def-evt-1", "{}").ConfigureAwait(false);
        _inboundEventId = await _harness.AdminScalarAsync<Guid>("SELECT id FROM omni_inbound_event WHERE organization_id = $1 LIMIT 1;", _organizationA.Value).ConfigureAwait(false);

        PostgresStorageObjectStore seedStorage = new(runtime);
        _pendingObject = StorageObjectId.NewVersion7();
        await seedStorage.CreatePendingObjectAsync(_organizationA, new StorageObjectRecord
        {
            OrganizationId = _organizationA,
            Id = _pendingObject,
            UploaderId = _memberA,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = $"omni-def/{_pendingObject.Value:N}",
            OriginalFileName = "a.txt",
            ContentType = "text/plain",
            SizeBytes = 3,
            CreatedAt = now,
        }).ConfigureAwait(false);

        _mediaObject = Guid.CreateVersion7();
        await seed.Media.InsertOmniMediaObjectAsync(_organizationA, new StorageObjectRecord
        {
            OrganizationId = _organizationA,
            Id = new StorageObjectId(_mediaObject),
            UploaderId = _memberA,
            Purpose = StorageObjectPurpose.OmniMedia,
            ObjectKey = $"omni-def/{_mediaObject:N}",
            OriginalFileName = "m.txt",
            ContentType = "text/plain",
            SizeBytes = 3,
            Status = StorageObjectStatus.Committed,
            CreatedAt = now,
        }).ConfigureAwait(false);

        PostgresTagStore seedTags = new(runtime);
        TagUpsertResult tag = await seedTags.UpsertAsync(_organizationA, Guid.Empty, "vip", 0xFF00AA00u, _memberA, 100, now).ConfigureAwait(false);
        Assert.Equal(TagWriteStatus.Ok, tag.Status);
        _tag = tag.Tag!.Id;

        PostgresQuickReplyStore seedReplies = new(runtime);
        _topic = Guid.CreateVersion7();
        _ = await seedReplies.UpsertTopicAsync(_organizationA, new QuickReplyTopicRecord { Id = _topic, Name = "Chào", ColorArgb = 0xFF0000FFu, SortOrder = 0 }, now).ConfigureAwait(false);
        QuickReplyUpsertResult reply = await seedReplies.UpsertAsync(
            _organizationA,
            new QuickReplyRecord
            {
                Id = Guid.Empty,
                Scope = QuickReplyScope.Organization,
                Shortcut = "chao",
                Title = "Chào",
                Body = "Xin chào",
            },
            _memberA,
            500,
            200,
            now).ConfigureAwait(false);
        Assert.Equal(QuickReplyWriteStatus.Ok, reply.Status);
        _quickReply = reply.QuickReply!.Id;

        PostgresRoutingSettingsStore seedSettings = new(runtime);
        _ = await seedSettings.SaveSettingsAsync(_organizationA, new RoutingSettings { ChannelAccountId = _account, Mode = RoutingMode.RoundRobin }, [new RoutingAgent(membersA[1].Value, 1, 0)], true, _memberA).ConfigureAwait(false);
    }

    private async Task AssertSavesOneTurnAsync<T>(string sql, Action<NpgsqlParameterCollection> bind, bool commit, Func<Task<T>> store)
    {
        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, sql, bind, commit)).ConfigureAwait(false);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, sql, bind, commit)).ConfigureAwait(false);
        int storeTurns = await this.MeasureTurnsAsync(async () => _ = await store().ConfigureAwait(false)).ConfigureAwait(false);

        Assert.Equal(openTurns - 1, deferredTurns);
        Assert.Equal(deferredTurns, storeTurns);
    }

    /// <summary>Warms the pooled connection, runs <paramref name="action"/> five times and returns the (equal) client-to-server turn count.</summary>
    private async Task<int> MeasureTurnsAsync(Func<Task> action)
    {
        await action().ConfigureAwait(false);
        int[] counts = new int[Repeats];
        for (int i = 0; i < Repeats; i++)
        {
            _relay.Reset();
            await action().ConfigureAwait(false);
            counts[i] = _relay.Turns;
        }

        Assert.All(counts, c => Assert.Equal(counts[0], c));
        return counts[0];
    }

    private async Task ReferenceOpenAsync(OrganizationId organization, string sql, Action<NpgsqlParameterCollection> bind, bool commit)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_relayed, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            bind(cmd.Parameters);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                }
            }

            if (commit)
            {
                await session.CommitAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ReferenceDeferredAsync(OrganizationId organization, string sql, Action<NpgsqlParameterCollection> bind, bool commit)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_relayed, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
            bind(first.Parameters);
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                }
            }

            if (commit)
            {
                await session.CommitAsync().ConfigureAwait(false);
            }
        }
    }
}
