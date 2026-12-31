// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

/// <summary>
/// A contact merge against the writers it shares rows with. Each test holds one row in a second transaction, waits
/// until the writers are blocked on it, and then takes the next step, so the lock order is forced and not raced.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ContactMergeLockOrderIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_low = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid s_high = Guid.Parse("01930000-0000-7000-8000-000000000002");

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresInboxQueryStore? _query;
    private OrganizationId _organization;
    private Guid _account;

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
            MaxPoolSize = 20,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _query = new PostgresInboxQueryStore(_runtimeDataSource);

        _organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            "INSERT INTO organization (id, slug, name, status) VALUES (@id, 'merge-locks', 'Organization merge locks', 1)",
            ("id", _organization.Value)).ConfigureAwait(false);
        ChannelAccountRecord account = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        _account = account.Id;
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
    public async Task Merge_AgainstATagWriteOverTheSameConversations_DoesNotDeadlock()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        // Stored against id order, so an unordered update reaches the higher id first.
        await this.NewConversationAsync(s_high, source, "high").ConfigureAwait(true);
        await this.NewConversationAsync(s_low, source, "low").ConfigureAwait(true);

        using Holder tagWrite = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await tagWrite.ExecAsync(TagSql.LockConversations, _organization.Value, new[] { s_low }).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        await tagWrite.ExecAsync(TagSql.LockConversations, _organization.Value, new[] { s_high }).ConfigureAwait(true);
        await tagWrite.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
        Assert.Equal(target, await this.ContactOfAsync(s_low).ConfigureAwait(true));
        Assert.Equal(target, await this.ContactOfAsync(s_high).ConfigureAwait(true));
    }

    [Fact]
    public async Task Merge_AgainstAnInboundMessageOnASourceConversation_DoesNotDeadlock()
    {
        ApplyInboundResult first = await this.ApplyAsync("u-source", "m1", "Before").ConfigureAwait(true);
        Guid source = await this.ContactOfAsync(first.ConversationId).ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);

        // The identity row stops the inbound apply after it locked the conversation and before it writes the contact.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync(
            "SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 AND contact_id = $2 FOR UPDATE",
            _organization.Value,
            source).ConfigureAwait(true);
        Task<ApplyInboundResult> inbound = this.ApplyAsync("u-source", "m2", "After");
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        Assert.True((await inbound.ConfigureAwait(true)).Created);
        Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
        Assert.Equal(target, await this.ContactOfAsync(first.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Merge_WhileAnInboundMessageOpensAConversation_LeavesNoneOnTheMergedContact()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name, created_at) VALUES (@o, @id, @c, @a, 'u-new', 'N', now())",
            ("o", _organization.Value),
            ("id", Guid.CreateVersion7()),
            ("c", source),
            ("a", _account)).ConfigureAwait(true);

        // The identity row stops the merge while it holds the contacts.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync(
            "SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 AND contact_id = $2 FOR UPDATE",
            _organization.Value,
            source).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<ApplyInboundResult> inbound = this.ApplyAsync("u-new", "m1", "N");
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
        ApplyInboundResult applied = await inbound.ConfigureAwait(true);
        Assert.Equal(target, await this.ContactOfAsync(applied.ConversationId).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Merge_WhenAConversationJoinsAContactAfterItsLocks_TakesItInTheSameOrder(bool joinsTheSurvivor)
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        Guid joined = joinsTheSurvivor ? target : source;
        await this.NewConversationAsync(s_low, source, "low").ConfigureAwait(true);

        using Holder contactHolder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await contactHolder.ExecAsync(
            "SELECT 1 FROM omni_contact WHERE organization_id = $1 AND id = $2 FOR NO KEY UPDATE",
            _organization.Value,
            joined).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedByAsync(contactHolder.ProcessId).ConfigureAwait(true);
        await this.NewConversationAsync(s_high, joined, "high").ConfigureAwait(true);

        // A writer that holds the new conversation and then writes its contact, as an inbound message does.
        using Holder writer = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await writer.ExecAsync("SELECT 1 FROM omni_conversation WHERE organization_id = $1 AND id = $2 FOR UPDATE", _organization.Value, s_high).ConfigureAwait(true);
        await contactHolder.CommitAsync().ConfigureAwait(true);
        await this.WaitForBlockedByAsync(writer.ProcessId).ConfigureAwait(true);
        await writer.ExecAsync("UPDATE omni_contact SET updated_at = now() WHERE organization_id = $1 AND id = $2", _organization.Value, joined).ConfigureAwait(true);
        await writer.CommitAsync().ConfigureAwait(true);

        MergeContactsOutcome outcome = await merge.ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(target, await this.ContactOfAsync(s_low).ConfigureAwait(true));
        Assert.Equal(target, await this.ContactOfAsync(s_high).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_AgainstATagWrite_DoesNotDeadlock_AndErasesAConversationThatArrivesMeanwhile()
    {
        Guid contact = await this.NewContactAsync().ConfigureAwait(true);
        Guid arriving = Guid.Parse("01930000-0000-7000-8000-000000000003");
        // Stored against id order, so an unordered update reaches the higher id first.
        await this.NewConversationAsync(s_high, contact, "high").ConfigureAwait(true);
        await this.NewConversationAsync(s_low, contact, "low").ConfigureAwait(true);

        using Holder tagWrite = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await tagWrite.ExecAsync(TagSql.LockConversations, _organization.Value, new[] { s_low }).ConfigureAwait(true);
        PostgresDataSubjectErasureStore erasures = new(_runtimeDataSource!);
        Task erasure = Task.Run(() => erasures.ScrubContactAsync(_organization, contact, s_now));
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        await this.NewConversationAsync(arriving, contact, "arriving").ConfigureAwait(true);
        await tagWrite.ExecAsync(TagSql.LockConversations, _organization.Value, new[] { s_high }).ConfigureAwait(true);
        await tagWrite.CommitAsync().ConfigureAwait(true);
        await erasure.ConfigureAwait(true);

        foreach (Guid conversation in new[] { s_low, s_high, arriving })
        {
            Assert.Equal($"erased:{conversation:D}", await this.ThreadOfAsync(conversation).ConfigureAwait(true));
        }
    }

    // The erasure is stopped at its event redaction (before the thread rename) or at the identity scrub (after it).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContactErasure_WithAMessageArriving_PutsItAndTheNextOnAContactThatIsNotErased(bool beforeThreadRename)
    {
        ApplyInboundResult first = await this.ApplyAsync("u-erase", "m1", "Before").ConfigureAwait(true);
        Guid erased = await this.ContactOfAsync(first.ConversationId).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, processed_at) VALUES (@o, @id, @a, 'k1', '{\"from\":\"u-erase\"}', now())",
            ("o", _organization.Value),
            ("id", Guid.CreateVersion7()),
            ("a", _account)).ConfigureAwait(true);

        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync(
            beforeThreadRename
                ? "SELECT 1 FROM omni_inbound_event WHERE organization_id = $1 FOR UPDATE"
                : "SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 FOR UPDATE",
            _organization.Value).ConfigureAwait(true);
        Task erasure = this.EraseAsync(erased);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<ApplyInboundResult> inbound = this.ApplyAsync("u-erase", "m2", "Later Name");
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);
        await erasure.ConfigureAwait(true);
        ApplyInboundResult second = await inbound.ConfigureAwait(true);
        ApplyInboundResult third = await this.ApplyAsync("u-erase", "m3", "Latest Name").ConfigureAwait(true);

        Guid fresh = await this.ContactOfAsync(second.ConversationId).ConfigureAwait(true);
        Assert.NotEqual(erased, fresh);
        Assert.Equal(second.ConversationId, third.ConversationId);
        Assert.False(await this.ScalarAsync<bool>("SELECT erased_at IS NOT NULL FROM omni_contact WHERE organization_id = $1 AND id = $2", fresh).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>(
            "SELECT display_name = '' AND provider_display_name = '' AND phone IS NULL FROM omni_contact WHERE organization_id = $1 AND id = $2",
            erased).ConfigureAwait(true));
        Assert.Equal($"erased:{first.ConversationId:D}", await this.ThreadOfAsync(first.ConversationId).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_conversation WHERE organization_id = $1 AND contact_id = $2", erased).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_WithAMessageOpeningAConversation_WaitsAndUsesAFreshContact()
    {
        Guid contact = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewIdentityAsync(contact, "u-new").ConfigureAwait(true);

        // The erasure is stopped at the identity: the contact is scrubbed and not committed.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync("SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 FOR UPDATE", _organization.Value).ConfigureAwait(true);
        Task erasure = this.EraseAsync(contact);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<ApplyInboundResult> inbound = this.ApplyAsync("u-new", "m1", "Later Name");
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        await erasure.ConfigureAwait(true);
        ApplyInboundResult applied = await inbound.ConfigureAwait(true);
        Assert.NotEqual(contact, await this.ContactOfAsync(applied.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_AfterAMergeIntoTheContact_ErasesTheMovedConversation()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewConversationAsync(s_high, target, "target").ConfigureAwait(true);
        await this.NewConversationAsync(s_low, source, "source").ConfigureAwait(true);
        await this.NewIdentityAsync(source, "u-source").ConfigureAwait(true);

        // The merge is stopped at the identity, with its conversation and contact locks held and nothing committed.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync("SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 FOR UPDATE", _organization.Value).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task erasure = this.EraseAsync(target);
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
        await erasure.ConfigureAwait(true);
        Assert.Equal($"erased:{s_low:D}", await this.ThreadOfAsync(s_low).ConfigureAwait(true));
        Assert.Equal($"erased:{s_high:D}", await this.ThreadOfAsync(s_high).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactUpdate_WaitingForAMergeOfTheContact_WritesNothingAndIsAConflict()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);

        // A second connection does what a merge does to the row and has not committed: a read still sees it unmerged.
        using Holder merge = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await merge.ExecAsync(
            "UPDATE omni_contact SET merged_into_id = $3 WHERE organization_id = $1 AND id = $2",
            _organization.Value,
            source,
            target).ConfigureAwait(true);
        Assert.Equal(source, (await _query!.GetContactAsync(_organization, source).ConfigureAwait(true))!.Id);

        Task<UpdateContactOutcome> update = Task.Run(() => _query.UpdateContactAsync(_organization, source, "Typed", "0900000001", s_now));
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        await merge.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, (await update.ConfigureAwait(true)).Status);
        foreach (Guid contact in (Guid[])[source, target])
        {
            ContactProfile stored = (await _query.GetContactAsync(_organization, contact).ConfigureAwait(true))!;
            Assert.Equal((target, "C", string.Empty), (stored.Id, stored.DisplayName, stored.Phone));
        }
    }

    [Fact]
    public async Task ContactErasure_BeforeAMergeIntoTheContact_RefusesTheMerge()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewConversationAsync(s_low, source, "source").ConfigureAwait(true);
        await this.NewIdentityAsync(target, "u-target").ConfigureAwait(true);

        // The erasure is stopped at the identity, with its contact lock held and nothing committed.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync("SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 FOR UPDATE", _organization.Value).ConfigureAwait(true);
        Task erasure = this.EraseAsync(target);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        await erasure.ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, (await merge.ConfigureAwait(true)).Status);
        Assert.Equal(source, await this.ContactOfAsync(s_low).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_WhenAConversationJoinsAfterItsLocks_TakesItInTheSameOrder()
    {
        Guid contact = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewConversationAsync(s_low, contact, "low").ConfigureAwait(true);

        using Holder contactHolder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await contactHolder.ExecAsync(
            "SELECT 1 FROM omni_contact WHERE organization_id = $1 AND id = $2 FOR NO KEY UPDATE",
            _organization.Value,
            contact).ConfigureAwait(true);
        Task erasure = this.EraseAsync(contact);
        await this.WaitForBlockedByAsync(contactHolder.ProcessId).ConfigureAwait(true);
        await this.NewConversationAsync(s_high, contact, "high").ConfigureAwait(true);

        using Holder writer = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await writer.ExecAsync("SELECT 1 FROM omni_conversation WHERE organization_id = $1 AND id = $2 FOR UPDATE", _organization.Value, s_high).ConfigureAwait(true);
        await contactHolder.CommitAsync().ConfigureAwait(true);
        await this.WaitForBlockedByAsync(writer.ProcessId).ConfigureAwait(true);
        await writer.ExecAsync("UPDATE omni_contact SET updated_at = now() WHERE organization_id = $1 AND id = $2", _organization.Value, contact).ConfigureAwait(true);
        await writer.CommitAsync().ConfigureAwait(true);

        await erasure.ConfigureAwait(true);
        Assert.Equal($"erased:{s_high:D}", await this.ThreadOfAsync(s_high).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("survivor")]
    [InlineData("source")]
    [InlineData("one of several")]
    [InlineData("behind a merged id")]
    public async Task Merge_WithAGroup_IsInvalidAndWritesNothing(string groupIs)
    {
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        Guid direct = await this.NewContactAsync().ConfigureAwait(true);
        Guid stale = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewConversationAsync(s_low, target, "target").ConfigureAwait(true);
        await this.NewConversationAsync(s_high, direct, "direct").ConfigureAwait(true);
        ApplyInboundResult applied = await this.ApplyGroupAsync("g-1", "m1").ConfigureAwait(true);
        Guid group = await this.ContactOfAsync(applied.ConversationId).ConfigureAwait(true);
        await this.ExecAsync(
            "UPDATE omni_contact SET merged_into_id = @root WHERE organization_id = @o AND id = @id",
            ("o", _organization.Value),
            ("id", stale),
            ("root", group)).ConfigureAwait(true);

        (Guid survivor, Guid[] sources) = groupIs switch
        {
            "survivor" => (group, new[] { direct }),
            "source" => (target, [group]),
            "one of several" => (target, [direct, group]),
            _ => (target, [stale]),
        };
        string before = await this.MergeStateAsync().ConfigureAwait(true);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(_organization, MemberId.NewVersion7(), survivor, sources, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Equal(before, await this.MergeStateAsync().ConfigureAwait(true));
    }

    // The group message is stopped at its commit: it holds its contact and its conversation is not visible yet.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Merge_AfterAGroupMessageThatIsNotCommittedYet_IsInvalidAndDoesNotDeadlock(bool groupIsSurvivor)
    {
        _ = await this.ApplyAsync("u-other", "m1", "Other").ConfigureAwait(true);
        Guid group = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewIdentityAsync(group, GroupIdentityKey.For("g-1")).ConfigureAwait(true);
        Guid direct = await this.NewContactAsync().ConfigureAwait(true);

        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync("SELECT 1 FROM omni_change_counter WHERE organization_id = $1 FOR UPDATE", _organization.Value).ConfigureAwait(true);
        Task<ApplyInboundResult> inbound = this.ApplyGroupAsync("g-1", "m2");
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = groupIsSurvivor ? this.MergeAsync(group, direct) : this.MergeAsync(direct, group);
        await this.WaitForBlockedAsync(2).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        ApplyInboundResult applied = await inbound.ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, (await merge.ConfigureAwait(true)).Status);
        Assert.Equal(group, await this.ContactOfAsync(applied.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Merge_WhileAGroupSendsItsFirstMessage_LeavesTheGroupOnItsOwnContact()
    {
        Guid source = await this.NewContactAsync().ConfigureAwait(true);
        Guid target = await this.NewContactAsync().ConfigureAwait(true);
        await this.NewConversationAsync(s_low, source, "source").ConfigureAwait(true);
        await this.NewIdentityAsync(source, "u-source").ConfigureAwait(true);

        // The merge is stopped at the identity, with its conversation and contact locks held and nothing committed.
        using Holder holder = await Holder.BeginAsync(_adminDataSource!).ConfigureAwait(true);
        await holder.ExecAsync("SELECT 1 FROM omni_channel_identity WHERE organization_id = $1 FOR UPDATE", _organization.Value).ConfigureAwait(true);
        Task<MergeContactsOutcome> merge = this.MergeAsync(target, source);
        await this.WaitForBlockedAsync(1).ConfigureAwait(true);
        ApplyInboundResult applied = await this.ApplyGroupAsync("g-new", "m1").WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await holder.CommitAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
        Guid group = await this.ContactOfAsync(applied.ConversationId).ConfigureAwait(true);
        Assert.NotEqual(target, group);
        Assert.NotEqual(source, group);
    }

    private Task<ApplyInboundResult> ApplyGroupAsync(string thread, string messageId)
        => Task.Run(() => _stores!.InboundMessages.ApplyInboundMessageAsync(_organization, new InboundMessageInput
        {
            ChannelAccountId = _account,
            ProviderThreadId = thread,
            ProviderUserId = GroupIdentityKey.For(thread),
            DisplayName = "Nhóm",
            ProviderMessageId = messageId,
            Body = "hello",
            SentAt = s_now,
            Kind = ChannelConversationKind.Group,
        }));

    // Everything a merge writes: who owns each conversation and identity, the merge pointers, the merge log and the audit.
    private async Task<string> MergeStateAsync()
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(
            """
            SELECT concat_ws('|',
                (SELECT string_agg(id::text || contact_id::text, ',' ORDER BY id) FROM omni_conversation WHERE organization_id = $1),
                (SELECT string_agg(id::text || contact_id::text, ',' ORDER BY id) FROM omni_channel_identity WHERE organization_id = $1),
                (SELECT string_agg(id::text || COALESCE(merged_into_id::text, '-') || updated_at::text, ',' ORDER BY id) FROM omni_contact WHERE organization_id = $1),
                (SELECT count(*) FROM omni_contact_merge_log WHERE organization_id = $1),
                (SELECT count(*) FROM audit_log WHERE organization_id = $1));
            """);
        _ = cmd.Parameters.AddWithValue(_organization.Value);
        return (string)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private Task EraseAsync(Guid contactId)
        => Task.Run(() => new PostgresDataSubjectErasureStore(_runtimeDataSource!).ScrubContactAsync(_organization, contactId, s_now));

    private Task NewIdentityAsync(Guid contactId, string providerUserId)
        => this.ExecAsync(
            "INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name, created_at) VALUES (@o, @id, @c, @a, @u, 'N', now())",
            ("o", _organization.Value),
            ("id", Guid.CreateVersion7()),
            ("c", contactId),
            ("a", _account),
            ("u", providerUserId));

    private async Task<T> ScalarAsync<T>(string sql, Guid id)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(sql);
        _ = cmd.Parameters.AddWithValue(_organization.Value);
        _ = cmd.Parameters.AddWithValue(id);
        return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<string> ThreadOfAsync(Guid conversationId)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand("SELECT provider_thread_id FROM omni_conversation WHERE organization_id = $1 AND id = $2");
        _ = cmd.Parameters.AddWithValue(_organization.Value);
        _ = cmd.Parameters.AddWithValue(conversationId);
        return (string)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private Task<MergeContactsOutcome> MergeAsync(Guid target, Guid source)
        => Task.Run(() => _query!.MergeContactsAsync(_organization, MemberId.NewVersion7(), target, [source], s_now));

    private Task<ApplyInboundResult> ApplyAsync(string providerUserId, string messageId, string displayName)
        => Task.Run(() => _stores!.InboundMessages.ApplyInboundMessageAsync(_organization, new InboundMessageInput
        {
            ChannelAccountId = _account,
            ProviderThreadId = providerUserId,
            ProviderUserId = providerUserId,
            DisplayName = displayName,
            ProviderMessageId = messageId,
            Body = "hello",
            SentAt = s_now,
        }));

    private async Task<Guid> NewContactAsync()
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_contact (organization_id, id, display_name, provider_display_name, created_at, updated_at) VALUES (@o, @id, 'C', 'C', now(), now())",
            ("o", _organization.Value),
            ("id", id)).ConfigureAwait(false);
        return id;
    }

    private Task NewConversationAsync(Guid id, Guid contactId, string thread)
        => this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, created_at, updated_at) VALUES (@o, @id, @a, @c, @t, 1, now(), now())",
            ("o", _organization.Value),
            ("id", id),
            ("a", _account),
            ("c", contactId),
            ("t", thread));

    private async Task<Guid> ContactOfAsync(Guid conversationId)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand("SELECT contact_id FROM omni_conversation WHERE organization_id = $1 AND id = $2");
        _ = cmd.Parameters.AddWithValue(_organization.Value);
        _ = cmd.Parameters.AddWithValue(conversationId);
        return (Guid)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private Task WaitForBlockedAsync(int expected)
        => this.WaitForCountAsync(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'",
            expected);

    private Task WaitForBlockedByAsync(int processId)
        => this.WaitForCountAsync(
            FormattableString.Invariant($"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {processId} = ANY(pg_blocking_pids(pid))"),
            1);

    private async Task WaitForCountAsync(string sql, int expected)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(sql);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while ((long)(await cmd.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false))! < expected)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(false);
        }
    }

    private async Task ExecAsync(string sql, params (string Name, object Value)[] parameters)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(sql);
        foreach ((string name, object value) in parameters)
        {
            _ = cmd.Parameters.AddWithValue(name, value);
        }

        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>A second transaction that keeps its row locks until it commits.</summary>
    private sealed class Holder : IDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;

        private Holder(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        public int ProcessId => _connection.ProcessID;

        public static async Task<Holder> BeginAsync(NpgsqlDataSource dataSource)
        {
            NpgsqlConnection connection = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
            return new Holder(connection, await connection.BeginTransactionAsync().ConfigureAwait(false));
        }

        public async Task ExecAsync(string sql, params object[] parameters)
        {
            using NpgsqlCommand cmd = new(sql, _connection, _transaction);
            foreach (object value in parameters)
            {
                _ = cmd.Parameters.AddWithValue(value);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        public Task CommitAsync() => _transaction.CommitAsync();

        public void Dispose()
        {
            _transaction.Dispose();
            _connection.Dispose();
        }
    }
}
