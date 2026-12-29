// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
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

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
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

        _organizationA = await this.SeedOrganizationAsync("ds-organization-a", now).ConfigureAwait(false);
        _organizationB = await this.SeedOrganizationAsync("ds-organization-b", now).ConfigureAwait(false);
        _memberA = MemberId.NewVersion7();
        _targetA = MemberId.NewVersion7();
        _adminA = MemberId.NewVersion7();
        _adminB = MemberId.NewVersion7();
        await this.SeedMemberAsync(_organizationA, _memberA, "member@ds.vn", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _targetA, "target@ds.vn", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _adminA, "admin@ds.vn", OrganizationRole.Admin, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, MemberId.NewVersion7(), "auditor@ds.vn", OrganizationRole.Member, now, SystemRoleCatalog.AuditorSlug).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _adminB, "adminb@ds.vn", OrganizationRole.Admin, now).ConfigureAwait(false);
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
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _store);
                return new IdentityServices
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            dataSubjectFactory: realtime => new DataSubjectService(
                _ds,
                _ds,
                _store,
                new MemberPermissionResolver(_store, _store, _store, realtime, _time),
                _objects,
                new InMemoryStoredObjectWriter(),
                _store,
                _time,
                new DataSubjectSettings()));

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
        SocketSession admin = await this.SignInAsync("ds-organization-a", "admin@ds.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await admin
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotEqual(Guid.Empty, requestId);

            (OpStatus listStatus, IReadOnlyList<DataSubjectRequestSnapshot> items) = await admin
                .Compliance.ListDataSubjectRequestsAsync(50, Guid.Empty)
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
        SocketSession member = await this.SignInAsync("ds-organization-a", "member@ds.vn").ConfigureAwait(true);
        await using (member.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await member
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
                .ConfigureAwait(true);
            (OpStatus listStatus, _) = await member.Compliance.ListDataSubjectRequestsAsync(50, Guid.Empty).ConfigureAwait(true);
            (OpStatus downloadStatus, _) = await member.Compliance.GetDataSubjectExportDownloadAsync(Guid.CreateVersion7()).ConfigureAwait(true);

            Assert.Equal((OpStatus.Forbidden, Guid.Empty), (status, requestId));
            Assert.Equal(OpStatus.Forbidden, listStatus);
            Assert.Equal(OpStatus.Forbidden, downloadStatus);
            Assert.Empty(_ds!.Requests);
        }
    }

    [Fact]
    public async Task AuditorBelowTheAdministratorsRank_ExportsByTheRightAlone_AndErasesNothing()
    {
        SocketSession auditor = await this.SignInAsync("ds-organization-a", "auditor@ds.vn").ConfigureAwait(true);
        await using (auditor.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await auditor
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
                .ConfigureAwait(true);
            (OpStatus listStatus, IReadOnlyList<DataSubjectRequestSnapshot> items) = await auditor
                .Compliance.ListDataSubjectRequestsAsync(50, Guid.Empty)
                .ConfigureAwait(true);
            (OpStatus downloadStatus, _) = await auditor.Compliance.GetDataSubjectExportDownloadAsync(requestId).ConfigureAwait(true);
            (OpStatus erase, _) = await auditor
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, _targetA.Value, Guid.Empty, "target@ds.vn")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.Equal(requestId, Assert.Single(items).RequestId);
            // The file is still being made.
            Assert.Equal(OpStatus.NotFound, downloadStatus);
            Assert.Equal(OpStatus.Forbidden, erase);
            _ = Assert.Single(_ds!.Requests);
        }
    }

    [Fact]
    public async Task Create_ContactExport_QueuesTheRequestForThatContact()
    {
        Guid contact = Guid.CreateVersion7();
        _ds!.AddContact(_organizationA, contact);
        SocketSession admin = await this.SignInAsync("ds-organization-a", "admin@ds.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await admin
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.ContactExport, Guid.Empty, contact, string.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            DataSubjectRequest stored = Assert.Single(_ds!.Requests);
            Assert.Equal(requestId, stored.Id);
            Assert.Equal(DataSubjectRequestKind.ContactExport, stored.Kind);
            Assert.Equal(contact, stored.SubjectContactId);

            (OpStatus listStatus, IReadOnlyList<DataSubjectRequestSnapshot> items) = await admin
                .Compliance.ListDataSubjectRequestsAsync(50, Guid.Empty)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus);
            DataSubjectRequestSnapshot row = Assert.Single(items);
            Assert.Equal(DataSubjectRequestKind.ContactExport, row.Kind);
            Assert.Equal(Guid.Empty, row.SubjectMemberId);
        }
    }

    [Fact]
    public async Task Download_ReturnsUrlWithinTicketLifetime()
    {
        Guid requestId = await this.AddCompletedExportAsync().ConfigureAwait(true);
        SocketSession admin = await this.SignInAsync("ds-organization-a", "admin@ds.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, DataSubjectExportDownloadSnapshot? download) = await admin
                .Compliance.GetDataSubjectExportDownloadAsync(requestId)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(download);
            Assert.StartsWith("https://objects.test/", download.Url, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Create_ForOtherOrganizationsMember_IsNotFound()
    {
        SocketSession adminB = await this.SignInAsync("ds-organization-b", "adminb@ds.vn").ConfigureAwait(true);
        await using (adminB.ConfigureAwait(true))
        {
            (OpStatus status, Guid requestId) = await adminB
                .Compliance.CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, _targetA.Value, Guid.Empty, string.Empty)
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

        string composition = Path.Combine(dir!.FullName, "server", "Nx.Host", "Composition");
        string postgresHost = File.ReadAllText(Path.Combine(composition, "PostgresHost.cs"));
        string hostWorkers = File.ReadAllText(Path.Combine(composition, "HostWorkers.cs"));
        string identityComposition = File.ReadAllText(Path.Combine(composition, "IdentityComposition.cs"));

        Assert.Contains("dataSubjectFactory:", postgresHost, StringComparison.Ordinal);
        Assert.Contains("new DataSubjectWorker(", hostWorkers, StringComparison.Ordinal);
        Assert.Contains("identity.DataSubjects.State);", identityComposition, StringComparison.Ordinal);
    }

    private async Task<Guid> AddCompletedExportAsync()
    {
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(
            _organizationA,
            new StorageObjectRecord
            {
                OrganizationId = _organizationA,
                Id = objectId,
                UploaderId = _adminA,
                Purpose = StorageObjectPurpose.DataExport,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(_organizationA, StorageObjectPurpose.DataExport, objectId),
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
                OrganizationId = _organizationA,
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
            .DeviceSessions.SignInWithPasswordAsync(slug, email, Password, Guid.NewGuid(), "Desktop")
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
        OrganizationId organization,
        MemberId memberId,
        string email,
        OrganizationRole role,
        DateTimeOffset now,
        string? slug = null)
    {
        string roleSlug = slug ?? role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            _ => SystemRoleCatalog.GuestSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> roles = await _store.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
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
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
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
                OrganizationId = organization,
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
