// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The filtered inbox through the running host: its packets, every filter of a request and who sees what.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class InboxFilterHostIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string Slug = "inbox-filter-host";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-inbox-host-" + Guid.NewGuid().ToString("N"));
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task TheFilteredList_AndItsCounts_HoldWhatTheCallerAskedForAndMaySee()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(3));
        ushort port = FreeTcpPort();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            Uri uri = new($"ws://127.0.0.1:{port}/ws/");
            SocketSession admin = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            SocketSession agent = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (admin.ConfigureAwait(true))
            await using (agent.ConfigureAwait(true))
            {
                (MemberId adminId, List<Guid> ids) = await this.SeedAsync().ConfigureAwait(true);
                await SignInAsync(admin, "admin@care.vn").ConfigureAwait(true);
                await SignInAsync(agent, "agent@care.vn").ConfigureAwait(true);
                (Guid one, Guid two, Guid three, Guid four) = (ids[0], ids[1], ids[2], ids[3]);
                // Newest first is one, two, three, four; four has waited the longest.
                for (int i = 0; i < ids.Count; i++)
                {
                    await this.ExecAsync($"UPDATE omni_conversation SET last_message_at = timestamptz '2026-12-20' - interval '{i} days', waiting_since = timestamptz '2026-12-01' - interval '{i} days' WHERE id = '{ids[i]}'").ConfigureAwait(true);
                }

                static async Task<Guid[]> Ids(SocketSession session, InboxListQuery query)
                {
                    InboxListOutcome page = await session.Conversations.ListInboxAsync(query, null).ConfigureAwait(false);
                    Assert.Equal(OpStatus.Ok, page.Status);
                    return [.. page.Conversations.Select(static c => c.ConversationId)];
                }

                Assert.Equal([one, two, three, four], await Ids(admin, new()).ConfigureAwait(true));
                Assert.Equal([four, three, two, one], await Ids(admin, new() { NotAnswered = true }).ConfigureAwait(true));

                InboxListOutcome first = await admin.Conversations.ListInboxAsync(new InboxListQuery { Limit = 3 }, null).ConfigureAwait(true);
                InboxListOutcome rest = await admin.Conversations.ListInboxAsync(new InboxListQuery { Limit = 3 }, first.Next).ConfigureAwait(true);
                Assert.Equal((3, four, default(InboxPageKey)), (first.Conversations.Count, Assert.Single(rest.Conversations).ConversationId, rest.Next));
                Assert.Equal("Khách một", first.Conversations[0].ContactDisplayName);

                // Each field of the request does its filtering.
                Assert.Equal(OpStatus.Ok, await admin.Conversations.MarkConversationReadAsync(one, 1).ConfigureAwait(true));
                Assert.Equal([two, three, four], await Ids(admin, new() { Unread = true }).ConfigureAwait(true));
                await this.ExecAsync($"UPDATE omni_contact SET phone = '0900000000' WHERE id = '{await this.ContactOfAsync(two).ConfigureAwait(true)}'").ConfigureAwait(true);
                Assert.Equal([two], await Ids(admin, new() { Phone = InboxPhoneFilter.WithPhone }).ConfigureAwait(true));
                await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY(SELECT id FROM member WHERE email_normalized = 'agent@care.vn') WHERE id = '{three}'").ConfigureAwait(true);
                Guid agentId = await this.ScalarAsync("SELECT id FROM member WHERE email_normalized = 'agent@care.vn'").ConfigureAwait(true);
                Assert.Equal([three], await Ids(admin, new() { AssigneeMemberId = agentId }).ConfigureAwait(true));
                Assert.Equal([one, two, four], await Ids(admin, new() { Unassigned = true }).ConfigureAwait(true));
                Guid tag = Guid.CreateVersion7();
                await this.ExecAsync($"INSERT INTO omni_tag (organization_id, id, name) SELECT organization_id, '{tag}', 'vip' FROM omni_conversation WHERE id = '{four}'").ConfigureAwait(true);
                await this.ExecAsync($"INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id) SELECT organization_id, id, '{tag}' FROM omni_conversation WHERE id = '{four}'").ConfigureAwait(true);
                Assert.Equal([four], await Ids(admin, new() { TagIds = [tag] }).ConfigureAwait(true));
                Guid account = await this.ScalarAsync($"SELECT channel_account_id FROM omni_conversation WHERE id = '{one}'").ConfigureAwait(true);
                Assert.Equal(4, (await Ids(admin, new() { ChannelAccountIds = [account] }).ConfigureAwait(true)).Length);
                Assert.Empty(await Ids(admin, new() { ChannelAccountIds = [Guid.CreateVersion7()] }).ConfigureAwait(true));
                long secondAt = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
                Assert.Equal([one, two], await Ids(admin, new() { LastMessageFromUnixMs = secondAt }).ConfigureAwait(true));
                Assert.Equal([two, three, four], await Ids(admin, new() { LastMessageToUnixMs = secondAt }).ConfigureAwait(true));
                DealWriteOutcome deal = await admin.Deals.OpenDealAsync(await this.ContactOfAsync(three).ConfigureAwait(true), three).ConfigureAwait(true);
                Assert.Equal([three], await Ids(admin, new() { StageId = deal.Deal!.StageId }).ConfigureAwait(true));
                Assert.Empty(await Ids(admin, new() { StageId = Guid.CreateVersion7() }).ConfigureAwait(true));

                Assert.Equal(new InboxCountsOutcome(OpStatus.Ok, 4, 3, 3), await admin.Conversations.GetInboxCountsAsync([]).ConfigureAwait(true));
                Assert.Equal(new InboxCountsOutcome(OpStatus.Ok, 0, 0, 0), await admin.Conversations.GetInboxCountsAsync([Guid.CreateVersion7()]).ConfigureAwait(true));

                // Under "assigned only" the agent reads their own conversation, whatever is asked for.
                Assert.Equal([three], await Ids(agent, new()).ConfigureAwait(true));
                Assert.Empty(await Ids(agent, new() { Unassigned = true }).ConfigureAwait(true));
                Assert.Empty(await Ids(agent, new() { AssigneeMemberId = adminId.Value }).ConfigureAwait(true));
                Assert.Equal(new InboxCountsOutcome(OpStatus.Ok, 1, 1, 0), await agent.Conversations.GetInboxCountsAsync([]).ConfigureAwait(true));

                InboxListOutcome invalid = await admin.Conversations.ListInboxAsync(new InboxListQuery { Unassigned = true, AssigneeMemberId = agentId }, null).ConfigureAwait(true);
                Assert.Equal((OpStatus.Invalid, 0), (invalid.Status, invalid.Conversations.Count));
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }
        }
    }

    private static async Task SignInAsync(SocketSession session, string email)
    {
        SignInWithPasswordOutcome signIn = await session.DeviceSessions
            .SignInWithPasswordAsync(Slug, email, Password, Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
    }

    private async Task<(MemberId Admin, List<Guid> Conversations)> SeedAsync()
    {
        PostgresIdentityStores store = new(_dataSource!);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId organization = OrganizationId.NewVersion7();
        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = Slug,
            Name = "School",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        MemberId admin = await SeedMemberAsync(store, organization, roles, "admin@care.vn", OrganizationRole.Admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(false);
        _ = await SeedMemberAsync(store, organization, roles, "agent@care.vn", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug).ConfigureAwait(false);

        Guid account = Guid.CreateVersion7();
        _ = await new PostgresChannelAccountStore(_dataSource!).UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = admin,
        }).ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{organization.Value}', '{account}', 3)").ConfigureAwait(false);
        PostgresInboundMessageStore inbound = new(_dataSource!);
        List<Guid> conversations = [];
        foreach ((string peer, string name) in new[] { ("peer-1", "Khách một"), ("peer-2", "Khách hai"), ("peer-3", "Khách ba"), ("peer-4", "Khách bốn") })
        {
            ApplyInboundResult received = await inbound.ApplyInboundMessageAsync(organization, new InboundMessageInput
            {
                ChannelAccountId = account,
                ProviderThreadId = peer,
                ProviderUserId = peer,
                DisplayName = name,
                ProviderMessageId = peer,
                Body = "xin chào",
                SentAt = now.AddHours(-2),
            }).ConfigureAwait(false);
            conversations.Add(received.ConversationId);
        }

        return (admin, conversations);
    }

    private static async Task<MemberId> SeedMemberAsync(
        PostgresIdentityStores store,
        OrganizationId organization,
        IReadOnlyList<OrganizationRoleDefinition> roles,
        string email,
        OrganizationRole summary,
        string slug)
    {
        MemberId member = MemberId.NewVersion7();
        RoleId assigned = default;
        foreach (OrganizationRoleDefinition role in roles)
        {
            if (string.Equals(role.Slug, slug, StringComparison.Ordinal))
            {
                assigned = role.Id;
            }
        }

        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = email,
                Role = summary,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                CreatedAt = DateTimeOffset.UtcNow,
            },
            [new MemberRoleAssignment(assigned, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = DateTimeOffset.UtcNow,
            }).ConfigureAwait(false);
        return member;
    }

    private static async Task<SocketSession> ConnectAsync(Uri uri, Task host, CancellationToken ct)
    {
        while (true)
        {
            if (host.IsCompleted)
            {
                await host.ConfigureAwait(false);
                Assert.Fail("the host stopped before a connection was made");
            }

            ct.ThrowIfCancellationRequested();
            SocketSession? session = null;
            try
            {
                session = new SocketSession(new SocketSessionOptions
                {
                    WebSocketUri = uri,
                    ServerPublicKeyHex = Startup.GetServerPublicKeyHex(),
                    Platform = ClientPlatform.Windows,
                    Build = "test-inbox-host",
                });
                if ((await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false)).IsOk)
                {
                    return session;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not listening yet.
            }

            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            await Task.Delay(50, ct).ConfigureAwait(false);
        }
    }

    private static ushort FreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task<Guid> ContactOfAsync(Guid conversationId)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand($"SELECT contact_id FROM omni_conversation WHERE id = '{conversationId}'");
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<Guid> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
