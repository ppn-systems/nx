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
using Nalix.SDK.Options;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Customers;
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

/// <summary>The book of all customers through the running host: its packets, its permissions, its bounds and what leaves it.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed partial class CustomerBookHostIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string Slug = "customer-book-host";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-book-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task TheBook_IsReadAndChangedByWhoMay_AndNoRowCarriesAFullPhoneNumber()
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
        // PostgresHost.RunAsync in a fresh process fails on Nalix's shared object pool; a host built and dropped first sets it up,
        // so this test also passes when it is run on its own.
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            Uri uri = new($"ws://127.0.0.1:{port}/ws/");
            SocketSession admin = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            SocketSession agent = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            SocketSession outsider = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (admin.ConfigureAwait(true))
            await using (agent.ConfigureAwait(true))
            await using (outsider.ConfigureAwait(true))
            {
                _ = await this.SeedAsync().ConfigureAwait(true);
                await SignInAsync(admin, "admin@care.vn").ConfigureAwait(true);
                await SignInAsync(agent, "agent@care.vn").ConfigureAwait(true);
                await SignInAsync(outsider, "member@care.vn").ConfigureAwait(true);

                // A member without the inbox nodes reads and changes nothing.
                Assert.Equal(OpStatus.Forbidden, (await outsider.CustomerBook.ListAsync(new CustomerBookFilter(), null).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Forbidden, (await outsider.CustomerBook.CreateAsync(new NewCustomerDraft("Khách")).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Forbidden, (await outsider.CustomerBook.GetDetailsAsync(Guid.CreateVersion7()).ConfigureAwait(true)).Status);

                CustomerCreateOutcome added = await agent.CustomerBook
                    .CreateAsync(new NewCustomerDraft("Khách mới", "+84 987 654 321", 29, 2, 1996, "Khach@Example.vn", MemberGender.Female))
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, added.Status);

                // The same number again: the holder is named to who sees them.
                CustomerCreateOutcome again = await admin.CustomerBook.CreateAsync(new NewCustomerDraft("Khác", "0987654321")).ConfigureAwait(true);
                Assert.Equal((OpStatus.Conflict, added.ContactId), (again.Status, again.ContactId));

                // One page after the other: the agent has only the customer they added, the admin all five.
                CustomerBookOutcome theirs = await agent.CustomerBook.ListAsync(new CustomerBookFilter(), null).ConfigureAwait(true);
                CustomerBookEntry row = Assert.Single(theirs.Customers);
                Assert.Equal((OpStatus.Ok, added.ContactId, "Khách mới", "•••321", 1, false), (theirs.Status, row.ContactId, row.DisplayName, row.MaskedPhone, theirs.Total, theirs.TotalIsMore));
                List<CustomerBookEntry> everyone = [];
                CustomerBookPageKey? after = null;
                do
                {
                    CustomerBookOutcome page = await admin.CustomerBook.ListAsync(new CustomerBookFilter(Limit: 2), after).ConfigureAwait(true);
                    Assert.Equal((OpStatus.Ok, after is null ? 5 : 0), (page.Status, page.Total));
                    everyone.AddRange(page.Customers);
                    after = page.Next;
                }
                while (after is not null && everyone.Count < 10);

                Assert.Equal(5, everyone.Select(static c => c.ContactId).Distinct().Count());

                // By name, where the page key carries the name of the last row through the reply and back in the request.
                List<Guid> byName = [];
                CustomerBookPageKey? next = null;
                do
                {
                    CustomerBookOutcome page = await admin.CustomerBook.ListAsync(new CustomerBookFilter(Order: CustomerBookOrder.Name, Ascending: true, Limit: 2), next).ConfigureAwait(true);
                    byName.AddRange(page.Customers.Select(static c => c.ContactId));
                    next = page.Next;
                }
                while (next is not null && byName.Count < 10);

                Assert.Equal(everyone.Select(static c => c.ContactId).Order(), byName.Order());
                foreach (CustomerBookEntry entry in everyone)
                {
                    Assert.DoesNotContain("987654", entry.DisplayName + entry.MaskedPhone, StringComparison.Ordinal);
                }

                // Details: read, write at the version read, refused at an older one.
                CustomerDetailsOutcome read = await agent.CustomerBook.GetDetailsAsync(added.ContactId).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, new CustomerDetailsSnapshot(0, 29, 2, 1996, read.Details.Email, MemberGender.Female)), (read.Status, read.Details));
                CustomerDetailsSnapshot changed = read.Details with { BirthYear = 0, Gender = MemberGender.Other };
                CustomerDetailsOutcome written = await agent.CustomerBook.SetDetailsAsync(added.ContactId, changed).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, changed with { Version = 1 }), (written.Status, written.Details));
                CustomerDetailsOutcome stale = await agent.CustomerBook.SetDetailsAsync(added.ContactId, changed).ConfigureAwait(true);
                Assert.Equal((OpStatus.Stale, changed with { Version = 1 }), (stale.Status, stale.Details));

                // What is out of bounds is rejected as a packet, before any handler.
                _ = await Assert.ThrowsAsync<RequestRejectedException>(() => admin.CustomerBook.ListAsync(new CustomerBookFilter(new string('a', 165)), null)).ConfigureAwait(true);
                _ = await Assert.ThrowsAsync<RequestRejectedException>(() => admin.CustomerBook.ListAsync(new CustomerBookFilter(TagIds: [.. Enumerable.Range(0, 11).Select(static _ => Guid.CreateVersion7())]), null)).ConfigureAwait(true);
                Assert.Equal(OpStatus.Invalid, (await admin.CustomerBook.ListAsync(new CustomerBookFilter(Ascending: true), null).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Invalid, (await admin.CustomerBook.CreateAsync(new NewCustomerDraft(" ")).ConfigureAwait(true)).Status);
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

    [Fact]
    public async Task ALongImportAndExport_GoPastTheRateLimit_AndEachIsAuditedOnce()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(5));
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
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            SocketSession admin = await ConnectAsync(new($"ws://127.0.0.1:{port}/ws/"), host, stop.Token).ConfigureAwait(true);
            await using (admin.ConfigureAwait(true))
            {
                _ = await this.SeedAsync().ConfigureAwait(true);
                await SignInAsync(admin, "admin@care.vn").ConfigureAwait(true);

                // 40 packets of 50: more than the 20 the limiter takes at once. A refused one is sent again as it was.
                const int Packets = 40;
                for (int packet = 0; packet < Packets; packet++)
                {
                    CustomerImportDraft[] lines =
                        [.. Enumerable.Range(0, 50).Select(static _ => new CustomerImportDraft(Guid.CreateVersion7(), new NewCustomerDraft("Khách")))];
                    CustomerImportResponse response = await AsFastAsTakenAsync(
                        () => admin.CustomerBook.ImportAsync(lines, stop.Token), stop.Token).ConfigureAwait(true);
                    Assert.Equal((OpStatus.Ok, 50), (response.Status, response.Lines.Count));
                }

                Guid export = Guid.Empty;
                int pages = 0;
                int read = 0;
                bool more;
                do
                {
                    CustomerExportPage page = await AsFastAsTakenAsync(
                        () => admin.CustomerBook.ExportAsync(export, new CustomerBookFilter(), stop.Token), stop.Token).ConfigureAwait(true);
                    Assert.Equal(OpStatus.Ok, page.Status);
                    export = page.ExportId;
                    more = page.HasMore;
                    read += page.Customers.Count;
                    pages++;
                }
                while (more);

                // The four seeded customers and the 2,000 added.
                Assert.Equal((2_004, 21), (read, pages));
                Assert.Equal(Packets, await this.CountAuditAsync(AuditAction.CustomersImported).ConfigureAwait(true));
                Assert.Equal(1, await this.CountAuditAsync(AuditAction.CustomerListExported).ConfigureAwait(true));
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

    private static async Task<T> AsFastAsTakenAsync<T>(Func<Task<T>> send, CancellationToken ct)
    {
        for (int waits = 0; ; waits++)
        {
            try
            {
                return await send().ConfigureAwait(false);
            }
            catch (Exception ex) when (RequestRejectionMapper.ToStatus(ex) == OpStatus.RateLimited && waits < 10)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<long> CountAuditAsync(AuditAction action)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand("SELECT count(*) FROM audit_log WHERE action = @action");
        _ = command.Parameters.AddWithValue("action", (int)action);
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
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
        _ = await SeedMemberAsync(store, organization, roles, "member@care.vn", OrganizationRole.Member, SystemRoleCatalog.MemberSlug).ConfigureAwait(false);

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

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
