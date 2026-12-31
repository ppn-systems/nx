// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

[Trait("Category", "Integration")]
public sealed class ConversationMarkerPullStoreIntegrationTests : IAsyncLifetime
{
    private const string SecretThreadId = "thread-secret-4242";

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresConversationMarkerStore? _markers;
    private PostgresConversationMarkerPullStore? _pulls;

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
            MaxPoolSize = 32,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _markers = new PostgresConversationMarkerStore(_runtimeDataSource);
        _pulls = new PostgresConversationMarkerPullStore(_runtimeDataSource);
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
    public async Task ReadMarkerStates_ReturnsAccountConversationsWithPendingFlags_AndDatabaseNow()
    {
        Seeded seed = await this.SeedAsync("read").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        DateTimeOffset before = DateTimeOffset.UtcNow.AddMinutes(-5);

        ConversationMarkerLocalSnapshot snapshot = await _pulls!.ReadMarkerStatesAsync(seed.Organization, seed.Account).ConfigureAwait(true);

        ConversationMarkerLocalState state = Assert.Single(snapshot.States);
        Assert.Equal(seed.Conversation, state.ConversationId);
        Assert.Equal(SecretThreadId, state.ProviderThreadId);
        Assert.True(state.Pinned);
        Assert.True(state.PinPending);
        Assert.False(state.MutePending);
        Assert.False(state.ManualUnreadPending);
        _ = Assert.NotNull(state.UpdatedAt);
        Assert.True(snapshot.ReadAt > before);
        Assert.True(snapshot.ReadAt >= state.UpdatedAt);
        Assert.DoesNotContain(SecretThreadId, state.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_FirstEverMarker_InsertsOnlyTheChangedColumn()
    {
        Seeded seed = await this.SeedAsync("first").ConfigureAwait(true);
        int changed = await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), DateTimeOffset.UtcNow).ConfigureAwait(true);
        Assert.Equal(1, changed);
        ConversationMarkerState state = (await _markers!.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!;
        Assert.True(state.Pinned);
        Assert.Null(state.MutedUntil);
        Assert.False(state.ManualUnread);
    }

    [Fact]
    public async Task Apply_ExistingMarker_UpdatesOnlyTheChangedKindColumn()
    {
        Seeded seed = await this.SeedAsync("existing").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_conversation_marker (organization_id, conversation_id, pinned, manual_unread, updated_at) VALUES ('{seed.Organization.Value}', '{seed.Conversation}', true, true, now() - interval '1 hour');").ConfigureAwait(true);
        DateTimeOffset until = DateTimeOffset.UtcNow.AddHours(2);

        Assert.Equal(1, await this.ApplyAsync(seed, ConversationMarkerChange.Mute(until), DateTimeOffset.UtcNow).ConfigureAwait(true));

        ConversationMarkerState state = (await _markers!.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!;
        Assert.True(state.Pinned);
        Assert.True(state.ManualUnread);
        _ = Assert.NotNull(state.MutedUntil);
        Assert.True((state.MutedUntil!.Value - until).Duration() < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Apply_PendingPushOfSameKind_IsNoOp_LocalIntentWins()
    {
        Seeded seed = await this.SeedAsync("pending").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);

        Assert.Equal(0, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(false), DateTimeOffset.UtcNow.AddHours(1)).ConfigureAwait(true));

        Assert.True((await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!.Pinned);
    }

    [Fact]
    public async Task Apply_PendingPushOfOtherKind_StillApplies()
    {
        Seeded seed = await this.SeedAsync("otherkind").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);

        Assert.Equal(1, await this.ApplyAsync(seed, ConversationMarkerChange.ManualUnread(true), DateTimeOffset.UtcNow.AddHours(1)).ConfigureAwait(true));

        ConversationMarkerState state = (await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!;
        Assert.True(state.Pinned);
        Assert.True(state.ManualUnread);
    }

    [Fact]
    public async Task Apply_LocalWriteAfterReadAt_IsNoOp()
    {
        Seeded seed = await this.SeedAsync("newer").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.ManualUnread(true), seed.Member).ConfigureAwait(true);
        await this.ExecAsync($"DELETE FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}';").ConfigureAwait(true);

        // The marker row was written now; a read time before it means the local write is newer.
        Assert.Equal(0, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), DateTimeOffset.UtcNow.AddHours(-1)).ConfigureAwait(true));
        Assert.False((await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!.Pinned);
    }

    [Fact]
    public async Task Apply_OtherChannelAccountConversation_IsNoOp()
    {
        Seeded seed = await this.SeedAsync("otheracct").ConfigureAwait(true);
        int changed = await _pulls!.ApplyPulledMarkersAsync(
            seed.Organization,
            Guid.CreateVersion7(),
            [new ConversationMarkerPulledChange(seed.Conversation, ConversationMarkerChange.Pin(true))],
            DateTimeOffset.UtcNow).ConfigureAwait(true);
        Assert.Equal(0, changed);
        Assert.Null(await _markers!.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true));
    }

