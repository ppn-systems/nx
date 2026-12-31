// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Push;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

/// <summary>
/// The change cursor of channel messages on PostgreSQL, through the runtime role (row-level security applies): every
/// visible change is returned after the cursor a client stands at, and cursor values become visible in commit order.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChannelChangeCursorIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_sentAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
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
    public async Task RecallDeliveryStateAndReaction_AreReturnedAfterTheCursor()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-a").ConfigureAwait(true);
        ApplyInboundResult first = await this.ApplyAsync(organization, account, "m1").ConfigureAwait(true);
        _ = await this.ApplyAsync(organization, account, "m2").ConfigureAwait(true);
        ApplyInboundResult third = await this.ApplyAsync(organization, account, "m3").ConfigureAwait(true);
        AppendOutboundResult sent = (await _stores!.OutboundMessages
            .AppendOutboundMessageAsync(organization, first.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, [])
            .ConfigureAwait(true))!.Value;
        long cursor = await this.CursorAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true));

        Assert.True(await _stores.MessageStates.MarkRecalledByProviderIdAsync(organization, account, "t-1", "m1", s_sentAt).ConfigureAwait(true));
        IReadOnlyList<ChannelMessageRecord> recalled = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([first.MessageId], recalled.Select(static m => m.Id));
        _ = Assert.NotNull(recalled[0].RecalledAt);
        cursor = recalled[0].ModSeq;

        IReadOnlyList<OutboundJobRecord> jobs = await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, account, 5).ConfigureAwait(true);
        await _stores.OutboundJobs.FailOutboundJobAsync(organization, Assert.Single(jobs).Id, "provider_refused", null).ConfigureAwait(true);
        IReadOnlyList<ChannelMessageRecord> failed = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([sent.MessageId], failed.Select(static m => m.Id));
        Assert.Equal(DeliveryState.Failed, failed[0].DeliveryState);
        cursor = failed[0].ModSeq;

        Assert.True(await _stores.MessageStates.SetReactionAsync(organization, third.MessageId, Reaction.Like, byCustomer: true).ConfigureAwait(true));
        IReadOnlyList<ChannelMessageRecord> reacted = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([third.MessageId], reacted.Select(static m => m.Id));
        Assert.Equal(Reaction.Like, reacted[0].CustomerReaction);

        // The summary reader takes the cursor by position: after changes the cursor is no other number of the row.
        ConversationRecord record = (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!;
        ConversationSummary summary = (await _stores.Conversations
            .GetConversationSummaryAsync(organization, MemberId.NewVersion7(), first.ConversationId)
            .ConfigureAwait(true))!;
        Assert.NotEqual(record.LastSeq, record.LastModSeq);
        Assert.Equal(record.LastModSeq, summary.Conversation.LastModSeq);
    }

    [Fact]
    public async Task ContactErasureAndGroupMentionErasure_AreReturnedAfterTheCursor()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-erase").ConfigureAwait(true);
        ApplyInboundResult first = await this.ApplyAsync(organization, account, "m1").ConfigureAwait(true);
        AppendOutboundResult mentioning = (await _stores!.OutboundMessages
            .AppendOutboundMessageAsync(organization, first.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "@Lan chào", null, null, false, [new ChannelMention("u-7", 0, 4)])
            .ConfigureAwait(true))!.Value;
        ConversationRecord conversation = (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!;
        PostgresDataSubjectErasureStore erasure = new(_runtimeDataSource!);
        long cursor = conversation.LastModSeq;

        Assert.Equal(1, await erasure.BlankInboundMessagesBatchAsync(organization, conversation.ContactId, s_sentAt, 100).ConfigureAwait(true));
        IReadOnlyList<ChannelMessageRecord> blanked = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([first.MessageId], blanked.Select(static m => m.Id));
        Assert.Equal(string.Empty, blanked[0].Body);
        cursor = blanked[0].ModSeq;

        // Only a mention row changes here: its message counts as changed all the same.
        await this.ExecAsync(
            $"UPDATE omni_message_mention SET provider_user_id = 'erased:x' WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        IReadOnlyList<ChannelMessageRecord> mentioned = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([mentioning.MessageId], mentioned.Select(static m => m.Id));
    }

    [Fact]
    public async Task Changes_PageInCursorOrder_WithoutLosingOrRepeatingOne()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-page").ConfigureAwait(true);
        List<ApplyInboundResult> rows = [];
        for (int i = 0; i < 5; i++)
        {
            rows.Add(await this.ApplyAsync(organization, account, "m" + i).ConfigureAwait(true));
        }

        long cursor = await this.CursorAsync(organization, rows[0].ConversationId).ConfigureAwait(true);

        // Changed newest first, so cursor order and sequence order differ.
        for (int i = 4; i >= 0; i--)
        {
            _ = await _stores!.MessageStates.SetReactionAsync(organization, rows[i].MessageId, Reaction.Like, byCustomer: true).ConfigureAwait(true);
        }

        List<long> seen = [];
        for (int page = 0; page < 3; page++)
        {
            IReadOnlyList<ChannelMessageRecord> changes = await _stores!.Messages
                .GetChangedMessagesAsync(organization, rows[0].ConversationId, cursor, 2)
                .ConfigureAwait(true);
            seen.AddRange(changes.Select(static m => m.Seq));
            cursor = changes[^1].ModSeq;
        }

        Assert.Equal([5L, 4L, 3L, 2L, 1L], seen);
        Assert.Empty(await this.ChangesAsync(organization, rows[0].ConversationId, cursor).ConfigureAwait(true));
    }

    [Fact]
    public async Task ConcurrentChanges_NeverMakeAHigherCursorVisibleBeforeALowerOne()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-race").ConfigureAwait(true);
        ApplyInboundResult first = await this.ApplyAsync(organization, account, "m1").ConfigureAwait(true);
        ApplyInboundResult second = await this.ApplyAsync(organization, account, "m2").ConfigureAwait(true);
        long cursor = await this.CursorAsync(organization, first.ConversationId).ConfigureAwait(true);

        OrganizationDbSession slow = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
        await using (slow.ConfigureAwait(true))
        {
            await React(slow, organization, first.MessageId).ConfigureAwait(true);

            // Stamps the slow transaction's row now, as its COMMIT would, and keeps it uncommitted.
            using (NpgsqlCommand stamp = new("SET CONSTRAINTS ALL IMMEDIATE", slow.Connection, slow.Transaction))
            {
                _ = await stamp.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Task<bool> fast = _stores!.MessageStates.SetReactionAsync(organization, second.MessageId, Reaction.Like, byCustomer: true);
            await this.WaitForBlockedCommitAsync(fast).ConfigureAwait(true);

            Assert.False(fast.IsCompleted);
            Assert.Empty(await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true));

            await slow.CommitAsync().ConfigureAwait(true);
            Assert.True(await fast.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        }

        IReadOnlyList<ChannelMessageRecord> changes = await this.ChangesAsync(organization, first.ConversationId, cursor).ConfigureAwait(true);
        Assert.Equal([first.MessageId, second.MessageId], changes.Select(static m => m.Id));
    }

    [Fact]
    public async Task ABatchAndATransactionThatHoldsTheConversation_DoNotDeadlock()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-lock").ConfigureAwait(true);
        ApplyInboundResult first = await this.ApplyAsync(organization, account, "m1").ConfigureAwait(true);
        ApplyInboundResult second = await this.ApplyAsync(organization, account, "m2").ConfigureAwait(true);

        OrganizationDbSession batch = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
        await using (batch.ConfigureAwait(true))
        {
            await React(batch, organization, first.MessageId).ConfigureAwait(true);

            // As a send or an inbound apply does: the conversation row first, then a message row. The batch holds no
            // conversation lock, so this one finishes although the batch is still open.
            OrganizationDbSession send = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
            await using (send.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new(
                    "SELECT 1 FROM omni_conversation WHERE organization_id = $1 AND id = $2 FOR UPDATE", send.Connection, send.Transaction))
                {
                    _ = hold.Parameters.AddWithValue(organization.Value);
                    _ = hold.Parameters.AddWithValue(first.ConversationId);
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                await React(send, organization, second.MessageId).ConfigureAwait(true);
                await send.CommitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            await batch.CommitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Cursors_AreKeptPerOrganization_AndAnotherOrganizationReadsNothing()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("cursor-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("cursor-iso-b").ConfigureAwait(true);
        ApplyInboundResult a = await this.ApplyAsync(organizationA, accountA, "m1").ConfigureAwait(true);
        _ = await this.ApplyAsync(organizationA, accountA, "m2").ConfigureAwait(true);
        ApplyInboundResult b = await this.ApplyAsync(organizationB, accountB, "m1").ConfigureAwait(true);

        Assert.Equal(3, await this.CursorAsync(organizationA, a.ConversationId).ConfigureAwait(true));
        Assert.Equal(2, await this.CursorAsync(organizationB, b.ConversationId).ConfigureAwait(true));
        Assert.Empty(await this.ChangesAsync(organizationB, a.ConversationId, 1).ConfigureAwait(true));
        Assert.Equal(2, (await this.ChangesAsync(organizationA, a.ConversationId, 1).ConfigureAwait(true)).Count);
    }

    public enum LockingWriter
    {
        Send,
        InboundApply,
        ErasureBatch,
    }

    /// <summary>
    /// One transaction changes a message while another holds the row lock its stamp could need (the conversation of a
    /// send or an inbound apply, the quoted message of an erasure batch), in both commit orders.
    /// </summary>
    [Theory]
    [InlineData(LockingWriter.Send, true)]
    [InlineData(LockingWriter.Send, false)]
    [InlineData(LockingWriter.InboundApply, true)]
    [InlineData(LockingWriter.InboundApply, false)]
    [InlineData(LockingWriter.ErasureBatch, true)]
    [InlineData(LockingWriter.ErasureBatch, false)]
    public async Task AChangeAndAWriterHoldingARowLock_BothCommit(LockingWriter writer, bool changeCommitsFirst)
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cursor-two").ConfigureAwait(true);
        ApplyInboundResult quoted = await this.ApplyAsync(organization, account, "m1").ConfigureAwait(true);
        AppendOutboundResult reply = (await _stores!.OutboundMessages
            .AppendOutboundMessageAsync(organization, quoted.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, [])
            .ConfigureAwait(true))!.Value;
        await this.ExecAsync(
            $"UPDATE omni_message SET quoted_message_id = '{quoted.MessageId}' WHERE id = '{reply.MessageId}';").ConfigureAwait(true);
        long cursor = await this.CursorAsync(organization, quoted.ConversationId).ConfigureAwait(true);
        Guid conversation = quoted.ConversationId;

        OrganizationDbSession change = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
        await using (change.ConfigureAwait(true))
        {
            OrganizationDbSession holder = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
            await using (holder.ConfigureAwait(true))
            {
                await RunAsync(
                    holder,
                    writer == LockingWriter.ErasureBatch
                        ? "SELECT 1 FROM omni_message WHERE organization_id = $1 AND id = $2 FOR UPDATE"
                        : "SELECT 1 FROM omni_conversation WHERE organization_id = $1 AND id = $2 FOR UPDATE",
                    organization.Value,
                    writer == LockingWriter.ErasureBatch ? quoted.MessageId : conversation).ConfigureAwait(true);

                // A delivery state of the quoting reply, or a recall of it.
                await RunAsync(
                    change,
                    writer == LockingWriter.InboundApply
                        ? "UPDATE omni_message SET recalled_at = now() WHERE organization_id = $1 AND id = $2"
                        : "UPDATE omni_message SET delivery_state = 2 WHERE organization_id = $1 AND id = $2",
                    organization.Value,
                    reply.MessageId).ConfigureAwait(true);

                Guid written = writer == LockingWriter.ErasureBatch ? quoted.MessageId : Guid.CreateVersion7();
                await RunAsync(
                    holder,
                    writer == LockingWriter.ErasureBatch
                        ? "UPDATE omni_message SET body = '' WHERE organization_id = $1 AND id = $2"
                        : "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, delivery_state, quoted_message_id) "
                            + $"VALUES ($1, '{conversation}', 100, $2, {(writer == LockingWriter.Send ? 1 : 0)}, 0, '{quoted.MessageId}')",
                    organization.Value,
                    written).ConfigureAwait(true);

                if (changeCommitsFirst)
                {
                    Task committing = change.CommitAsync();
                    await this.WaitForBlockedCommitAsync(committing).ConfigureAwait(true);
                    await holder.CommitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                    await committing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                }
                else
                {
                    await holder.CommitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                    await change.CommitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                }

                Guid[] expected = changeCommitsFirst ? [reply.MessageId, written] : [written, reply.MessageId];
                IReadOnlyList<ChannelMessageRecord> changes = await this.ChangesAsync(organization, conversation, cursor).ConfigureAwait(true);
                Assert.Equal(expected, changes.Select(static m => m.Id));
            }
        }
    }

    private static async Task RunAsync(OrganizationDbSession session, string sql, Guid organization, Guid id)
    {
        using NpgsqlCommand command = new(sql, session.Connection, session.Transaction);
        _ = command.Parameters.AddWithValue(organization);
        _ = command.Parameters.AddWithValue(id);
        _ = await command.ExecuteNonQueryAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    private static async Task React(OrganizationDbSession session, OrganizationId organization, Guid messageId)
    {
        using NpgsqlCommand update = new(
            "UPDATE omni_message SET agent_reaction = 1 WHERE organization_id = $1 AND id = $2", session.Connection, session.Transaction);
        _ = update.Parameters.AddWithValue(organization.Value);
        _ = update.Parameters.AddWithValue(messageId);
        _ = await update.ExecuteNonQueryAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    // Until the other writer waits for a lock in this database, or has finished (which the caller then rejects).
    private async Task WaitForBlockedCommitAsync(Task writer)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", conn);
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (!writer.IsCompleted && (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))! == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The second writer neither finished nor waited.");
                await Task.Yield();
            }
        }
    }

    private Task<IReadOnlyList<ChannelMessageRecord>> ChangesAsync(OrganizationId organization, Guid conversationId, long afterModSeq)
        => _stores!.Messages.GetChangedMessagesAsync(organization, conversationId, afterModSeq, 100);

    private async Task<long> CursorAsync(OrganizationId organization, Guid conversationId)
        => (await _stores!.Conversations.GetConversationAsync(organization, conversationId).ConfigureAwait(false))!.LastModSeq;

    private Task<ApplyInboundResult> ApplyAsync(OrganizationId organization, Guid account, string providerMessageId)
        => _stores!.InboundMessages.ApplyInboundMessageAsync(
            organization,
            new InboundMessageInput
            {
                ChannelAccountId = account,
                ProviderThreadId = "t-1",
                ProviderUserId = "u-1",
                DisplayName = "Khách",
                ProviderMessageId = providerMessageId,
                Body = "nội dung " + providerMessageId,
                SentAt = s_sentAt,
            });

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, accountId);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
