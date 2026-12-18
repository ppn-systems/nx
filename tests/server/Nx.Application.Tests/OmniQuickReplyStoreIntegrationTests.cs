// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class OmniQuickReplyStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmniQuickReplyStore? _replies;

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
            MaxPoolSize = 100,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _replies = new PostgresOmniQuickReplyStore(_runtimeDataSource);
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
    public async Task Migration0006_AppliesTwice_Idempotent_WithForcedRls()
        => await this.Apply0006TwiceAndAssertForcedRlsAsync("omni_quick_reply_topic", "omni_quick_reply").ConfigureAwait(true);

    [Fact]
    public async Task QuickReply_CrudRoundTrip_NormalizesNothingAndStoresAttachments()
    {
        OrganizationId org = await this.SeedOrgAsync("qr").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid attachment = Guid.CreateVersion7();

        OmniQuickReplyUpsertResult created = await _replies!.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "chao", null) with { AttachmentObjectIds = [attachment], SendImmediately = true }, by, 500, 200, At(0)).ConfigureAwait(true);
        Assert.Equal(OmniQuickReplyWriteStatus.Ok, created.Status);
        OmniQuickReplyRecord stored = created.QuickReply!;
        Assert.Equal([attachment], stored.AttachmentObjectIds);
        Assert.True(stored.SendImmediately);
        Assert.Null(stored.OwnerMemberId);

        OmniQuickReplyUpsertResult updated = await _replies.UpsertAsync(org, stored with { Title = "Chào lại", Body = "Hello {{contact.name}}", AttachmentObjectIds = [] }, by, 500, 200, At(1)).ConfigureAwait(true);
        Assert.Equal("Chào lại", updated.QuickReply!.Title);
        Assert.Empty(updated.QuickReply.AttachmentObjectIds);
        Assert.Equal(stored.Id, updated.QuickReply.Id);
        Assert.Equal(OmniQuickReplyWriteStatus.NotFound, (await _replies.UpsertAsync(org, stored with { Id = Guid.CreateVersion7() }, by, 500, 200, At(1)).ConfigureAwait(true)).Status);

        Assert.True(await _replies.DeleteAsync(org, stored.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteAsync(org, stored.Id).ConfigureAwait(true));
        Assert.Null(await _replies.GetAsync(org, stored.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task PersonalReplies_AreOnlyListedToTheirOwner_AndShortcutsAreUniquePerScope()
    {
        OrganizationId org = await this.SeedOrgAsync("personal").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();

        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies!.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "hi", null), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Conflict, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "hi", null), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "hi", alice.Value), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Conflict, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "hi", alice.Value), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "hi", bob.Value), bob, 500, 200, At(0)).ConfigureAwait(true)).Status);

        IReadOnlyList<OmniQuickReplyRecord> forAlice = await _replies.ListVisibleAsync(org, alice).ConfigureAwait(true);
        Assert.Equal(2, forAlice.Count);
        Assert.Contains(forAlice, r => r.Scope == OmniQuickReplyScopeKind.Organization);
        Assert.Contains(forAlice, r => r.OwnerMemberId == alice.Value);
        Assert.DoesNotContain(forAlice, r => r.OwnerMemberId == bob.Value);
        Assert.Equal(2, (await _replies.ListVisibleAsync(org, bob).ConfigureAwait(true)).Count);
        _ = Assert.Single(await _replies.ListVisibleAsync(org, MemberId.NewVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Limits_AreEnforcedPerScopeAndOwner()
    {
        OrganizationId org = await this.SeedOrgAsync("limits").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();

        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies!.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "a", alice.Value), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.LimitReached, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "b", alice.Value), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Personal, "a", bob.Value), bob, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "o1", null), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniQuickReplyWriteStatus.LimitReached, (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "o2", null), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DeletingATopic_NullsTopicIdOnItsReplies_AndKeepsTheReplies()
    {
        OrganizationId org = await this.SeedOrgAsync("topics").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();

        OmniQuickReplyTopicRecord topic = await _replies!.UpsertTopicAsync(org, new OmniQuickReplyTopicRecord { Id = Guid.Empty, Name = "Chào hỏi", ColorArgb = 0xFF112233, SortOrder = 2 }, At(0)).ConfigureAwait(true);
        OmniQuickReplyTopicRecord renamed = await _replies.UpsertTopicAsync(org, topic with { Name = "Chào", SortOrder = 1 }, At(1)).ConfigureAwait(true);
        Assert.Equal(topic.Id, renamed.Id);
        Assert.Equal("Chào", Assert.Single(await _replies.ListTopicsAsync(org).ConfigureAwait(true)).Name);

        OmniQuickReplyRecord reply = (await _replies.UpsertAsync(org, Reply(OmniQuickReplyScopeKind.Organization, "x", null) with { TopicId = topic.Id }, by, 500, 200, At(2)).ConfigureAwait(true)).QuickReply!;
        Assert.Equal(topic.Id, reply.TopicId);

        Assert.True(await _replies.DeleteTopicAsync(org, topic.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteTopicAsync(org, topic.Id).ConfigureAwait(true));
        OmniQuickReplyRecord after = (await _replies.GetAsync(org, reply.Id).ConfigureAwait(true))!;
        Assert.Null(after.TopicId);
        Assert.Empty(await _replies.ListTopicsAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task Organizations_CannotSeeOrTouchEachOthersQuickReplies()
    {
        OrganizationId orgA = await this.SeedOrgAsync("qr-a").ConfigureAwait(true);
        OrganizationId orgB = await this.SeedOrgAsync("qr-b").ConfigureAwait(true);
        MemberId owner = MemberId.NewVersion7();
        OmniQuickReplyRecord reply = (await _replies!.UpsertAsync(orgA, Reply(OmniQuickReplyScopeKind.Personal, "mine", owner.Value), owner, 500, 200, At(0)).ConfigureAwait(true)).QuickReply!;
        OmniQuickReplyTopicRecord topic = await _replies.UpsertTopicAsync(orgA, new OmniQuickReplyTopicRecord { Id = Guid.Empty, Name = "T", ColorArgb = 0, SortOrder = 0 }, At(0)).ConfigureAwait(true);

        Assert.Empty(await _replies.ListVisibleAsync(orgB, owner).ConfigureAwait(true));
        Assert.Empty(await _replies.ListTopicsAsync(orgB).ConfigureAwait(true));
        Assert.Null(await _replies.GetAsync(orgB, reply.Id).ConfigureAwait(true));
        Assert.Null(await _replies.GetTopicAsync(orgB, topic.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteAsync(orgB, reply.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteTopicAsync(orgB, topic.Id).ConfigureAwait(true));
        Assert.Equal(OmniQuickReplyWriteStatus.NotFound, (await _replies.UpsertAsync(orgB, reply with { Title = "x" }, owner, 500, 200, At(1)).ConfigureAwait(true)).Status);
        Assert.NotNull(await _replies.GetAsync(orgA, reply.Id).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_quick_reply WHERE organization_id = '{orgA.Value}';").ConfigureAwait(true));
    }

    private static OmniQuickReplyRecord Reply(OmniQuickReplyScopeKind scope, string shortcut, Guid? owner)
        => new()
        {
            Id = Guid.Empty,
            Scope = scope,
            OwnerMemberId = owner,
            Shortcut = shortcut,
            Title = "Chào khách",
            Body = "Xin chào {{contact.name}}",
        };

    private static DateTimeOffset At(int minutes) => new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero).AddMinutes(minutes);

    private static string ReadMigration0006()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0006_omnichannel_tags_quick_replies.sql")
            ?? throw new InvalidOperationException("Missing 0006 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private async Task<OrganizationId> SeedOrgAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);
        return org;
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

    private async Task Apply0006TwiceAndAssertForcedRlsAsync(params string[] tables)
    {
        string sql = ReadMigration0006();
        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(false);
        }

        foreach (string table in tables)
        {
            Assert.True(await this.ScalarAsync<bool>($"SELECT relforcerowsecurity FROM pg_class WHERE relname = '{table}';").ConfigureAwait(false), table);
        }
    }
}
