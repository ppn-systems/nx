// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

[Trait("Category", "Integration")]
public sealed class ConversationMarkerStoreIntegrationTests : IAsyncLifetime
{
    private const string SecretThreadId = "thread-secret-4242";

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresConversationMarkerStore? _markers;
    private PostgresConversationMarkerPushStore? _pushes;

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
        _pushes = new PostgresConversationMarkerPushStore(_runtimeDataSource);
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
    public async Task RecordIntent_TwiceBeforeFlush_KeepsOneRowWithOriginalPreviousAndBumpedVersion()
    {
        Seeded seed = await this.SeedAsync("twice").ConfigureAwait(true);

        // Start from an effective pin: record, then flush it (the push row is gone, the effective value stays).
        Assert.Equal(ConversationMarkerRecordResult.Recorded, await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true));
        await _pushes!.CompleteMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, 1).ConfigureAwait(true);

        Assert.Equal(ConversationMarkerRecordResult.Recorded, await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(false), seed.Member).ConfigureAwait(true));
        Assert.Equal(ConversationMarkerRecordResult.Recorded, await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true));

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT intent_version FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}' AND kind = 1;").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT previous_enabled FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}' AND kind = 1;").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT desired_enabled FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}' AND kind = 1;").ConfigureAwait(true));
        ConversationMarkerState? state = await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true);
        Assert.True(state!.Pinned);
    }

    [Fact]
    public async Task Complete_WithStaleVersion_IsNoOp_NewIntentSurvives()
    {
        Seeded seed = await this.SeedAsync("stale").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        IReadOnlyList<ConversationMarkerPush> claimed = await _pushes!.ClaimDueMarkerPushesAsync(seed.Organization, seed.Account, 20).ConfigureAwait(true);
        ConversationMarkerPush inFlight = Assert.Single(claimed);
        Assert.Equal(1L, inFlight.IntentVersion);
        Assert.Equal(SecretThreadId, inFlight.ProviderThreadId);

        // A newer intent replaces the row while the first one is in flight.
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(false), seed.Member).ConfigureAwait(true);
        await _pushes.CompleteMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, inFlight.IntentVersion).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT intent_version FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND conversation_id = '{seed.Conversation}';").ConfigureAwait(true));

        await _pushes.CompleteMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, 2).ConfigureAwait(true);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Revert_RestoresPreviousValueAndDeletesRow()
    {
        Seeded seed = await this.SeedAsync("revert").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.MuteForever(), seed.Member).ConfigureAwait(true);
        ConversationMarkerState? before = await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true);
        Assert.True(before!.Pinned);
        Assert.Equal(-1L, before.MutedUntilUnixMs);

        await _pushes!.RevertMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Mute, 1, "api_error").ConfigureAwait(true);

        ConversationMarkerState? after = await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true);
        Assert.Null(after!.MutedUntil);
        Assert.True(after.Pinned);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND kind = 2;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND kind = 1;").ConfigureAwait(true));

        // A stale revert (older version) changes nothing.
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(false), seed.Member).ConfigureAwait(true);
        await _pushes.RevertMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, 1, "api_error").ConfigureAwait(true);
        Assert.False((await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!.Pinned);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{seed.Organization.Value}' AND kind = 1;").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(ConversationMarkerKind.Pin)]
    [InlineData(ConversationMarkerKind.Mute)]
    [InlineData(ConversationMarkerKind.ManualUnread)]
    public async Task Revert_AnnouncesTheRestoredRowOnce_IdsOnly(ConversationMarkerKind kind)
    {
        Seeded seed = await this.SeedAsync("announce").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, Change(kind), seed.Member).ConfigureAwait(true);

        IReadOnlyList<string> payloads = await this.MarkerNotificationsAsync(
            () => _pushes!.RevertMarkerPushAsync(seed.Organization, seed.Conversation, kind, 1, "api_error")).ConfigureAwait(true);

        Assert.Equal($"{seed.Organization.Value}:{seed.Conversation}", Assert.Single(payloads));

        // What the relay reads when it is told is the restored value: the notification is delivered at commit.
        ConversationMarkerState state = (await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!;
        Assert.False(state.Pinned);
        Assert.Null(state.MutedUntil);
        Assert.False(state.ManualUnread);
    }

    [Fact]
    public async Task Revert_OfARefusedUnmute_RestoresTheMuteAndAnnouncesIt()
    {
        Seeded seed = await this.SeedAsync("unmute").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.MuteForever(), seed.Member).ConfigureAwait(true);
        await _pushes!.CompleteMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Mute, 1).ConfigureAwait(true);
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Unmute(), seed.Member).ConfigureAwait(true);

        IReadOnlyList<string> payloads = await this.MarkerNotificationsAsync(
            () => _pushes.RevertMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Mute, 1, "api_error")).ConfigureAwait(true);

        _ = Assert.Single(payloads);
        Assert.Equal(-1L, (await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!.MutedUntilUnixMs);
    }

    [Fact]
    public async Task Revert_OfAnOvertakenIntent_ChangesAndAnnouncesNothing()
    {
        Seeded seed = await this.SeedAsync("overtaken").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);

        IReadOnlyList<string> payloads = await this.MarkerNotificationsAsync(
            () => _pushes!.RevertMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, 1, "api_error")).ConfigureAwait(true);

        Assert.Empty(payloads);
        Assert.True((await _markers.GetMarkerStateAsync(seed.Organization, seed.Conversation).ConfigureAwait(true))!.Pinned);
    }

    [Fact]
    public async Task Revert_AsAnotherOrganization_LeavesTheRowUntouchedAndUnannounced()
    {
        Seeded a = await this.SeedAsync("alpha").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("beta").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(a.Organization, a.Conversation, ConversationMarkerChange.Pin(true), a.Member).ConfigureAwait(true);

        IReadOnlyList<string> payloads = await this.MarkerNotificationsAsync(
            () => _pushes!.RevertMarkerPushAsync(b.Organization, a.Conversation, ConversationMarkerKind.Pin, 1, "api_error")).ConfigureAwait(true);

        Assert.Empty(payloads);
        Assert.True((await _markers.GetMarkerStateAsync(a.Organization, a.Conversation).ConfigureAwait(true))!.Pinned);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation_marker_push WHERE organization_id = '{a.Organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Claim_SkipsRowsNotDueAndRowsUnderLease()
    {
        Seeded seed = await this.SeedAsync("claim").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
        _ = await _markers.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.ManualUnread(true), seed.Member).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation_marker_push SET next_attempt_at = now() + interval '1 hour' WHERE organization_id = '{seed.Organization.Value}' AND kind = 3;").ConfigureAwait(true);

        IReadOnlyList<ConversationMarkerPush> first = await _pushes!.ClaimDueMarkerPushesAsync(seed.Organization, seed.Account, 20).ConfigureAwait(true);
        IReadOnlyList<ConversationMarkerPush> second = await _pushes.ClaimDueMarkerPushesAsync(seed.Organization, seed.Account, 20).ConfigureAwait(true);

        ConversationMarkerPush claimed = Assert.Single(first);
        Assert.Equal(ConversationMarkerKind.Pin, claimed.Kind);
        Assert.Equal("uid-" + seed.Account.ToString("N"), claimed.OwnerProviderUid);
        Assert.Equal(ChannelConversationKind.Direct, claimed.ConversationKind);
        Assert.Empty(second);

        // Released rows are due again at the given time; a release moves next_attempt_at without consuming an attempt.
        await _pushes.ReleaseMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, claimed.IntentVersion, DateTimeOffset.UtcNow.AddMinutes(-1)).ConfigureAwait(true);
        Assert.Equal(0, (await _pushes.ClaimDueMarkerPushesAsync(seed.Organization, seed.Account, 20).ConfigureAwait(true))[0].Attempts);
        await _pushes.FailMarkerPushAsync(seed.Organization, seed.Conversation, ConversationMarkerKind.Pin, claimed.IntentVersion, "api_error", DateTimeOffset.UtcNow.AddMinutes(-1)).ConfigureAwait(true);
        Assert.Equal(1, Assert.Single(await _pushes.ClaimDueMarkerPushesAsync(seed.Organization, seed.Account, 20).ConfigureAwait(true)).Attempts);
    }

    [Fact]
    public async Task Claim_OtherOrganization_ReturnsNothing()
    {
        Seeded a = await this.SeedAsync("alpha").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("beta").ConfigureAwait(true);
        _ = await _markers!.RecordMarkerIntentAsync(a.Organization, a.Conversation, ConversationMarkerChange.Pin(true), a.Member).ConfigureAwait(true);

        Assert.Empty(await _pushes!.ClaimDueMarkerPushesAsync(b.Organization, a.Account, 20).ConfigureAwait(true));
        Assert.Equal(ConversationMarkerRecordResult.ConversationNotFound, await _markers.RecordMarkerIntentAsync(b.Organization, a.Conversation, ConversationMarkerChange.Pin(true), b.Member).ConfigureAwait(true));
        Assert.Null(await _markers.GetMarkerStateAsync(b.Organization, a.Conversation).ConfigureAwait(true));
        _ = Assert.Single(await _pushes.ClaimDueMarkerPushesAsync(a.Organization, a.Account, 20).ConfigureAwait(true));
    }

    [Fact]
    public async Task Notify_PayloadContainsOnlyThreeUuids()
    {
        Seeded seed = await this.SeedAsync("notify").ConfigureAwait(true);
        string? payload = null;
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            listener.Notification += (_, e) => payload = e.Payload;
            using (NpgsqlCommand listen = new("LISTEN nx_omni_marker;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            _ = await _markers!.RecordMarkerIntentAsync(seed.Organization, seed.Conversation, ConversationMarkerChange.Pin(true), seed.Member).ConfigureAwait(true);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (payload is null)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }
        }

        string[] parts = payload.Split(':');
        Assert.Equal(3, parts.Length);
        Assert.Equal(seed.Organization.Value, Guid.Parse(parts[0]));
        Assert.Equal(seed.Conversation, Guid.Parse(parts[1]));
        Assert.Equal(seed.Account, Guid.Parse(parts[2]));
        Assert.DoesNotContain(SecretThreadId, payload, StringComparison.Ordinal);
        Assert.DoesNotContain("uid-", payload, StringComparison.Ordinal);
    }

    private static ConversationMarkerChange Change(ConversationMarkerKind kind)
        => kind switch
        {
            ConversationMarkerKind.Pin => ConversationMarkerChange.Pin(true),
            ConversationMarkerKind.Mute => ConversationMarkerChange.MuteForever(),
            ConversationMarkerKind.ManualUnread => ConversationMarkerChange.ManualUnread(true),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    // Everything the action sends on the channel the relay listens to. A marker sent after the action ends the wait: notifications
    // arrive in commit order, so all of the action's are in by then.
    private async Task<IReadOnlyList<string>> MarkerNotificationsAsync(Func<Task> action)
    {
        const string end = "end";
        List<string> payloads = [];
        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (listener.ConfigureAwait(false))
        {
            listener.Notification += (_, e) => payloads.Add(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_omni_marker_changed;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await action().ConfigureAwait(false);
            await this.ExecAsync($"SELECT pg_notify('nx_omni_marker_changed', '{end}');").ConfigureAwait(false);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            while (!payloads.Contains(end))
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
        }

        _ = payloads.Remove(end);
        return payloads;
    }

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
