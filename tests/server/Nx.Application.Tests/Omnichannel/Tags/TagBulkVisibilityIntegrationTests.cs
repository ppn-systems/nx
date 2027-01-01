// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Tags;

/// <summary>
/// PostgreSQL tests for the real <see cref="TagService"/> over the real tag, conversation and inbox query stores: bulk and
/// single tag writes keep their all-or-nothing visibility outcome now that visibility is one set-based statement.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TagBulkVisibilityIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresTagStore? _tags;
    private PostgresRoutingSettingsStore? _routing;
    private TagService? _service;
    private int _seq;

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
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _tags = new PostgresTagStore(_runtimeDataSource);
        _routing = new PostgresRoutingSettingsStore(_runtimeDataSource);
        _service = new TagService(
            _tags,
            new PostgresInboxQueryStore(_runtimeDataSource),
            _identity,
            _realtime,
            _realtime,
            _time,
            NullLogger<TagService>.Instance);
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
    public async Task BulkTag_ModesAndMembers_AgreeWithVisibilityPolicy_AllOrNothing()
    {
        Tenant t = await this.SeedTenantAsync("matrix", 3).ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(t, "VIP").ConfigureAwait(true);
        Guid[] all = [.. t.Rows.Select(static r => r.Id)];

        List<Guid[]> subsets = [.. all.Select(static id => new[] { id })];
        for (int i = 0; i < all.Length; i++)
        {
            for (int j = i + 1; j < all.Length; j++)
            {
                subsets.Add([all[i], all[j]]);
            }
        }

        subsets.Add(all);

        foreach (MemberId member in new[] { t.Members[0], t.Members[1] })
        {
            foreach (Guid[] subset in subsets)
            {
                bool expected = subset.All(id => FindRow(t, id) is { } r && VisibilityPolicy.CanSee(r.Mode, false, r.Assignees, member.Value));

                BulkTagOutcome outcome = await _service!.BulkTagAsync(Agent(t.Organization, member), subset, [tag], []).ConfigureAwait(true);

                if (expected)
                {
                    Assert.Equal(OpStatus.Ok, outcome.Status);
                    Assert.Equal(subset.Length, outcome.Updated);
                    BulkTagOutcome reset = await _service.BulkTagAsync(Admin(t), subset, [], [tag]).ConfigureAwait(true);
                    Assert.Equal(OpStatus.Ok, reset.Status);
                }
                else
                {
                    Assert.Equal(OpStatus.NotFound, outcome.Status);
                    Assert.Equal(0, outcome.Updated);
                }

                Assert.Empty(await _tags!.GetConversationTagIdsAsync(t.Organization, all).ConfigureAwait(true));
            }
        }

        BulkTagOutcome assigner = await _service!.BulkTagAsync(Admin(t), all, [tag], []).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, assigner.Status);
        Assert.Equal(all.Length, assigner.Updated);
    }

    [Fact]
    public async Task BulkTag_UnknownAndOtherOrganizationIds_AreNotFound_AndNothingIsWritten()
    {
        Tenant a = await this.SeedTenantAsync("iso-a", 3).ConfigureAwait(true);
        Tenant b = await this.SeedTenantAsync("iso-b", 3).ConfigureAwait(true);
        Guid tagA = await this.CreateTagAsync(a, "VIP").ConfigureAwait(true);
        Guid tagB = await this.CreateTagAsync(b, "VIP").ConfigureAwait(true);
        Guid[] idsA = [.. a.Rows.Select(static r => r.Id)];
        Guid[] idsB = [.. b.Rows.Select(static r => r.Id)];
        Guid visibleA = a.Rows.First(static r => r.Mode == VisibilityMode.All).Id;
        long before = await this.FingerprintAsync(a.Organization).ConfigureAwait(true);

        foreach (RequestContext caller in new[] { Admin(a), Agent(a.Organization, a.Members[0]) })
        {
            Assert.Equal(OpStatus.NotFound, (await _service!.BulkTagAsync(caller, [visibleA, Guid.CreateVersion7()], [tagA], []).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.NotFound, (await _service.BulkTagAsync(caller, [visibleA, idsB[0]], [tagA], []).ConfigureAwait(true)).Status);
        }

        foreach (RequestContext caller in new[] { Admin(b), Agent(b.Organization, b.Members[0]) })
        {
            BulkTagOutcome outcome = await _service!.BulkTagAsync(caller, idsA, [tagB], []).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, outcome.Status);
            Assert.Equal(0, outcome.Updated);
        }

        Assert.Empty(await _tags!.GetConversationTagIdsAsync(a.Organization, idsA).ConfigureAwait(true));
        Assert.Empty(await _tags.GetConversationTagIdsAsync(b.Organization, idsB).ConfigureAwait(true));
        Assert.Equal(before, await this.FingerprintAsync(a.Organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task BulkTag_HiddenConversationWithArchivedTag_IsNotFound_NotInvalid()
    {
        Tenant t = await this.SeedTenantAsync("precedence", 3).ConfigureAwait(true);
        Guid archived = await this.CreateTagAsync(t, "Old").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _service!.SetArchivedAsync(Admin(t), archived, true).ConfigureAwait(true));
        Guid hidden = t.Rows.First(r => r.Mode == VisibilityMode.AssignedOnly && r.Assignees.Length == 1 && r.Assignees[0] == t.Members[1].Value).Id;
        Guid visible = t.Rows.First(r => r.Mode == VisibilityMode.All).Id;
        RequestContext agent = Agent(t.Organization, t.Members[0]);

        Assert.Equal(OpStatus.NotFound, (await _service.BulkTagAsync(agent, [hidden], [archived], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.BulkTagAsync(agent, [visible], [archived], []).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SetConversationTags_HiddenConversation_IsNotFound_OnRealStores()
    {
        Tenant t = await this.SeedTenantAsync("single", 3).ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(t, "VIP").ConfigureAwait(true);
        Guid hidden = t.Rows.First(r => r.Mode == VisibilityMode.AssignedOnly && r.Assignees.Length == 1 && r.Assignees[0] == t.Members[1].Value).Id;
        Guid visible = t.Rows.First(r => r.Mode == VisibilityMode.All).Id;
        RequestContext agent = Agent(t.Organization, t.Members[0]);

        Assert.Equal(OpStatus.NotFound, await _service!.SetConversationTagsAsync(agent, hidden, [tag]).ConfigureAwait(true));
        Assert.Empty(await _tags!.GetConversationTagIdsAsync(t.Organization, [hidden]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.SetConversationTagsAsync(agent, visible, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.SetConversationTagsAsync(Admin(t), hidden, [tag]).ConfigureAwait(true));
    }

    private static Row? FindRow(Tenant t, Guid id) => t.Rows.FirstOrDefault(r => r.Id == id);

    private static RequestContext Admin(Tenant t)
        => Ctx(t.Organization, t.Admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext Agent(OrganizationId organization, MemberId member)
        => Ctx(organization, member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private static RequestContext Ctx(OrganizationId organization, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private async Task<Guid> CreateTagAsync(Tenant t, string name)
    {
        TagUpsertOutcome outcome = await _service!.UpsertAsync(Admin(t), Guid.Empty, name, 0xFF00FF00).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return outcome.TagId;
    }

    /// <summary>Seeds an organization with an admin, <paramref name="agents"/> agents and, per mode, conversations unassigned / m1 / m2.</summary>
    private async Task<Tenant> SeedTenantAsync(string slug, int agents)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        MemberId admin = MemberId.NewVersion7();
        await this.SeedMemberAsync(organization, admin).ConfigureAwait(false);
        List<MemberId> members = [];
        for (int i = 0; i < agents; i++)
        {
            MemberId member = MemberId.NewVersion7();
            await this.SeedMemberAsync(organization, member).ConfigureAwait(false);
            members.Add(member);
        }

        MemberId m1 = members[0];
        MemberId m2 = members[1];
        List<Row> rows = [];
        foreach (VisibilityMode mode in new[] { VisibilityMode.AssignedOnly, VisibilityMode.All })
        {
            ChannelAccountRecord account = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Zalo " + mode,
                State = ChannelAccountState.Active,
                CreatedByMemberId = admin,
            }).ConfigureAwait(false);
            _ = await _routing!.SaveSettingsAsync(organization, new RoutingSettings { ChannelAccountId = account.Id, Visibility = mode }, [], false, admin).ConfigureAwait(false);

            foreach (Guid[] assigned in new Guid[][] { [], [m1.Value], [m2.Value] })
            {
                int n = ++_seq;
                ApplyInboundResult result = await _stores.InboundMessages.ApplyInboundMessageAsync(
                    organization,
                    new InboundMessageInput
                    {
                        ChannelAccountId = account.Id,
                        ProviderThreadId = "t" + n,
                        ProviderUserId = "u" + n,
                        DisplayName = "Khách " + n,
                        ProviderMessageId = "m" + n,
                        Body = "xin chào",
                        SentAt = _time.GetUtcNow().AddMinutes(n),
                    }).ConfigureAwait(false);
                if (assigned.Length > 0)
                {
                    Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organization, result.ConversationId, assigned, MemberId.NewVersion7()).ConfigureAwait(false));
                }

                rows.Add(new Row(result.ConversationId, mode, assigned));
            }
        }

        return new Tenant(organization, admin, members, rows);
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    /// <summary>Row-level fingerprint of the organization's conversation, tag and routing-settings rows.</summary>
    private async Task<long> FingerprintAsync(OrganizationId organization)
        => await this.ScalarAsync<long>(
            $"""
            SELECT (SELECT count(*) FROM omni_conversation_tag WHERE organization_id = '{organization.Value}')
                 + (SELECT count(*) FROM omni_tag WHERE organization_id = '{organization.Value}') * 1000
                 + (SELECT count(*) FROM omni_routing_settings WHERE organization_id = '{organization.Value}') * 1000000
            """).ConfigureAwait(false);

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
            return (T)Convert.ChangeType(value!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private sealed record Row(Guid Id, VisibilityMode Mode, Guid[] Assignees);

    private sealed record Tenant(OrganizationId Organization, MemberId Admin, List<MemberId> Members, List<Row> Rows);
}
