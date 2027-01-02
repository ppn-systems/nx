// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Tests.Push;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>The store operations behind quote, recall, reactions and cli ids (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class ReactionJobStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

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
    public async Task ReactJobOnANote_FailsAtTheDatabaseLevel()
    {
        Seeded s = await this.SeedConversationAsync("note").ConfigureAwait(true);
        AppendOutboundResult note = (await _stores!.OutboundMessages.AppendInternalNoteAsync(s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "ghi chú").ConfigureAwait(true))!.Value;

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => this.InsertJobAsync(s, note.MessageId, 3)).ConfigureAwait(true);
        Assert.Equal("23514", ex.SqlState);

        // The store refuses the same way (the guard trigger fires inside the transaction).
        _ = await Assert.ThrowsAsync<PostgresException>(() => _stores.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, note.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow)).ConfigureAwait(true);
        Assert.Equal(0, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE message_id = '{note.MessageId}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RetiredKind2_FailsAtTheDatabaseLevel_ButReactIsAllowed()
    {
        // Kind 2 (outbound recall) was retired in 202: the CHECK constraint rejects it for any message.
        Seeded s = await this.SeedConversationAsync("inbound").ConfigureAwait(true);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => this.InsertJobAsync(s, s.InboundMessageId, 2)).ConfigureAwait(true);
        Assert.Equal("23514", ex.SqlState);

        await this.InsertJobAsync(s, s.InboundMessageId, 3).ConfigureAwait(true);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE message_id = '{s.InboundMessageId}' AND kind = 3;").ConfigureAwait(true));
    }

    [Fact]
    public async Task RetiredKind2_FailsAtTheDatabaseLevel_EvenForAnOutboundMessage()
    {
        Seeded s = await this.SeedConversationAsync("outbound-kind2").ConfigureAwait(true);
        AppendOutboundResult outbound = (await _stores!.OutboundMessages.AppendOutboundMessageAsync(s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "out", null, null, false, []).ConfigureAwait(true))!.Value;

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => this.InsertJobAsync(s, outbound.MessageId, 2)).ConfigureAwait(true);
        Assert.Equal("23514", ex.SqlState);
    }

    [Fact]
    public async Task CliId_IsPersistedOnInbound_OnOutboundCompletion_AndBackfilledOnReplay()
    {
        Seeded s = await this.SeedConversationAsync("cli").ConfigureAwait(true);
        ChannelMessageRecord inbound = (await _stores!.Messages.GetMessageAsync(s.Organization, s.InboundMessageId).ConfigureAwait(true))!;
        Assert.Equal("cli-in-1", inbound.ProviderCliMessageId);

        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);
        ChannelMessageRecord sent = (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!;
        Assert.Equal("prov-out-1", sent.ProviderMessageId);
        Assert.Equal("cli-out-1", sent.ProviderCliMessageId);

        // A quote send returns no cli id; the account's own echo of that message back-fills it.
        (AppendOutboundResult quoted, OutboundJobRecord quoteJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, quoteJob.Id, "prov-out-2").ConfigureAwait(true);
        Assert.Null((await _stores.Messages.GetMessageAsync(s.Organization, quoted.MessageId).ConfigureAwait(true))!.ProviderCliMessageId);
        ApplyInboundResult echo = await _stores.InboundMessages.ApplyInboundMessageAsync(
            s.Organization,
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
        Assert.Equal("cli-out-2", (await _stores.Messages.GetMessageAsync(s.Organization, quoted.MessageId).ConfigureAwait(true))!.ProviderCliMessageId);
    }

    [Fact]
    public async Task QuotedReply_StoresQuote_AndTheQuoteDispatchIsOrganizationScopedAndShort()
    {
        Seeded s = await this.SeedConversationAsync("quote", new string('a', 500)).ConfigureAwait(true);
        Seeded other = await this.SeedConversationAsync("quote-other").ConfigureAwait(true);

        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAsync(s, s.InboundMessageId).ConfigureAwait(true);

        ChannelMessageRecord stored = (await _stores!.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!;
        Assert.Equal(s.InboundMessageId, stored.QuotedMessageId);
        QuoteDispatch quote = (await _stores.OutboundJobs.GetQuoteDispatchAsync(s.Organization, job.Id).ConfigureAwait(true))!;
        Assert.Equal("thread-1", quote.ProviderThreadId);
        Assert.Equal("prov-in-1", quote.QuotedProviderMessageId);
        Assert.Equal("cli-in-1", quote.QuotedProviderCliMessageId);
        Assert.Equal("thread-1", quote.QuotedSenderUid);
        Assert.Equal(QuoteDispatch.MaxQuoteContentLength, quote.QuoteContent.Length);
        Assert.True(quote.QuotedAtUnixMs > 0);

        Assert.Null(await _stores.OutboundJobs.GetQuoteDispatchAsync(other.Organization, job.Id).ConfigureAwait(true));

        // A quote of a message of another organization is dropped by the tenant-scoped insert.
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "prov-quote", "cli-quote").ConfigureAwait(true);
        (AppendOutboundResult foreign, _) = await this.ReplyAsync(s, other.InboundMessageId).ConfigureAwait(true);
        Assert.Null((await _stores.Messages.GetMessageAsync(s.Organization, foreign.MessageId).ConfigureAwait(true))!.QuotedMessageId);
    }

    [Fact]
    public async Task Reaction_DispatchesTargetIds_AndLeavesTheSendJobLookupUnaffected()
    {
        Seeded s = await this.SeedConversationAsync("reactdispatch").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord sendJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, sendJob.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);

        EnqueueReactionResult first = (await _stores.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        Assert.True(first.Created);
        Assert.Null(await _stores.MessageActions.EnqueueReactionAsync(s.Organization, Guid.CreateVersion7(), reply.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true));

        ReactionDispatch action = (await _stores.MessageActions.GetReactionDispatchAsync(s.Organization, first.JobId).ConfigureAwait(true))!;
        Assert.Equal("prov-out-1", action.ProviderMessageId);
        Assert.Equal("cli-out-1", action.ProviderCliMessageId);
        Assert.Equal(reply.MessageId, action.MessageId);

        // The send job lookup is unaffected by the reaction job on the same message.
        Assert.Equal(sendJob.Id, (await _stores.OutboundMessages.AppendOutboundMessageAsync(s.Organization, s.ConversationId, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.ClientMessageId!.Value, MemberId.NewVersion7(), "x", null, null, false, []).ConfigureAwait(true))!.Value.JobId);

        await _stores.MessageActions.CompleteReactionJobAsync(s.Organization, first.JobId).ConfigureAwait(true);
    }

    [Fact]
    public async Task FailedReactionJob_NeverMarksTheTargetMessageFailed()
    {
        Seeded s = await this.SeedConversationAsync("failreact").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord sendJob) = await this.ReplyAsync(s, null).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, sendJob.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);
        EnqueueReactionResult reaction = (await _stores.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;

        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true);
        _ = Assert.Single(claimed, j => j.Id == reaction.JobId);

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, reaction.JobId, OutboundFailureCodes.ProviderApiError, null).ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{reaction.JobId}';").ConfigureAwait(true));

        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task ClaimedReactionJob_CarriesItsKindAndItsReaction()
    {
        Seeded s = await this.SeedConversationAsync("claimreact").ConfigureAwait(true);
        EnqueueReactionResult queued = (await _stores!.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, s.InboundMessageId, MemberId.NewVersion7(), Reaction.Wow, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;

        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true);

        OutboundJobRecord job = Assert.Single(claimed, j => j.Id == queued.JobId);
        Assert.Equal(OutboundJobKind.React, job.Kind);
        Assert.Equal(Reaction.Wow, job.Reaction);
    }

    [Fact]
    public async Task ReactionUpdate_FiresDeliveryNotify_AndANoOpDoesNot()
    {
        Seeded s = await this.SeedConversationAsync("react").ConfigureAwait(true);
        EnqueueReactionResult job = (await _stores!.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, s.InboundMessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        ReactionDispatch action = (await _stores.MessageActions.GetReactionDispatchAsync(s.Organization, job.JobId).ConfigureAwait(true))!;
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

            Assert.True(await _stores.MessageStates.SetReactionAsync(s.Organization, s.InboundMessageId, Reaction.Heart, false).ConfigureAwait(true));
            Assert.False(await _stores.MessageStates.SetReactionAsync(s.Organization, s.InboundMessageId, Reaction.Heart, false).ConfigureAwait(true));
            Assert.True(await _stores.MessageStates.SetReactionAsync(s.Organization, s.InboundMessageId, Reaction.Wow, true).ConfigureAwait(true));

            // PostgreSQL delivers notifications in commit order, so once the fence arrives every earlier one has arrived.
            const string Fence = "nx_omni_delivery|fence";
            using (NpgsqlCommand notify = new("SELECT pg_notify('nx_omni_delivery', 'fence');", listener))
            {
                _ = await notify.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (!received.Contains(Fence))
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            Assert.Equal(Fence, received[^1]);
            received.RemoveAt(received.Count - 1);
            Assert.Equal(2, received.Count);
            Assert.All(received, r => Assert.StartsWith("nx_omni_delivery|" + s.Organization.Value + ":" + s.ConversationId + ":", r, StringComparison.Ordinal));
        }

        ChannelMessageRecord message = (await _stores.Messages.GetMessageAsync(s.Organization, s.InboundMessageId).ConfigureAwait(true))!;
        Assert.Equal(Reaction.Heart, message.AgentReaction);
        Assert.Equal(Reaction.Wow, message.CustomerReaction);
    }

    [Fact]
    public async Task RecallByProviderId_UpdatesTheMessage_AndUnknownIdsChangeNothing()
    {
        Seeded s = await this.SeedConversationAsync("byprovider").ConfigureAwait(true);

        Assert.False(await _stores!.MessageStates.MarkRecalledByProviderIdAsync(s.Organization, s.AccountId, "thread-1", "nope", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Organization, s.AccountId, "other-thread", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.True(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Organization, s.AccountId, "thread-1", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));
        Assert.False(await _stores.MessageStates.MarkRecalledByProviderIdAsync(s.Organization, s.AccountId, "thread-1", "prov-in-1", DateTimeOffset.UtcNow).ConfigureAwait(true));

        ChannelMessageRecord message = (await _stores.Messages.GetMessageAsync(s.Organization, s.InboundMessageId).ConfigureAwait(true))!;
        _ = Assert.NotNull(message.RecalledAt);
    }

    [Fact]
    public async Task RecallByProviderIdResult_TellsNotThereFromRecalledBefore_InItsOwnThreadAndOrganizationOnly()
    {
        Seeded s = await this.SeedConversationAsync("result").ConfigureAwait(true);
        AppendOutboundResult note = (await _stores!.OutboundMessages.AppendInternalNoteAsync(s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "ghi chú").ConfigureAwait(true))!.Value;
        // A note can never be found by a provider id: the schema gives it none.
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync($"UPDATE omni_message SET provider_message_id = 'prov-note' WHERE id = '{note.MessageId}';")).ConfigureAwait(true);
        Assert.Equal("23514", refused.SqlState);
        Task<RecallByProviderIdResult> RecallAsync(OrganizationId organization, string thread, string id)
            => _stores.MessageStates.RecallByProviderIdAsync(organization, s.AccountId, thread, id, DateTimeOffset.UtcNow);

        Assert.Equal(RecallByProviderIdResult.NotFound, await RecallAsync(s.Organization, "thread-1", "nope").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.NotFound, await RecallAsync(s.Organization, "other-thread", "prov-in-1").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.NotFound, await RecallAsync(OrganizationId.NewVersion7(), "thread-1", "prov-in-1").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.Marked, await RecallAsync(s.Organization, "thread-1", "prov-in-1").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.AlreadyRecalled, await RecallAsync(s.Organization, "thread-1", "prov-in-1").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.NotFound, await RecallAsync(s.Organization, "other-thread", "prov-in-1").ConfigureAwait(true));
        Assert.Equal(RecallByProviderIdResult.NotFound, await RecallAsync(OrganizationId.NewVersion7(), "thread-1", "prov-in-1").ConfigureAwait(true));
        Assert.Null((await _stores.Messages.GetMessageAsync(s.Organization, note.MessageId).ConfigureAwait(true))!.RecalledAt);
    }

    [Fact]
    public async Task LatestInboundProviderMessageId_ReturnsNewestInboundInTheWindow()
    {
        Seeded s = await this.SeedConversationAsync("latest").ConfigureAwait(true);
        ApplyInboundResult second = await _stores!.InboundMessages.ApplyInboundMessageAsync(s.Organization, Inbound(s.AccountId, "prov-in-2", "cli-in-2", "hai")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "out", null, null, false, []).ConfigureAwait(true);

        Assert.Equal("prov-in-2", await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Organization, s.ConversationId, 0, 3).ConfigureAwait(true));
        Assert.Equal("prov-in-1", await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Organization, s.ConversationId, 0, 1).ConfigureAwait(true));
        Assert.Null(await _stores.Messages.GetLatestInboundProviderMessageIdAsync(s.Organization, s.ConversationId, second.Seq, 3).ConfigureAwait(true));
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
            s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, quoted, false, []).ConfigureAwait(false))!.Value;
        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 50).ConfigureAwait(false);
        OutboundJobRecord job = Assert.Single(claimed, j => j.Id == reply.JobId);
        return (reply, job);
    }

    private async Task<Seeded> SeedConversationAsync(string slug, string? body = null)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            ExternalAccountUid = "uid-account",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(accountId, "prov-in-1", "cli-in-1", body ?? "xin chào")).ConfigureAwait(false);
        return new Seeded(organization, accountId, inbound.ConversationId, inbound.MessageId);
    }

    private Task InsertJobAsync(Seeded s, Guid messageId, int kind)
        => this.ExecAsync(
            $"""
            INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state, kind)
            VALUES ('{s.Organization.Value}', '{Guid.CreateVersion7()}', '{s.AccountId}', '{s.ConversationId}', '{messageId}', 1, {kind});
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

    private sealed record Seeded(OrganizationId Organization, Guid AccountId, Guid ConversationId, Guid InboundMessageId);
}
