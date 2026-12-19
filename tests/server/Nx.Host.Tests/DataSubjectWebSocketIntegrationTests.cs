// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class DataSubjectWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly InMemoryStorageObjectStore _objects = new();
    private InMemoryDataSubjectStore? _ds;
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57312/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _orgA;
    private OrganizationId _orgB;
    private MemberId _memberA;
    private MemberId _targetA;
    private MemberId _adminA;
    private MemberId _adminB;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-ds-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");
        DateTimeOffset now = _time.GetUtcNow();

        _orgA = await this.SeedOrganizationAsync("ds-org-a", now).ConfigureAwait(false);
        _orgB = await this.SeedOrganizationAsync("ds-org-b", now).ConfigureAwait(false);
        _memberA = MemberId.NewVersion7();
        _targetA = MemberId.NewVersion7();
        _adminA = MemberId.NewVersion7();
        _adminB = MemberId.NewVersion7();
        await this.SeedMemberAsync(_orgA, _memberA, "member@ds.vn", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _targetA, "target@ds.vn", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _adminA, "admin@ds.vn", OrganizationRole.Admin, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgB, _adminB, "adminb@ds.vn", OrganizationRole.Admin, now).ConfigureAwait(false);
        _ds = new InMemoryDataSubjectStore(_store);

        ConnectionAuthThrottle authThrottle = new();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        ILogger logger = NullLogger.Instance;
        _runtime = Startup.BuildHost(
            options,
            logger,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                OrganizationRbacService rbac = new(_store, _store, new MemberPermissionResolver(_store, _store, _store, realtime, _time), realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    new MemberAccountService(_store, _store, _store, _store, realtime, _time),
                    authThrottle,
                    rbac,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    auditWriter: _store);
                return (service, rbac, authThrottle.ClearConnection);
            },
            dataSubjectFactory: realtime => new DataSubjectService(
                _ds,
                _store,
                new MemberPermissionResolver(_store, _store, _store, realtime, _time),
                _objects,
                new InMemoryStoredObjectWriter(),
                _store,
                _time));

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    [Fact]
    public async Task Create_Export_ThenList_ShowsQueuedRequest()
    {
        SocketSession admin = await this.SignInAsync("ds-org-a", "admin@ds.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await admin
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotEqual(Guid.Empty, requestId);

            (OpStatus listStatus, IReadOnlyList<DataSubjectRequestSnapshot> items) = await admin
                .ListDataSubjectRequestsAsync(50, Guid.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, listStatus);
            DataSubjectRequestSnapshot row = Assert.Single(items);
            Assert.Equal(requestId, row.RequestId);
            Assert.Equal(DataSubjectRequestKind.Export, row.Kind);
            Assert.Equal(DataSubjectRequestStatus.Queued, row.Status);
            Assert.Equal(_targetA.Value, row.SubjectMemberId);
            Assert.Equal(_time.GetUtcNow().AddDays(15).ToUnixTimeMilliseconds(), row.DueAtUnixMs);
            Assert.False(row.IsOverdue);
        }
    }

    [Fact]
    public async Task Create_Export_ByMemberWithoutPermission_IsForbidden()
    {
        SocketSession member = await this.SignInAsync("ds-org-a", "member@ds.vn").ConfigureAwait(true);
        await using (member.ConfigureAwait(true))
        {
            // A plain member is below the handler's TENANT_ADMINISTRATOR level: the permission middleware denies the call
            // before the handler runs, so no reply is produced and no request is created.
            using PacketScope<CreateDataSubjectRequest> lease = PacketFactory<CreateDataSubjectRequest>.Acquire();
            lease.Value.Kind = DataSubjectRequestKind.Export;
            lease.Value.TargetMemberId = _targetA.Value;
            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                using CreateDataSubjectRequestReply _ = await member
                    .RequestAsync<CreateDataSubjectRequestReply>(lease.Value, timeoutMs: 1_500)
                    .ConfigureAwait(true);
            }).ConfigureAwait(true);
            Assert.Empty(_ds!.Requests);
        }
    }

    [Fact]
    public async Task Download_ReturnsUrlWithinTicketLifetime()
    {
        Guid requestId = await this.AddCompletedExportAsync().ConfigureAwait(true);
        SocketSession admin = await this.SignInAsync("ds-org-a", "admin@ds.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, DataSubjectExportDownloadSnapshot? download) = await admin
                .GetDataSubjectExportDownloadAsync(requestId)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(download);
            Assert.StartsWith("https://objects.test/", download.Url, StringComparison.Ordinal);
            Assert.True(download.ExpiresAtUnixMs <= _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime).ToUnixTimeMilliseconds());
            Assert.EndsWith(".zip", download.FileName, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Create_ForOtherOrganizationsMember_IsNotFound()
    {
        SocketSession adminB = await this.SignInAsync("ds-org-b", "adminb@ds.vn").ConfigureAwait(true);
        await using (adminB.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await adminB
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.NotFound, status);
            Assert.Equal(Guid.Empty, requestId);
            Assert.Empty(_ds!.Requests);
        }
    }

    [Fact]
    public void ProductionComposition_WiresServiceAndWorker()
    {
        // Cheap guard: the real composition root must pass the service factory and start the worker, or production drops the opcodes and jobs.
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        string program = File.ReadAllText(Path.Combine(dir!.FullName, "server", "Nx.Host", "Program.cs"));

        Assert.Contains("dataSubjectFactory:", program, StringComparison.Ordinal);
        Assert.Contains("new DataSubjectWorker(", program, StringComparison.Ordinal);
        Assert.Contains("identity.DataSubjects),", program, StringComparison.Ordinal);
    }

    private async Task<Guid> AddCompletedExportAsync()
    {
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(
            _orgA,
            new StorageObjectRecord
            {
                OrganizationId = _orgA,
                Id = objectId,
                UploaderId = _adminA,
                Purpose = StorageObjectPurpose.DataExport,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(_orgA, StorageObjectPurpose.DataExport, objectId),
                OriginalFileName = "member-export.zip",
                ContentType = "application/zip",
                SizeBytes = 100,
                Status = StorageObjectStatus.Committed,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        Guid requestId = Guid.CreateVersion7();
        _ = await _ds!.InsertAsync(
            new DataSubjectRequest
            {
                OrganizationId = _orgA,
                Id = requestId,
                Kind = DataSubjectRequestKind.Export,
                SubjectMemberId = _targetA,
                Status = DataSubjectRequestStatus.Completed,
                RequestedBy = _adminA,
                RequestedAt = _time.GetUtcNow(),
                DueAt = _time.GetUtcNow().AddDays(15),
                NextAttemptAt = _time.GetUtcNow(),
                CompletedAt = _time.GetUtcNow(),
                ExpiresAt = _time.GetUtcNow().AddDays(7),
                ResultObjectId = objectId,
                ResultSizeBytes = 100,
            },
            null).ConfigureAwait(false);
        return requestId;
    }

    private async Task<SocketSession> SignInAsync(string slug, string email)
    {
        SocketSession session = this.CreateClient();
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        SignInWithPasswordOutcome outcome = await session
            .SignInWithPasswordAsync(slug, email, Password, Guid.NewGuid(), "Desktop")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return session;
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-ds",
        });

    private async Task<OrganizationId> SeedOrganizationAsync(string slug, DateTimeOffset now)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await _store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        await _store.EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, now)).ConfigureAwait(false);
        return id;
    }

    private async Task SeedMemberAsync(
        OrganizationId org,
        MemberId memberId,
        string email,
        OrganizationRole role,
        DateTimeOffset now)
    {
        string roleSlug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            _ => SystemRoleCatalog.GuestSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> roles = await _store.ListOrganizationRolesAsync(org).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        await _store.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = memberId,
                DisplayName = email.Split('@')[0],
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                MustChangePassword = false,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
