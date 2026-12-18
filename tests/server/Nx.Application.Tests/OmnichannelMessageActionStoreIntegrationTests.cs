// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Migration 0009 and the store operations behind quote, recall, reactions and cli ids (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelMessageActionStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Migration0009_ReappliesIdempotently_AndAddsColumnsAndGuard()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0009_omnichannel_message_actions.sql")
            ?? throw new InvalidOperationException("Missing 0009 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        string sql = await reader.ReadToEndAsync().ConfigureAwait(true);

        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(true);
        }

        Assert.Equal(5, await this.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.columns WHERE table_name = 'omni_message' AND column_name IN ('provider_cli_message_id','quoted_message_id','recalled_at','customer_reaction','agent_reaction');").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.columns WHERE table_name = 'omni_outbound_job' AND column_name IN ('kind','reaction');").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_omni_message_delivery_notify';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT relforcerowsecurity FROM pg_class WHERE relname = 'omni_outbound_job';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecallOrReactJobOnANote_FailsAtTheDatabaseLevel()
    {
        Seeded s = await this.SeedConversationAsync("note").ConfigureAwait(true);
        AppendOutboundResult note = (await _stores!.OutboundMessages.AppendInternalNoteAsync(s.Org, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "ghi chú").ConfigureAwait(true))!.Value;

        foreach (int kind in new[] { 2, 3 })
        {
            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => this.InsertJobAsync(s, note.MessageId, kind)).ConfigureAwait(true);
            Assert.Equal("23514", ex.SqlState);
        }

        // The store refuses the same way (the guard trigger fires inside the transaction).
        _ = await Assert.ThrowsAsync<PostgresException>(() => _stores.MessageActions.EnqueueRecallAsync(s.Org, s.ConversationId, note.MessageId, MemberId.NewVersion7(), DateTimeOffset.UtcNow)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => _stores.MessageActions.EnqueueReactionAsync(s.Org, s.ConversationId, note.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow)).ConfigureAwait(true);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE message_id = '{note.MessageId}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecallJobOnAnInboundMessage_FailsAtTheDatabaseLevel_ButReactIsAllowed()
    {
        Seeded s = await this.SeedConversationAsync("inbound").ConfigureAwait(true);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => this.InsertJobAsync(s, s.InboundMessageId, 2)).ConfigureAwait(true);
        Assert.Equal("23514", ex.SqlState);

        await this.InsertJobAsync(s, s.InboundMessageId, 3).ConfigureAwait(true);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE message_id = '{s.InboundMessageId}' AND kind = 3;").ConfigureAwait(true));
    }

    [Fact]
    public async Task CliId_IsPersistedOnInbound_OnOutboundCompletion_AndBackfilledOnReplay()
    {
        Seeded s = await this.SeedConversationAsync("cli").ConfigureAwait(true);
        ChannelMessageRecord inbound = (await _stores!.Messages.GetMessageAsync(s.Org, s.InboundMessageId).ConfigureAwait(true))!;
        Assert.Equal("cli-in-1", inbound.ProviderCliMessageId);

        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Org, job.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);
        ChannelMessageRecord sent = (await _stores.Messages.GetMessageAsync(s.Org, reply.MessageId).ConfigureAwait(true))!;
        Assert.Equal("prov-out-1", sent.ProviderMessageId);
        Assert.Equal("cli-out-1", sent.ProviderCliMessageId);

        // A quote send returns no cli id; the account's own echo of that message back-fills it.
        (AppendOutboundResult quoted, OutboundJobRecord quoteJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Org, quoteJob.Id, "prov-out-2").ConfigureAwait(true);
        Assert.Null((await _stores.Messages.GetMessageAsync(s.Org, quoted.MessageId).ConfigureAwait(true))!.ProviderCliMessageId);
        ApplyInboundResult echo = await _stores.InboundMessages.ApplyInboundMessageAsync(
            s.Org,
            new InboundMessageInput
            {
                ChannelAccountId = s.AccountId,
                ProviderThreadId = "thread-1",
                ProviderUserId = "user-1",
                DisplayName = "Khách",
                ProviderMessageId = "prov-out-2",
                ProviderCliMessageId = "cli-out-2",
                Body = "echo",
                SentAt = DateTimeOffset.UtcNow,
                IsSelf = true,
            }).ConfigureAwait(true);
        Assert.False(echo.Created);
        Assert.Equal("cli-out-2", (await _stores.Messages.GetMessageAsync(s.Org, quoted.MessageId).ConfigureAwait(true))!.ProviderCliMessageId);
    }

    [Fact]
    public async Task QuotedReply_StoresQuote_AndTheQuoteDispatchIsOrgScopedAndShort()
    {
        Seeded s = await this.SeedConversationAsync("quote", new string('a', 500)).ConfigureAwait(true);
        Seeded other = await this.SeedConversationAsync("quote-other").ConfigureAwait(true);

        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAsync(s, s.InboundMessageId).ConfigureAwait(true);

        ChannelMessageRecord stored = (await _stores!.Messages.GetMessageAsync(s.Org, reply.MessageId).ConfigureAwait(true))!;
        Assert.Equal(s.InboundMessageId, stored.QuotedMessageId);
        QuoteDispatch quote = (await _stores.OutboundJobs.GetQuoteDispatchAsync(s.Org, job.Id).ConfigureAwait(true))!;
        Assert.Equal("thread-1", quote.ProviderThreadId);
        Assert.Equal("prov-in-1", quote.QuotedProviderMessageId);
        Assert.Equal("cli-in-1", quote.QuotedProviderCliMessageId);
        Assert.Equal("thread-1", quote.QuotedSenderUid);
        Assert.Equal(QuoteDispatch.MaxQuoteContentLength, quote.QuoteContent.Length);
        Assert.True(quote.QuotedAtUnixMs > 0);

        Assert.Null(await _stores.OutboundJobs.GetQuoteDispatchAsync(other.Org, job.Id).ConfigureAwait(true));

        // A quote of a message of another organization is dropped by the tenant-scoped insert.
        (AppendOutboundResult foreign, _) = await this.ReplyAsync(s, other.InboundMessageId).ConfigureAwait(true);
        Assert.Null((await _stores.Messages.GetMessageAsync(s.Org, foreign.MessageId).ConfigureAwait(true))!.QuotedMessageId);
    }

    [Fact]
    public async Task Recall_IsIdempotent_DispatchesTargetIds_AndMarksRecalledOnce()
    {
        Seeded s = await this.SeedConversationAsync("recall").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord sendJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Org, sendJob.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);

        EnqueueActionResult first = (await _stores.MessageActions.EnqueueRecallAsync(s.Org, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        EnqueueActionResult second = (await _stores.MessageActions.EnqueueRecallAsync(s.Org, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Null(await _stores.MessageActions.EnqueueRecallAsync(s.Org, Guid.CreateVersion7(), reply.MessageId, MemberId.NewVersion7(), DateTimeOffset.UtcNow).ConfigureAwait(true));

        ActionDispatch action = (await _stores.MessageActions.GetActionDispatchAsync(s.Org, first.JobId).ConfigureAwait(true))!;
        Assert.Equal(OutboundJobKind.Recall, action.Kind);
        Assert.Equal("prov-out-1", action.ProviderMessageId);
        Assert.Equal("cli-out-1", action.ProviderCliMessageId);
        Assert.Equal(reply.MessageId, action.MessageId);

        // The send job lookup is unaffected by the recall job on the same message.
        Assert.Equal(sendJob.Id, (await _stores.OutboundMessages.AppendOutboundMessageAsync(s.Org, s.ConversationId, (await _stores.Messages.GetMessageAsync(s.Org, reply.MessageId).ConfigureAwait(true))!.ClientMessageId!.Value, MemberId.NewVersion7(), "x", null).ConfigureAwait(true))!.Value.JobId);

        await _stores.MessageActions.CompleteActionJobAsync(s.Org, first.JobId).ConfigureAwait(true);
        Assert.True(await _stores.MessageStates.MarkRecalledAsync(s.Org, reply.MessageId, DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.MarkRecalledAsync(s.Org, reply.MessageId, DateTimeOffset.UtcNow).ConfigureAwait(true));
        ChannelMessageRecord recalled = (await _stores.Messages.GetMessageAsync(s.Org, reply.MessageId).ConfigureAwait(true))!;
        _ = Assert.NotNull(recalled.RecalledAt);
        Assert.Equal("trả lời", recalled.Body);
        Assert.Equal(DeliveryState.Sent, recalled.DeliveryState);
        Assert.False(await _stores.MessageStates.MarkRecalledAsync(OrganizationId.NewVersion7(), reply.MessageId, DateTimeOffset.UtcNow).ConfigureAwait(true));
    }

    [Fact]
    public async Task FailedRecallJob_NeverMarksTheTargetMessageFailed()
    {
        Seeded s = await this.SeedConversationAsync("failrecall").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord sendJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Org, sendJob.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);
        EnqueueActionResult recall = (await _stores.MessageActions.EnqueueRecallAsync(s.Org, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;

        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Org, s.AccountId, 10).ConfigureAwait(true);
        _ = Assert.Single(claimed, j => j.Id == recall.JobId);

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Org, recall.JobId, "zalo_api_error", null).ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{recall.JobId}';").ConfigureAwait(true));

        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Org, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task ReactionUpdate_FiresDeliveryNotify_AndANoOpDoesNot()
    {
        Seeded s = await this.SeedConversationAsync("react").ConfigureAwait(true);
        EnqueueActionResult job = (await _stores!.MessageActions.EnqueueReactionAsync(s.Org, s.ConversationId, s.InboundMessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        ActionDispatch action = (await _stores.MessageActions.GetActionDispatchAsync(s.Org, job.JobId).ConfigureAwait(true))!;
        Assert.Equal(OutboundJobKind.React, action.Kind);
        Assert.Equal(Reaction.Heart, action.Reaction);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> received = [];
            listener.Notification += (_, e) => received.Add($"{e.Channel}|{e.Payload}");
            using (NpgsqlCommand listen = new("LISTEN nx_omni_delivery;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.True(await _stores.MessageStates.SetReactionAsync(s.Org, s.InboundMessageId, Reaction.Heart, false).ConfigureAwait(true));
            Assert.False(await _stores.MessageStates.SetReactionAsync(s.Org, s.InboundMessageId, Reaction.Heart, false).ConfigureAwait(true));
            Assert.True(await _stores.MessageStates.SetReactionAsync(s.Org, s.InboundMessageId, Reaction.Wow, true).ConfigureAwait(true));

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (received.Count < 2)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            await Task.Delay(200).ConfigureAwait(true);
            _ = await listener.WaitAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(2, received.Count);
            Assert.All(received, r => Assert.StartsWith("nx_omni_delivery|" + s.Org.Value + ":" + s.ConversationId + ":", r, StringComparison.Ordinal));
        }

        ChannelMessageRecord message = (await _stores.Messages.GetMessageAsync(s.Org, s.InboundMessageId).ConfigureAwait(true))!;
        Assert.Equal(Reaction.Heart, message.AgentReaction);
        Assert.Equal(Reaction.Wow, message.CustomerReaction);
    }

    [Fact]
    public async Task CustomerRecallAndReaction_ByProviderId_UpdateTheMessage_AndUnknownIdsChangeNothing()
    {
        Seeded s = await this.SeedConversationAsync("byprovider").ConfigureAwait(true);

        Assert.False(await _stores!.MessageStates.MarkRecalledByProviderIdAsync(s.Org, s.AccountId, "thread-1", "nope", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Org, s.AccountId, "other-thread", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.True(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Org, s.AccountId, "thread-1", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Org, s.AccountId, "thread-1", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.True(await _stores.MessageStates.SetReactionByProviderIdAsync(s.Org, s.AccountId, "thread-1", "prov-in-1", Reaction.Cry).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.SetReactionByProviderIdAsync(s.Org, s.AccountId, "thread-1", "prov-in-1", Reaction.Cry).ConfigureAwait(true));

        ChannelMessageRecord message = (await _stores.Messages.GetMessageAsync(s.Org, s.InboundMessageId).ConfigureAwait(true))!;
        _ = Assert.NotNull(message.RecalledAt);
        Assert.Equal(Reaction.Cry, message.CustomerReaction);
    }

    [Fact]
    public async Task LatestInboundProviderMessageId_ReturnsNewestInboundInTheWindow()
    {
        Seeded s = await this.SeedConversationAsync("latest").ConfigureAwait(true);
        ApplyInboundResult second = await _stores!.InboundMessages.ApplyInboundMessageAsync(s.Org, Inbound(s.AccountId, "prov-in-2", "cli-in-2", "hai")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(s.Org, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "out", null).ConfigureAwait(true);

        Assert.Equal("prov-in-2", await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Org, s.ConversationId, 0, 3).ConfigureAwait(true));
        Assert.Equal("prov-in-1", await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Org, s.ConversationId, 0, 1).ConfigureAwait(true));
        Assert.Null(await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Org, s.ConversationId, second.Seq, 3).ConfigureAwait(true));
        Assert.Null(await _stores.Messages.GetLatestInboundProviderMessageIdAsync(OrganizationId.NewVersion7(), s.ConversationId, 0, 3).ConfigureAwait(true));
    }

    private static InboundMessageInput Inbound(Guid account, string providerId, string cliId, string body)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = "thread-1",
            ProviderUserId = "user-1",
            DisplayName = "Khách",
            ProviderMessageId = providerId,
            ProviderCliMessageId = cliId,
            Body = body,
            SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

    private async Task<(AppendOutboundResult Reply, OutboundJobRecord Job)> ReplyAsync(Seeded s, Guid? quoted)
    {
        AppendOutboundResult reply = (await _stores!.OutboundMessages.AppendOutboundMessageAsync(
            s.Org, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, quoted).ConfigureAwait(false))!.Value;
        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Org, s.AccountId, 50).ConfigureAwait(false);
        OutboundJobRecord job = Assert.Single(claimed, j => j.Id == reply.JobId);
        return (reply, job);
    }

    private async Task<Seeded> SeedConversationAsync(string slug, string? body = null)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);").ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            ExternalAccountUid = "uid-account",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(org, Inbound(accountId, "prov-in-1", "cli-in-1", body ?? "xin chào")).ConfigureAwait(false);
        return new Seeded(org, accountId, inbound.ConversationId, inbound.MessageId);
    }

    private Task InsertJobAsync(Seeded s, Guid messageId, int kind)
        => this.ExecAsync(
            $"""
            INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state, kind)
            VALUES ('{s.Org.Value}', '{Guid.CreateVersion7()}', '{s.AccountId}', '{s.ConversationId}', '{messageId}', 1, {kind});
            """);

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed record Seeded(OrganizationId Org, Guid AccountId, Guid ConversationId, Guid InboundMessageId);
}