    [Fact]
    public async Task Apply_OtherOrganization_IsNoOp_AndRlsHidesTheRow()
    {
        Seeded a = await this.SeedAsync("alpha").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("beta").ConfigureAwait(true);

        int changed = await _pulls!.ApplyPulledMarkersAsync(
            b.Organization,
            a.Account,
            [new ConversationMarkerPulledChange(a.Conversation, ConversationMarkerChange.Pin(true))],
            DateTimeOffset.UtcNow).ConfigureAwait(true);

        Assert.Equal(0, changed);
        Assert.Empty((await _pulls.ReadMarkerStatesAsync(b.Organization, a.Account).ConfigureAwait(true)).States);
        Assert.Null(await _markers!.GetMarkerStateAsync(a.Organization, a.Conversation).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker WHERE organization_id = '{a.Organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Apply_NotifiesIdsOnly_OnMarkerChangedChannel()
    {
        Seeded seed = await this.SeedAsync("notify").ConfigureAwait(true);
        List<string> payloads = [];
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            listener.Notification += (_, e) => payloads.Add(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_omni_marker_changed;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.Equal(1, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), DateTimeOffset.UtcNow).ConfigureAwait(true));
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (payloads.Count == 0)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }
        }

        string payload = Assert.Single(payloads);
        Assert.Equal($"{seed.Organization.Value}:{seed.Conversation}", payload);
        Assert.DoesNotContain(SecretThreadId, payload, StringComparison.Ordinal);
        Assert.DoesNotContain("uid-", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_NoChange_NoNotify()
    {
        Seeded seed = await this.SeedAsync("nonotify").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        List<string> payloads = [];
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            listener.Notification += (_, e) => payloads.Add(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_omni_marker_changed;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.Equal(0, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(false), DateTimeOffset.UtcNow.AddHours(1)).ConfigureAwait(true));
            using NpgsqlCommand ping = new("SELECT 1;", listener);
            _ = await ping.ExecuteScalarAsync().ConfigureAwait(true);
        }

        Assert.Empty(payloads);
    }

