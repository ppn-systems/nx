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
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.FollowUps;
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

/// <summary>The list of customers in care through the running host: its packets, its permission and who is in it.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class CustomerListHostIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string Slug = "customer-list-host";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-customer-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task TheList_AndItsTotals_HoldTheCustomersTheCallerMaySee()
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
                (MemberId adminId, List<Guid> conversations) = await this.SeedAsync().ConfigureAwait(true);
                (Guid first, Guid second) = (conversations[0], conversations[1]);
                await SignInAsync(admin, "admin@care.vn").ConfigureAwait(true);
                await SignInAsync(agent, "agent@care.vn").ConfigureAwait(true);
                long endOfDay = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeMilliseconds();
                long firstDue = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
                Assert.Equal(OpStatus.Ok, (await admin.FollowUps.SetFollowUpAsync(first, new FollowUpDraft(FollowUpKind.Call, "gọi lại", firstDue)).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Ok, (await admin.FollowUps.SetFollowUpAsync(second, new FollowUpDraft(FollowUpKind.Meet, "gặp", firstDue + 1)).ConfigureAwait(true)).Status);

                CustomerListOutcome page = await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, Limit: 1), null).ConfigureAwait(true);
                CustomerSnapshot row = Assert.Single(page.Customers);
                Assert.Equal(
                    (OpStatus.Ok, "Khách một", first, ChannelKind.ZaloPersonal, "gọi lại", firstDue, adminId.Value),
                    (page.Status, row.DisplayName, row.ConversationId, row.ChannelKind, row.FollowUp!.Note, row.FollowUp.DueAtUnixMs, row.FollowUp.MemberId));
                CustomerListOutcome next = await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, Limit: 1), page.Next).ConfigureAwait(true);
                Assert.Equal((second, default(CustomerPageKey)), (Assert.Single(next.Customers).ConversationId, next.Next));
                Assert.Empty((await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, CustomerListFilter.Overdue), null).ConfigureAwait(true)).Customers);

                CustomerTotalsOutcome totals = await admin.Customers.GetCustomerTotalsAsync(mine: false, endOfDay).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, 2, 0, 2, 0), (totals.Status, totals.All, totals.Overdue, totals.Today, totals.WithoutFollowUp));

                // Under "assigned only" the agent has no customer until a conversation is theirs.
                CustomerListOutcome none = await agent.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay), null).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, 0), (none.Status, none.Customers.Count));
                Assert.Equal(0, (await agent.Customers.GetCustomerTotalsAsync(mine: false, endOfDay).ConfigureAwait(true)).All);
                await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY(SELECT id FROM member WHERE email_normalized = 'agent@care.vn') WHERE id = '{second}'").ConfigureAwait(true);
                CustomerListOutcome theirs = await agent.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, Mine: true), null).ConfigureAwait(true);
                Assert.Equal(second, Assert.Single(theirs.Customers).ConversationId);
                Assert.Equal(1, (await agent.Customers.GetCustomerTotalsAsync(mine: true, endOfDay).ConfigureAwait(true)).Today);
                Assert.Equal(0, (await admin.Customers.GetCustomerTotalsAsync(mine: false, endOfDay).ConfigureAwait(true)).Overdue);

                // Two customers with a deal and no follow-up: they come after the others, and a page can start among them.
                DealWriteOutcome third = await admin.Deals.OpenDealAsync(await this.ContactOfAsync(conversations[2]).ConfigureAwait(true), conversations[2]).ConfigureAwait(true);
                DealWriteOutcome fourth = await admin.Deals.OpenDealAsync(await this.ContactOfAsync(conversations[3]).ConfigureAwait(true), conversations[3]).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, OpStatus.Ok), (third.Status, fourth.Status));
                List<Guid> paged = [];
                CustomerPageKey? after = null;
                do
                {
                    CustomerListOutcome step = await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, Limit: 1), after).ConfigureAwait(true);
                    paged.Add(Assert.Single(step.Customers).ConversationId);
                    after = step.Next;
                }
                while (after is not null && paged.Count < 10);

                Assert.Equal(conversations, paged);
                Guid stageId = third.Deal!.StageId;
                CustomerListOutcome inStep = await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, StageId: stageId), null).ConfigureAwait(true);
                Assert.Equal([third.Deal.DealId, fourth.Deal!.DealId], inStep.Customers.Select(static c => c.Deal!.DealId));
                Assert.Empty((await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, StageId: Guid.CreateVersion7()), null).ConfigureAwait(true)).Customers);
                CustomerTotalsOutcome withDeals = await admin.Customers.GetCustomerTotalsAsync(mine: false, endOfDay).ConfigureAwait(true);
                Assert.Equal((4, 2), (withDeals.All, withDeals.WithoutFollowUp));
                Assert.Equal([new CustomerStageTotalSnapshot(stageId, 2, 0)], withDeals.Stages);

                // The two deals belong to nobody: only the customers with the admin's own follow-up are the admin's.
                Assert.Equal(2, (await admin.Customers.GetCustomerTotalsAsync(mine: true, endOfDay).ConfigureAwait(true)).All);
                Assert.Equal(2, (await admin.Customers.ListCustomersAsync(new CustomerListQuery(endOfDay, Mine: true), null).ConfigureAwait(true)).Customers.Count);

                long yesterday = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
                Assert.Equal(OpStatus.Invalid, (await admin.Customers.ListCustomersAsync(new CustomerListQuery(yesterday), null).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Invalid, (await admin.Customers.GetCustomerTotalsAsync(mine: false, yesterday).ConfigureAwait(true)).Status);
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
                    Build = "test-customer-host",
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

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
