// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Storage;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Contacts;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

/// <summary>A picture a connector process stores reaches a signed-in agent of the running host.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class ContactNotificationHostIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-contact-host-" + Guid.NewGuid().ToString("N"));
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
    public async Task StartingTheHost_PublishesAContactWhosePictureAConnectorStored()
    {
        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        (Task host, Uri uri, CancellationTokenSource stop) = await TestHost.RunAsync(Options, TimeSpan.FromMinutes(2)).ConfigureAwait(true);
        using CancellationTokenSource stopped = stop;
        try
        {
            SocketSession session = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                (OrganizationId organization, Guid account) = await this.SeedAsync().ConfigureAwait(true);
                SignInWithPasswordOutcome signIn = await session.DeviceSessions
                    .SignInWithPasswordAsync("contact-host", "admin@contact.vn", "Test-Password-123!", Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, signIn.Status);

                TaskCompletionSource<ChannelContactSnapshot> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable subscription = session.ChannelContacts.SubscribeChannelContactChanged(contact => received.TrySetResult(contact));
                TaskCompletionSource<Guid> pictured = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable rows = session.Conversations.SubscribeConversationChanged(row =>
                {
                    if (row.ContactAvatarObjectId != Guid.Empty)
                    {
                        _ = pictured.TrySetResult(row.ContactAvatarObjectId);
                    }
                });

                // As a connector process writes: its own stores on its own connections.
                PostgresInboundMessageStore messages = new(_dataSource!);
                _ = await messages.ApplyInboundMessageAsync(organization, new InboundMessageInput
                {
                    ChannelAccountId = account,
                    ProviderThreadId = "peer-1",
                    ProviderUserId = "peer-1",
                    DisplayName = "Khách Hàng",
                    ProviderMessageId = "m1",
                    Body = "xin chào",
                    SentAt = DateTimeOffset.UtcNow,
                }).ConfigureAwait(true);
                PostgresContactAvatarStore avatars = new(_dataSource!);
                Guid contactId = (await avatars.GetContactAvatarStateAsync(organization, account, "peer-1").ConfigureAwait(true))!.ContactId;

                // The relay registers its listener a moment after the host starts: store a new picture until one is announced.
                List<Guid> pictures = [];
                while (!received.Task.IsCompleted && !stop.IsCancellationRequested)
                {
                    pictures.Add(await this.StorePictureAsync(organization, contactId, avatars).ConfigureAwait(true));
                    using CancellationTokenSource pause = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    pause.CancelAfter(TimeSpan.FromSeconds(1));
                    try
                    {
                        _ = await received.Task.WaitAsync(pause.Token).ConfigureAwait(true);
                    }
                    catch (OperationCanceledException)
                    {
                        // Not yet.
                    }
                }

                ChannelContactSnapshot published = await received.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                Assert.Equal(contactId, published.ContactId);
                // The picture reaches the client on the conversation row that goes out with the contact.
                Assert.Contains(await pictured.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true), pictures);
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

    private async Task<Guid> StorePictureAsync(OrganizationId organization, Guid contactId, PostgresContactAvatarStore avatars)
    {
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        await new PostgresMediaObjectStore(_dataSource!).InsertOmniMediaObjectAsync(
            organization,
            StorageDomainPolicy.NewCommittedOmniMedia(organization, objectId, "a.jpg", "image/jpeg", 5, 3, 2, DateTimeOffset.UtcNow)).ConfigureAwait(false);
        Assert.True(await avatars.SetContactAvatarAsync(organization, contactId, objectId.Value, objectId.Value.ToString("N")).ConfigureAwait(false));
        return objectId.Value;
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
}
