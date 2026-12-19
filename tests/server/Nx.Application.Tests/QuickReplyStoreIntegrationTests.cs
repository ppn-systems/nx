// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class QuickReplyStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresQuickReplyStore? _replies;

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
        _replies = new PostgresQuickReplyStore(_runtimeDataSource);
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
    public async Task QuickReply_CrudRoundTrip_NormalizesNothingAndStoresAttachments()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("qr").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid attachment = Guid.CreateVersion7();

        QuickReplyUpsertResult created = await _replies!.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "chao", null) with { AttachmentObjectIds = [attachment], SendImmediately = true }, by, 500, 200, At(0)).ConfigureAwait(true);
        Assert.Equal(QuickReplyWriteStatus.Ok, created.Status);
        QuickReplyRecord stored = created.QuickReply!;
        Assert.Equal([attachment], stored.AttachmentObjectIds);
        Assert.True(stored.SendImmediately);
        Assert.Null(stored.OwnerMemberId);

        QuickReplyUpsertResult updated = await _replies.UpsertAsync(organization, stored with { Title = "Chào lại", Body = "Hello {{contact.name}}", AttachmentObjectIds = [] }, by, 500, 200, At(1)).ConfigureAwait(true);
        Assert.Equal("Chào lại", updated.QuickReply!.Title);
        Assert.Empty(updated.QuickReply.AttachmentObjectIds);
        Assert.Equal(stored.Id, updated.QuickReply.Id);
        Assert.Equal(QuickReplyWriteStatus.NotFound, (await _replies.UpsertAsync(organization, stored with { Id = Guid.CreateVersion7() }, by, 500, 200, At(1)).ConfigureAwait(true)).Status);

        Assert.True(await _replies.DeleteAsync(organization, stored.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteAsync(organization, stored.Id).ConfigureAwait(true));
        Assert.Null(await _replies.GetAsync(organization, stored.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task PersonalReplies_AreOnlyListedToTheirOwner_AndShortcutsAreUniquePerScope()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("personal").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();

        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies!.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "hi", null), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Conflict, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "hi", null), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "hi", alice.Value), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Conflict, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "hi", alice.Value), alice, 500, 200, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "hi", bob.Value), bob, 500, 200, At(0)).ConfigureAwait(true)).Status);

        IReadOnlyList<QuickReplyRecord> forAlice = await _replies.ListVisibleAsync(organization, alice).ConfigureAwait(true);
        Assert.Equal(2, forAlice.Count);
        Assert.Contains(forAlice, r => r.Scope == QuickReplyScope.Organization);
        Assert.Contains(forAlice, r => r.OwnerMemberId == alice.Value);
        Assert.DoesNotContain(forAlice, r => r.OwnerMemberId == bob.Value);
        Assert.Equal(2, (await _replies.ListVisibleAsync(organization, bob).ConfigureAwait(true)).Count);
        _ = Assert.Single(await _replies.ListVisibleAsync(organization, MemberId.NewVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Limits_AreEnforcedPerScopeAndOwner()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("limits").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();

        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies!.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "a", alice.Value), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.LimitReached, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "b", alice.Value), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Personal, "a", bob.Value), bob, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.Ok, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "o1", null), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
        Assert.Equal(QuickReplyWriteStatus.LimitReached, (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "o2", null), alice, 1, 1, At(0)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DeletingATopic_NullsTopicIdOnItsReplies_AndKeepsTheReplies()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("topics").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();

        QuickReplyTopicRecord topic = await _replies!.UpsertTopicAsync(organization, new QuickReplyTopicRecord { Id = Guid.Empty, Name = "Chào hỏi", ColorArgb = 0xFF112233, SortOrder = 2 }, At(0)).ConfigureAwait(true);
        QuickReplyTopicRecord renamed = await _replies.UpsertTopicAsync(organization, topic with { Name = "Chào", SortOrder = 1 }, At(1)).ConfigureAwait(true);
        Assert.Equal(topic.Id, renamed.Id);
        Assert.Equal("Chào", Assert.Single(await _replies.ListTopicsAsync(organization).ConfigureAwait(true)).Name);

        QuickReplyRecord reply = (await _replies.UpsertAsync(organization, Reply(QuickReplyScope.Organization, "x", null) with { TopicId = topic.Id }, by, 500, 200, At(2)).ConfigureAwait(true)).QuickReply!;
        Assert.Equal(topic.Id, reply.TopicId);

        Assert.True(await _replies.DeleteTopicAsync(organization, topic.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteTopicAsync(organization, topic.Id).ConfigureAwait(true));
        QuickReplyRecord after = (await _replies.GetAsync(organization, reply.Id).ConfigureAwait(true))!;
        Assert.Null(after.TopicId);
        Assert.Empty(await _replies.ListTopicsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Organizations_CannotSeeOrTouchEachOthersQuickReplies()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("qr-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("qr-b").ConfigureAwait(true);
        MemberId owner = MemberId.NewVersion7();
        QuickReplyRecord reply = (await _replies!.UpsertAsync(organizationA, Reply(QuickReplyScope.Personal, "mine", owner.Value), owner, 500, 200, At(0)).ConfigureAwait(true)).QuickReply!;
        QuickReplyTopicRecord topic = await _replies.UpsertTopicAsync(organizationA, new QuickReplyTopicRecord { Id = Guid.Empty, Name = "T", ColorArgb = 0, SortOrder = 0 }, At(0)).ConfigureAwait(true);

        Assert.Empty(await _replies.ListVisibleAsync(organizationB, owner).ConfigureAwait(true));
        Assert.Empty(await _replies.ListTopicsAsync(organizationB).ConfigureAwait(true));
        Assert.Null(await _replies.GetAsync(organizationB, reply.Id).ConfigureAwait(true));
        Assert.Null(await _replies.GetTopicAsync(organizationB, topic.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteAsync(organizationB, reply.Id).ConfigureAwait(true));
        Assert.False(await _replies.DeleteTopicAsync(organizationB, topic.Id).ConfigureAwait(true));
        Assert.Equal(QuickReplyWriteStatus.NotFound, (await _replies.UpsertAsync(organizationB, reply with { Title = "x" }, owner, 500, 200, At(1)).ConfigureAwait(true)).Status);
        Assert.NotNull(await _replies.GetAsync(organizationA, reply.Id).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_quick_reply WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));
    }

    private static QuickReplyRecord Reply(QuickReplyScope scope, string shortcut, Guid? owner)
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

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return organization;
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

}
