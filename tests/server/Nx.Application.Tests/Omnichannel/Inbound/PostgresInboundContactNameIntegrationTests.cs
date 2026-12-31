// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>The name of a contact and of a channel identity when messages come with and without one, on PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresInboundContactNameIntegrationTests : IAsyncLifetime
{
    private const string MessengerThread = "24000000000000001";
    private const string ZaloThread = "71000000000000002";
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresInboxQueryStore? _query;
    private OrganizationId _organization;
    private Guid _messenger;
    private Guid _zalo;
    private int _sent;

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
        _query = new PostgresInboxQueryStore(_runtimeDataSource);

        _organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{_organization.Value}', 'contact-names', 'Organization contact names', 1)")
            .ConfigureAwait(false);
        _messenger = await this.SeedAccountAsync(ChannelKind.FacebookPage).ConfigureAwait(false);
        _zalo = await this.SeedAccountAsync(ChannelKind.ZaloPersonal).ConfigureAwait(false);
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
    public async Task MergedIntoANamedContact_NoMessageRenamesIt_AndEachIdentityKeepsItsOwnName()
    {
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Guid survivor = await this.MergeAsync(target: zalo, source: messenger).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
        Assert.Equal("Lan Zalo", await this.EventNameAsync(messenger).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        Assert.Equal("Lan Zalo", await this.EventNameAsync(zalo).ConfigureAwait(true));
        Assert.Equal(MessengerThread, await this.IdentityNameAsync(_messenger, MessengerThread).ConfigureAwait(true));
        Assert.Equal("Lan Zalo", await this.IdentityNameAsync(_zalo, ZaloThread).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Facebook").ConfigureAwait(true);
        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
        Assert.Equal("Lan Facebook", await this.IdentityNameAsync(_messenger, MessengerThread).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergedContactWithTwoRealNames_KeepsItsName_AndTheIdentityFollowsItsProvider()
    {
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Facebook").ConfigureAwait(true);
        Guid survivor = await this.MergeAsync(target: zalo, source: messenger).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Facebook mới").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo mới").ConfigureAwait(true);

        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
        Assert.Equal("Lan Facebook mới", await this.IdentityNameAsync(_messenger, MessengerThread).ConfigureAwait(true));
        Assert.Equal("Lan Zalo mới", await this.IdentityNameAsync(_zalo, ZaloThread).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergedIntoAContactNamedByItsThreadId_TheNextRealNameNamesIt()
    {
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        Guid survivor = await this.MergeAsync(target: messenger, source: zalo).ConfigureAwait(true);
        Assert.Equal((MessengerThread, MessengerThread), await this.NamesAsync(survivor).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);

        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
        Assert.Equal("Lan Zalo", await this.EventNameAsync(messenger).ConfigureAwait(true));
        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergedContactWithoutAnyName_TakesTheCustomersName()
    {
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Guid survivor = await this.MergeAsync(target: zalo, source: messenger).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET display_name = '', provider_display_name = '' WHERE id = '{survivor}'").ConfigureAwait(true);

        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);

        Assert.Equal(("Lan Zalo", "Lan Zalo"), await this.NamesAsync(survivor).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactWithOneIdentity_IsNamedByTheThreadIdOnce_ThenFollowsItsProvider()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_messenger, MessengerThread, name: "  ").ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(first).ConfigureAwait(true);
        Assert.Equal((MessengerThread, MessengerThread), await this.NamesAsync(contact).ConfigureAwait(true));
        Assert.Equal(MessengerThread, await this.IdentityNameAsync(_messenger, MessengerThread).ConfigureAwait(true));
        DateTime updatedAt = await this.UpdatedAtAsync(contact).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Assert.Equal(updatedAt, await this.UpdatedAtAsync(contact).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Trần").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "  ").ConfigureAwait(true);

        Assert.Equal(("Lan Trần", "Lan Trần"), await this.NamesAsync(contact).ConfigureAwait(true));
        Assert.Equal("Lan Trần", await this.IdentityNameAsync(_messenger, MessengerThread).ConfigureAwait(true));
    }

    [Fact]
    public async Task NameTypedByAnAgent_Wins_WhileTheProviderNameIsKeptUpToDate()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(first).ConfigureAwait(true);
        _ = await _query!.UpdateContactAsync(_organization, contact, "Chị Lan", null, s_now).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan").ConfigureAwait(true);

        Assert.Equal(("Chị Lan", "Lan"), await this.NamesAsync(contact).ConfigureAwait(true));
    }

    [Fact]
    public async Task OwnMessage_NamesANewContactByTheThreadId_AndRenamesNobody()
    {
        ApplyInboundResult own = await this.ReceiveAsync(_zalo, ZaloThread, name: "", isSelf: true).ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(own).ConfigureAwait(true);
        Assert.Equal((ZaloThread, ZaloThread), await this.NamesAsync(contact).ConfigureAwait(true));
        Assert.Equal(ZaloThread, await this.IdentityNameAsync(_zalo, ZaloThread).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Cửa hàng", isSelf: true).ConfigureAwait(true);

        Assert.Equal(("Lan", "Lan"), await this.NamesAsync(contact).ConfigureAwait(true));
        Assert.Equal("Lan", await this.IdentityNameAsync(_zalo, ZaloThread).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedTypedName_WithoutAProviderName_StaysOnShow_UntilTheProviderNamesIt()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(first).ConfigureAwait(true);
        _ = await _query!.UpdateContactAsync(_organization, contact, "Chị Lan", null, s_now).ConfigureAwait(true);
        _ = await _query.UpdateContactAsync(_organization, contact, null, null, s_now).ConfigureAwait(true);

        Assert.Equal("Chị Lan", await this.EventNameAsync(first).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, "g-1", "Nhóm bán hàng", kind: ChannelConversationKind.Group).ConfigureAwait(true);

        Assert.Equal("Nhóm bán hàng", await this.EventNameAsync(first).ConfigureAwait(true));
    }

    [Fact]
    public async Task Group_FollowsItsTitle_AndStaysUnnamedOrUnchangedWithoutOne()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(first).ConfigureAwait(true);
        Assert.Equal((string.Empty, string.Empty), await this.NamesAsync(contact).ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.IdentityNameAsync(_zalo, GroupIdentityKey.For("g-1")).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, "g-1", "Nhóm bán hàng", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        _ = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);

        Assert.Equal(("Nhóm bán hàng", "Nhóm bán hàng"), await this.NamesAsync(contact).ConfigureAwait(true));
    }

    private async Task<ApplyInboundResult> ReceiveAsync(
        Guid account,
        string thread,
        string name,
        bool isSelf = false,
        ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        string messageId = $"m{++_sent}";
        return await _stores!.InboundMessages.ApplyInboundMessageAsync(_organization, new InboundMessageInput
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = kind == ChannelConversationKind.Group ? GroupIdentityKey.For(thread) : thread,
            DisplayName = name,
            ProviderMessageId = messageId,
            Body = "xin chào",
            SentAt = s_now.AddMinutes(_sent),
            IsSelf = isSelf,
            Kind = kind,
        }).ConfigureAwait(false);
    }

    private async Task<Guid> MergeAsync(ApplyInboundResult target, ApplyInboundResult source)
    {
        Guid targetContact = await this.ContactOfAsync(target).ConfigureAwait(false);
        Guid sourceContact = await this.ContactOfAsync(source).ConfigureAwait(false);
        MergeContactsOutcome outcome = await _query!
            .MergeContactsAsync(_organization, MemberId.NewVersion7(), targetContact, [sourceContact], s_now)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return targetContact;
    }

    private async Task<Guid> ContactOfAsync(ApplyInboundResult applied)
        => (await _stores!.Conversations.GetConversationAsync(_organization, applied.ConversationId).ConfigureAwait(false))!.ContactId;

    // The row that the conversation event sends to the clients.
    private async Task<string> EventNameAsync(ApplyInboundResult applied)
        => (await _stores!.Conversations.GetConversationSummaryAsync(_organization, MemberId.NewVersion7(), applied.ConversationId).ConfigureAwait(false))!.ContactDisplayName;

    private async Task<(string Shown, string Provider)> NamesAsync(Guid contactId)
    {
        ContactProfile contact = (await _query!.GetContactAsync(_organization, contactId).ConfigureAwait(false))!;
        return (contact.DisplayName, await this.ScalarAsync<string>($"SELECT provider_display_name FROM omni_contact WHERE id = '{contactId}'").ConfigureAwait(false));
    }

    private Task<string> IdentityNameAsync(Guid account, string providerUserId)
        => this.ScalarAsync<string>($"SELECT display_name FROM omni_channel_identity WHERE channel_account_id = '{account}' AND provider_user_id = '{providerUserId}'");

    private Task<DateTime> UpdatedAtAsync(Guid contactId)
        => this.ScalarAsync<DateTime>($"SELECT updated_at FROM omni_contact WHERE id = '{contactId}'");

    private async Task<Guid> SeedAccountAsync(ChannelKind kind)
    {
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            Kind = kind,
            DisplayName = "CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return saved.Id;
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

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
