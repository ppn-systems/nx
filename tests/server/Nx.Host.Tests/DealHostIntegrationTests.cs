// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Deals;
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
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The deals of a customer through the running host: an inbound event opens one and every request reaches it.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class DealHostIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-deal-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task AnInboundEvent_OpensADeal_ThatASignedInAgentWorksOn()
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
            SocketSession session = await ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/"), host, stop.Token).ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                (OrganizationId organization, Guid account) = await this.SeedAsync().ConfigureAwait(true);
                SignInWithPasswordOutcome signIn = await session.DeviceSessions
                    .SignInWithPasswordAsync("contact-host", "admin@contact.vn", "Test-Password-123!", Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, signIn.Status);

                Inbox<DealSnapshot> deals = new();
                using IDisposable dealEvents = session.Deals.SubscribeDealChanged(deals.Add);
                Inbox<IReadOnlyList<DealStageSnapshot>> steps = new();
                using IDisposable stageEvents = session.Deals.SubscribeDealStagesChanged(steps.Add);
                Inbox<ConversationSnapshot> rows = new();
                using IDisposable rowEvents = session.Conversations.SubscribeConversationChanges(rows.Add);

                await this.EnqueueAsync(organization, account).ConfigureAwait(true);
                DealSnapshot opened = await deals.NextAsync(static _ => true, TimeSpan.FromSeconds(60)).ConfigureAwait(true);
                ConversationSnapshot row = await rows.NextAsync(r => r.OpenDealStageId == opened.StageId, s_wait).ConfigureAwait(true);

                ListDealStagesOutcome listed = await session.Deals.ListDealStagesAsync(false).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, listed.Status);
                Assert.Equal(3, listed.Stages.Count);
                Assert.Equal(listed.Stages[0].StageId, opened.StageId);
                ContactDealsOutcome read = await session.Deals.GetContactDealsAsync(opened.ContactId).ConfigureAwait(true);
                Assert.Equal(opened.DealId, Assert.Single(read.Deals).DealId);
                DealWriteOutcome again = await session.Deals.OpenDealAsync(opened.ContactId, row.ConversationId).ConfigureAwait(true);
                Assert.Equal((OpStatus.Conflict, opened.DealId), (again.Status, again.Deal!.DealId));

                DealWriteOutcome updated = await session.Deals.UpdateDealAsync(opened.DealId, opened.Version, "Học IELTS", null).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, "Học IELTS", null), (updated.Status, updated.Deal!.Need, updated.Deal.Amount));
                _ = await deals.NextAsync(d => d.Version == updated.Deal.Version, s_wait).ConfigureAwait(true);
                DealWriteOutcome stale = await session.Deals.UpdateDealAsync(opened.DealId, opened.Version, "cũ", 1).ConfigureAwait(true);
                Assert.Equal((OpStatus.Stale, updated.Deal.Version), (stale.Status, stale.Deal!.Version));

                Guid second = listed.Stages[1].StageId;
                DealWriteOutcome moved = await session.Deals.MoveDealStageAsync(opened.DealId, updated.Deal.Version, second).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, second), (moved.Status, moved.Deal!.StageId));
                _ = await rows.NextAsync(r => r.OpenDealStageId == second, s_wait).ConfigureAwait(true);

                DealWriteOutcome lost = await session.Deals.CloseDealAsLostAsync(opened.DealId, moved.Deal.Version, DealLostReason.Price).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, DealOutcome.Lost, DealLostReason.Price), (lost.Status, lost.Deal!.Outcome, lost.Deal.LostReason));
                _ = await rows.NextAsync(static r => r.OpenDealStageId == Guid.Empty, s_wait).ConfigureAwait(true);
                DealWriteOutcome reopened = await session.Deals.ReopenDealAsync(opened.DealId, lost.Deal.Version).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, DealOutcome.Open), (reopened.Status, reopened.Deal!.Outcome));
                DealWriteOutcome won = await session.Deals.CloseDealAsWonAsync(opened.DealId, reopened.Deal.Version, 1_500_000).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, DealOutcome.Won, 1_500_000L), (won.Status, won.Deal!.Outcome, won.Deal.Amount!.Value));

                UpsertDealStageOutcome added = await session.Deals.UpsertDealStageAsync(Guid.Empty, "Học thử", 7).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, added.Status);
                _ = await steps.NextAsync(s => s.Any(x => x.StageId == added.StageId), s_wait).ConfigureAwait(true);
                Guid[] order = [added.StageId, .. listed.Stages.Select(static s => s.StageId)];
                Assert.Equal(OpStatus.Ok, await session.Deals.ReorderDealStagesAsync(order).ConfigureAwait(true));
                Assert.Equal(OpStatus.Ok, await session.Deals.ArchiveDealStageAsync(added.StageId, true, Guid.Empty).ConfigureAwait(true));
                _ = await steps.NextAsync(s => s.Any(x => x.StageId == added.StageId && x.IsArchived), s_wait).ConfigureAwait(true);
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

    // As a connector process writes: its own store on its own connection, which also wakes the host.
    private async Task EnqueueAsync(OrganizationId organization, Guid account)
    {
        string payload = JsonSerializer.Serialize(
            new InboundEventPayload(
                InboundEventPayload.CurrentVersion,
                "peer-1",
                "m1",
                ClientMessageId: "cli-m1",
                ContactName: "Khách Hàng",
                TimestampMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Text: "xin chào"),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.True(await new PostgresInboundEventStore(_dataSource!)
            .TryEnqueueInboundEventAsync(organization, account, "msg:m1", payload)
            .ConfigureAwait(false));
    }

    private async Task<(OrganizationId Organization, Guid Account)> SeedAsync()
    {
        PostgresIdentityStores store = new(_dataSource!);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId admin = MemberId.NewVersion7();
        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = "contact-host",
            Name = "School",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        RoleId adminRole = default;
        foreach (OrganizationRoleDefinition role in roles)
        {
            if (string.Equals(role.Slug, SystemRoleCatalog.AdminSlug, StringComparison.Ordinal))
            {
                adminRole = role.Id;
            }
        }

        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = admin,
                DisplayName = "Admin",
                EmailNormalized = "admin@contact.vn",
                Role = OrganizationRole.Admin,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash("Test-Password-123!"),
                CreatedAt = now,
            },
            [new MemberRoleAssignment(adminRole, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = admin,
                TargetMemberId = admin,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);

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
        return (organization, account);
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
                    Build = "test-contact-host",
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

            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }

    private static ushort FreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // Every pushed value, so that one that arrives before it is waited for is not lost.
    private sealed class Inbox<T>
    {
        private readonly Channel<T> _values = Channel.CreateUnbounded<T>();

        public void Add(T value) => _ = _values.Writer.TryWrite(value);

        public async Task<T> NextAsync(Func<T, bool> wanted, TimeSpan limit)
        {
            using CancellationTokenSource timeout = new(limit);
            while (true)
            {
                T value = await _values.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                if (wanted(value))
                {
                    return value;
                }
            }
        }
    }
}
