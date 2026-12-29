// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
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

/// <summary>
/// Follow-ups through the running host: the packets, the events and who gets them, the worker that fires them and the
/// push row it queues.
/// </summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class FollowUpHostIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string Slug = "follow-up-host";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-follow-up-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task AFollowUp_IsSetReadFiredFinishedAndCancelled_AndOnlyThoseWhoMaySeeTheCustomerHearOfIt()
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
            SocketSession outsider = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (admin.ConfigureAwait(true))
            await using (outsider.ConfigureAwait(true))
            {
                (OrganizationId organization, MemberId adminId, Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
                await SignInAsync(admin, "admin@follow.vn").ConfigureAwait(true);
                await SignInAsync(outsider, "agent@follow.vn").ConfigureAwait(true);

                ConcurrentQueue<FollowUpChange> changes = new();
                ConcurrentQueue<FollowUpChange> heard = new();
                ConcurrentQueue<FollowUpSnapshot> heardDue = new();
                using IDisposable s1 = admin.FollowUps.SubscribeFollowUpChanged(changes.Enqueue);
                TaskCompletionSource<FollowUpSnapshot> due = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable s2 = admin.FollowUps.SubscribeFollowUpDue(f => due.TrySetResult(f));
                using IDisposable s3 = outsider.FollowUps.SubscribeFollowUpChanged(heard.Enqueue);
                using IDisposable s4 = outsider.FollowUps.SubscribeFollowUpDue(heardDue.Enqueue);

                long dueAt = DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeMilliseconds();
                FollowUpOutcome set = await admin.FollowUps.SetFollowUpAsync(conversation, new FollowUpDraft(FollowUpKind.Call, "gọi lại", dueAt)).ConfigureAwait(true);

                Assert.Equal(OpStatus.Ok, set.Status);
                Assert.Equal((contact, conversation, adminId.Value, "gọi lại", dueAt), (set.Open!.ContactId, set.Open.ConversationId, set.Open.MemberId, set.Open.Note, set.Open.DueAtUnixMs));
                await SocketFence.PassAsync(admin).ConfigureAwait(true);
                Assert.True(changes.TryDequeue(out FollowUpChange? changed));
                Assert.Equal((contact, set.Open.FollowUpId), (changed.ContactId, changed.Open!.FollowUpId));
                Assert.Equal(dueAt, Assert.Single((await admin.Conversations.SyncConversationsAsync(20, stop.Token).ConfigureAwait(true)).Conversations).FollowUpDueAtUnixMs);

                // The worker passes every ten seconds.
                FollowUpSnapshot fired = await due.Task.WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);
                Assert.Equal(set.Open.FollowUpId, fired.FollowUpId);
                Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM notification_outbox WHERE member_id = '{adminId.Value}' AND conversation_id = '{conversation}' AND reason = 10").ConfigureAwait(true));

                GetFollowUpsOutcome read = await admin.FollowUps.GetFollowUpsAsync(contact).ConfigureAwait(true);
                Assert.Equal(set.Open.FollowUpId, read.Open!.FollowUpId);

                long nextDue = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
                FollowUpOutcome finished = await admin.FollowUps.FinishFollowUpAsync(read.Open.FollowUpId, read.Open.Version, new FollowUpDraft(FollowUpKind.Meet, "gặp", nextDue)).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, "gặp", nextDue), (finished.Status, finished.Open!.Note, finished.Open.DueAtUnixMs));
                Assert.Equal(OpStatus.Stale, await admin.FollowUps.CancelFollowUpAsync(read.Open.FollowUpId, read.Open.Version).ConfigureAwait(true));

                // Until here the agent is not assigned: under "assigned only" the customer is not theirs to hear of.
                await SocketFence.PassAsync(outsider).ConfigureAwait(true);
                Assert.Empty(heard);
                Assert.Equal(OpStatus.NotFound, (await outsider.FollowUps.GetFollowUpsAsync(contact).ConfigureAwait(true)).Status);

                // Assigned, they hear of the change, though the reminder stays with its member.
                await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY(SELECT id FROM member WHERE email_normalized = 'agent@follow.vn') WHERE id = '{conversation}'").ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, await admin.FollowUps.CancelFollowUpAsync(finished.Open.FollowUpId, finished.Open.Version).ConfigureAwait(true));
                await SocketFence.PassAsync(outsider).ConfigureAwait(true);
                Assert.Equal((contact, default(FollowUpSnapshot)), (Assert.Single(heard).ContactId, Assert.Single(heard).Open));
                Assert.Empty(heardDue);

                read = await admin.FollowUps.GetFollowUpsAsync(contact).ConfigureAwait(true);
                Assert.Null(read.Open);
                Assert.Equal((set.Open.FollowUpId, adminId.Value), (Assert.Single(read.Finished).FollowUpId, read.Finished[0].DoneByMemberId));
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

    private async Task<(OrganizationId Organization, MemberId Admin, Guid Conversation, Guid Contact)> SeedAsync()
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
        MemberId admin = await SeedMemberAsync(store, organization, roles, "admin@follow.vn", OrganizationRole.Admin, SystemRoleCatalog.AdminSlug).ConfigureAwait(false);
        _ = await SeedMemberAsync(store, organization, roles, "agent@follow.vn", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug).ConfigureAwait(false);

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
        ApplyInboundResult received = await new PostgresInboundMessageStore(_dataSource!).ApplyInboundMessageAsync(organization, new InboundMessageInput
        {
            ChannelAccountId = account,
            ProviderThreadId = "peer-1",
            ProviderUserId = "peer-1",
            DisplayName = "Khách",
            ProviderMessageId = "m1",
            Body = "xin chào",
            SentAt = now.AddHours(-2),
        }).ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{organization.Value}', '{account}', 3)").ConfigureAwait(false);
        await this.ExecAsync($"INSERT INTO push_device (organization_id, id, member_id, provider, platform, token) VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{admin.Value}', 1, 1, 'tok-follow')").ConfigureAwait(false);
        using NpgsqlCommand contact = _dataSource!.CreateCommand($"SELECT contact_id FROM omni_conversation WHERE id = '{received.ConversationId}'");
        return (organization, admin, received.ConversationId, (Guid)(await contact.ExecuteScalarAsync().ConfigureAwait(false))!);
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
                    Build = "test-follow-up-host",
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

    private async Task<long> CountAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
