// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

/// <summary>
/// Every new message writes its conversation's contact, through the trigger that keeps the time of the newest message. So
/// every writer takes its conversations first, then the contact, then counter rows. Each test stops one writer half way by
/// holding a row it needs, starts a second, and lets go: taken in another order, the two deadlock.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmniContactLockOrderIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_sent = new(2026, 12, 29, 3, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _member = Guid.CreateVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status, created_at) VALUES ('{_organization.Value}', 'locks', 'locks', 1, now())").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES ('{_organization.Value}', '{_member}', 'M', 'm@locks.vn', 0, 1, now())").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{_organization.Value}', '{_account}', 1, 'Kênh', 2, '{_member}')").ConfigureAwait(false);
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
        NpgsqlConnectionStringBuilder runtime = new(_postgres.GetConnectionString()) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task TwoMessagesOfOneMergedContact_OnOneCounter_DoNotDeadlock()
    {
        PostgresInboundMessageStore inbound = new(_runtime!);
        (Guid contact, _) = await this.MergedContactAsync(inbound).ConfigureAwait(true);

        // The counter row both messages add to.
        using NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        using NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
        await LockAsync(holder, "SELECT 1 FROM omni_care_count FOR UPDATE").ConfigureAwait(true);

        Task unchanged = inbound.ApplyInboundMessageAsync(_organization, this.Message("peer-1", "Khách", "a2") with { SentAt = s_sent.AddMinutes(1) });
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        // This one writes the contact's phone, so it holds the contact before it comes to the counter.
        Task withPhone = inbound.ApplyInboundMessageAsync(_organization, this.Message("peer-2", "Khách", "b2") with { SentAt = s_sent.AddMinutes(1), Body = "số của em 0901234567" });
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await held.CommitAsync().ConfigureAwait(true);

        await Task.WhenAll(unchanged, withPhone).ConfigureAwait(true);
        Assert.Equal(
            s_sent.AddMinutes(1).UtcDateTime,
            await this.ScalarAsync($"SELECT last_message_at FROM omni_contact WHERE id = '{contact}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task AReply_TakesTheContact_BeforeItsCounterRow()
    {
        PostgresInboundMessageStore inbound = new(_runtime!);
        (Guid contact, Guid conversation) = await this.MergedContactAsync(inbound).ConfigureAwait(true);
        PostgresOutboundMessageStore outbound = new(_runtime!);
        _ = await this.ReplyAsync(outbound, conversation, "chào").ConfigureAwait(true);

        using NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        using NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
        await LockAsync(holder, "SELECT 1 FROM omni_care_count FOR UPDATE").ConfigureAwait(true);
        Task reply = this.ReplyAsync(outbound, conversation, "vâng");
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => this.ExecAsync($"SELECT 1 FROM omni_contact WHERE id = '{contact}' FOR NO KEY UPDATE NOWAIT")).ConfigureAwait(true);

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, refused.SqlState);
        await held.CommitAsync().ConfigureAwait(true);
        await reply.ConfigureAwait(true);
    }

    [Theory]
    [InlineData("peer-1", "peer-2")]
    [InlineData("peer-2", "peer-1")]
    public async Task TheNextFollowUpOnAnotherConversation_AndAMessageOnIt_DoNotDeadlock(string from, string to)
    {
        PostgresInboundMessageStore inbound = new(_runtime!);
        _ = await this.MergedContactAsync(inbound).ConfigureAwait(true);
        Guid current = await this.ConversationOfAsync(from).ConfigureAwait(true);
        Guid next = await this.ConversationOfAsync(to).ConfigureAwait(true);
        PostgresFollowUpStore followUps = new(_runtime!);
        FollowUpWrite set = await followUps.SetAsync(_organization, current, this.Draft(current), new MemberId(_member), s_sent).ConfigureAwait(true);

        using NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        using NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
        await LockAsync(holder, "SELECT 1 FROM omni_follow_up FOR UPDATE").ConfigureAwait(true);
        Task<FollowUpWrite> finished = followUps.FinishAsync(_organization, set.Open!.Id, set.Open.Version, new MemberId(_member), this.Draft(next), s_sent);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task message = inbound.ApplyInboundMessageAsync(_organization, this.Message(to, "Khách", "n1") with { SentAt = s_sent.AddMinutes(1) });
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await held.CommitAsync().ConfigureAwait(true);

        await Task.WhenAll(finished, message).ConfigureAwait(true);
        Assert.Equal(next, (await finished.ConfigureAwait(true)).Open!.ConversationId);
    }

    [Fact]
    public async Task TheNextFollowUp_TakesBothConversations_InTheOrderAMergeDoes()
    {
        PostgresInboundMessageStore inbound = new(_runtime!);
        _ = await this.MergedContactAsync(inbound).ConfigureAwait(true);
        Guid first = await this.ConversationOfAsync("peer-1").ConfigureAwait(true);
        Guid second = await this.ConversationOfAsync("peer-2").ConfigureAwait(true);
        (Guid low, Guid high) = first.CompareTo(second) < 0 ? (first, second) : (second, first);
        PostgresFollowUpStore followUps = new(_runtime!);
        FollowUpWrite set = await followUps.SetAsync(_organization, high, this.Draft(high), new MemberId(_member), s_sent).ConfigureAwait(true);

        // A merge locks the conversations it moves one after another, in id order.
        using NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        using NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
        await LockAsync(holder, $"SELECT 1 FROM omni_conversation WHERE id = '{low}' FOR UPDATE").ConfigureAwait(true);
        Task<FollowUpWrite> finished = followUps.FinishAsync(_organization, set.Open!.Id, set.Open.Version, new MemberId(_member), this.Draft(low), s_sent);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        await LockAsync(holder, $"SELECT 1 FROM omni_conversation WHERE id = '{high}' FOR UPDATE").ConfigureAwait(true);
        await held.CommitAsync().ConfigureAwait(true);

        Assert.Equal(low, (await finished.ConfigureAwait(true)).Open!.ConversationId);
    }

    // A writer without a conversation starts at the contact. A merge holds it by the time it comes to the follow-up.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFollowUpWithoutAConversation_AndAMergeOfItsContact_DoNotDeadlock(bool mergeFirst)
    {
        Guid survivor = await this.HandAddedAsync().ConfigureAwait(true);
        Guid source = await this.HandAddedAsync().ConfigureAwait(true);
        PostgresFollowUpStore followUps = new(_runtime!);
        PostgresInboxQueryStore inbox = new(_runtime!);
        FollowUpWrite set = await followUps.SetForContactAsync(_organization, source, this.Draft(Guid.Empty), new MemberId(_member), s_sent).ConfigureAwait(true);

        using NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        using NpgsqlTransaction held = await holder.BeginTransactionAsync().ConfigureAwait(true);
        await LockAsync(holder, "SELECT 1 FROM omni_follow_up FOR UPDATE").ConfigureAwait(true);
        Task<FollowUpWrite> Finish() => followUps.FinishAsync(_organization, set.Open!.Id, set.Open.Version, new MemberId(_member), this.Draft(Guid.Empty), s_sent);
        Task<MergeContactsOutcome> Merge() => inbox.MergeContactsAsync(_organization, new MemberId(_member), survivor, [source], s_sent);
        Task<FollowUpWrite>? finished = null;
        Task<MergeContactsOutcome>? merged = null;
        if (mergeFirst)
        {
            merged = Merge();
        }
        else
        {
            finished = Finish();
        }

        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        finished ??= Finish();
        merged ??= Merge();
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await held.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await merged.ConfigureAwait(true)).Status);
        FollowUpWrite done = await finished.ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, done.Status);
        // The next one ends on the survivor, whichever came first.
        Assert.Equal(done.Open!.Id, (await followUps.ListAsync(_organization, survivor, 5).ConfigureAwait(true)).Open!.Id);
    }

    private async Task<Guid> HandAddedAsync()
    {
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, created_by_member_id) VALUES ('{_organization.Value}', '{contact}', 'Khách', '{_member}')").ConfigureAwait(false);
        return contact;
    }

    private FollowUpInput Draft(Guid conversation)
        => new(FollowUpKind.Call, "gọi", s_sent.AddDays(1), _member) { ConversationId = conversation };

    private InboundMessageInput Message(string peer, string name, string id)
        => new()
        {
            ChannelAccountId = _account,
            ProviderThreadId = peer,
            ProviderUserId = peer,
            DisplayName = name,
            ProviderMessageId = id,
            Body = "xin chào",
            SentAt = s_sent,
        };

    private Task<AppendOutboundResult?> ReplyAsync(PostgresOutboundMessageStore outbound, Guid conversation, string body)
        => outbound.AppendOutboundMessageAsync(_organization, conversation, Guid.CreateVersion7(), new MemberId(_member), body, null, null, splitCaption: false, []);

    private static async Task LockAsync(NpgsqlConnection connection, string sql)
    {
        using NpgsqlCommand command = new(sql, connection);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    // Two conversations of one contact on one account, as a merge leaves them, each with a counted message.
    private async Task<(Guid Contact, Guid Conversation)> MergedContactAsync(PostgresInboundMessageStore inbound)
    {
        ApplyInboundResult first = await inbound.ApplyInboundMessageAsync(_organization, this.Message("peer-1", "Khách", "a1")).ConfigureAwait(false);
        ApplyInboundResult second = await inbound.ApplyInboundMessageAsync(_organization, this.Message("peer-2", "Khách", "b1")).ConfigureAwait(false);
        Guid contact = (Guid)(await this.ScalarAsync($"SELECT contact_id FROM omni_conversation WHERE id = '{first.ConversationId}'").ConfigureAwait(false))!;
        await this.ExecAsync($"UPDATE omni_channel_identity SET contact_id = '{contact}'").ConfigureAwait(false);
        await this.ExecAsync($"UPDATE omni_conversation SET contact_id = '{contact}' WHERE id = '{second.ConversationId}'").ConfigureAwait(false);
        return (contact, first.ConversationId);
    }

    private async Task<Guid> ConversationOfAsync(string peer)
        => (Guid)(await this.ScalarAsync($"SELECT id FROM omni_conversation WHERE provider_thread_id = '{peer}'").ConfigureAwait(false))!;

    private async Task WaitForBlockedAsync(int writers)
    {
        for (int attempt = 0; attempt < 500; attempt++)
        {
            long blocked = Convert.ToInt64(
                await this.ScalarAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            if (blocked >= writers)
            {
                return;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.Fail($"{writers} writers did not come to wait for a lock.");
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }
}