    [Fact]
    public async Task Apply_IsIdempotent_SecondRunChangesZeroRows()
    {
        Seeded seed = await this.SeedAsync("idem").ConfigureAwait(true);
        DateTimeOffset readAt = DateTimeOffset.UtcNow;
        Assert.Equal(1, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), readAt).ConfigureAwait(true));

        // The row was just written (updated_at = now()), which is later than the same explicit readAt: the second run is a no-op.
        Assert.Equal(0, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), readAt).ConfigureAwait(true));
        Assert.Equal(1, await this.ApplyAsync(seed, ConversationMarkerChange.Pin(true), DateTimeOffset.UtcNow.AddHours(1)).ConfigureAwait(true));
    }

    // Thread ids sort against the creation order, so the newest conversation is on the first page and the oldest on the last.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task ReadMarkerStates_MoreThanAPage_ReturnsEveryConversationOfTheAccountOnce(int pageSize)
    {
        Seeded seed = await this.SeedAsync("pages").ConfigureAwait(true);
        _ = await this.SeedAsync("elsewhere").ConfigureAwait(true);
        List<Guid> expected = [seed.Conversation];
        foreach (string thread in new[] { "d", "c", "b" })
        {
            expected.Add(await this.AddConversationAsync(seed, seed.Account, thread).ConfigureAwait(true));
        }

        _ = await this.AddConversationAsync(seed, await this.AddAccountAsync(seed).ConfigureAwait(true), "c").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, expected[^1], ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        PostgresConversationMarkerPullStore pulls = new(_runtimeDataSource!, pageSize, pageRead: null);

        ConversationMarkerLocalSnapshot snapshot = await pulls.ReadMarkerStatesAsync(seed.Organization, seed.Account).ConfigureAwait(true);

        Assert.Equal(expected.Order(), snapshot.States.Select(static s => s.ConversationId).Order());
        ConversationMarkerLocalState newest = Assert.Single(snapshot.States, s => s.ConversationId == expected[^1]);
        Assert.True(newest.Pinned);
        Assert.True(newest.PinPending);
    }

    [Fact]
    public async Task ReadMarkerStates_MarkWrittenBetweenPages_WinsOverThePull()
    {
        Seeded seed = await this.SeedAsync("between").ConfigureAwait(true);
        Guid first = await this.AddConversationAsync(seed, seed.Account, "a").ConfigureAwait(true);
        int pages = 0;
        PostgresConversationMarkerPullStore pulls = new(_runtimeDataSource!, 1, async token =>
        {
            // After the first page a member marks the conversation of the second one, and the connector has flushed it.
            if (++pages == 1)
            {
                _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.ManualUnread(true), seed.Member, token).ConfigureAwait(false);
                await this.ExecAsync($"DELETE FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}';").ConfigureAwait(false);
            }
        });

        ConversationMarkerLocalSnapshot snapshot = await pulls.ReadMarkerStatesAsync(seed.Organization, seed.Account).ConfigureAwait(true);

        Assert.Equal([first, seed.Conversation], snapshot.States.Select(static s => s.ConversationId));
        Assert.True(snapshot.States[1].UpdatedAt > snapshot.ReadAt);
        Assert.Equal(0, await this.ApplyAsync(seed, ConversationMarkerChange.ManualUnread(false), snapshot.ReadAt).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadMarkerStates_ConversationsCreatedBetweenPages_NeitherMissNorRepeatOne()
    {
        Seeded seed = await this.SeedAsync("created").ConfigureAwait(true);
        Guid b = await this.AddConversationAsync(seed, seed.Account, "b").ConfigureAwait(true);
        Guid d = await this.AddConversationAsync(seed, seed.Account, "d").ConfigureAwait(true);
        Guid later = Guid.Empty;
        int pages = 0;
        PostgresConversationMarkerPullStore pulls = new(_runtimeDataSource!, 1, async token =>
        {
            if (++pages == 1)
            {
                _ = await this.AddConversationAsync(seed, seed.Account, "a").ConfigureAwait(false);
                later = await this.AddConversationAsync(seed, seed.Account, "c").ConfigureAwait(false);
            }
        });

        ConversationMarkerLocalSnapshot snapshot = await pulls.ReadMarkerStatesAsync(seed.Organization, seed.Account).ConfigureAwait(true);

        // "a" sorts before the page already read and waits for the next pull.
        Assert.Equal([b, later, d, seed.Conversation], snapshot.States.Select(static s => s.ConversationId));
    }

    [Fact]
    public async Task ReadMarkerStates_ConversationErasedBetweenPages_IsReturnedOnce()
    {
        Seeded seed = await this.SeedAsync("erased").ConfigureAwait(true);
        Guid first = await this.AddConversationAsync(seed, seed.Account, "a").ConfigureAwait(true);
        int pages = 0;
        PostgresConversationMarkerPullStore pulls = new(_runtimeDataSource!, 1, async token =>
        {
            // What the erasure does to the thread id; it now sorts after the page already read.
            if (++pages == 1)
            {
                await this.ExecAsync($"UPDATE omni_conversation SET provider_thread_id = 'erased:' || id::text WHERE id = '{first}';").ConfigureAwait(false);
            }
        });

        ConversationMarkerLocalSnapshot snapshot = await pulls.ReadMarkerStatesAsync(seed.Organization, seed.Account).ConfigureAwait(true);

        Assert.Equal([first, seed.Conversation], snapshot.States.Select(static s => s.ConversationId));
        Assert.Equal("a", snapshot.States[0].ProviderThreadId);
    }

    private async Task<Guid> AddAccountAsync(Seeded seed)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, created_by_member_id)
                VALUES ('{seed.Organization.Value}', '{account}', 1, 'Zalo', 'uid-{account:N}', 2, '{seed.Member.Value}');
            """).ConfigureAwait(false);
        return account;
    }

    private async Task<Guid> AddConversationAsync(Seeded seed, Guid account, string threadId)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state)
                SELECT '{seed.Organization.Value}', '{conversation}', '{account}', contact_id, '{threadId}', 1
                FROM omni_conversation WHERE organization_id = '{seed.Organization.Value}' AND id = '{seed.Conversation}';
            """).ConfigureAwait(false);
        return conversation;
    }

    private Task<int> ApplyAsync(Seeded seed, ConversationMarkerChange change, DateTimeOffset readAt)
        => _pulls!.ApplyPulledMarkersAsync(seed.Organization, seed.Account, [new ConversationMarkerPulledChange(seed.Conversation, change)], readAt);

    private async Task<Seeded> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, created_by_member_id)
                VALUES ('{organization.Value}', '{account}', 1, 'Zalo', 'uid-{account:N}', 2, '{member.Value}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{organization.Value}', '{contact}', 'Khách');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state)
                VALUES ('{organization.Value}', '{conversation}', '{account}', '{contact}', '{SecretThreadId}', 1);
            """).ConfigureAwait(false);
        return new Seeded(organization, member, account, conversation);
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
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }

    private sealed record Seeded(OrganizationId Organization, MemberId Member, Guid Account, Guid Conversation);
}
