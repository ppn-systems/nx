// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Domain.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class StandaloneAuthWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57340/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-standalone-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        TestPbkdf2Config.EnsureFastIterations();
        ServerBootstrapService bootstrap = new(_store, _store, _store, _store, _time);
        _ = await bootstrap.BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "ppn",
            OrganizationName = "PPN Systems",
            OwnerEmail = "owner@ppn.vn",
            OwnerDisplayName = "System Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);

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

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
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
            });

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
    public async Task StandaloneLifecycle_PasswordSignIn_Provision_ChangePassword_RbacAndLivePush_WorkEndToEnd()
    {
        SocketSession ownerSession = this.CreateClient();
        SocketSession memberSession = this.CreateClient();
        try
        {
            Assert.True((await ownerSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            Nx.Socket.Identity.SignInWithPasswordOutcome ownerSignIn = await ownerSession.DeviceSessions.SignInWithPasswordAsync(
                "ppn",
                "owner@ppn.vn",
                "Owner-Password-123!",
                Guid.NewGuid(),
                "OwnerDesktop").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, ownerSignIn.Status);

            (OpStatus provStatus, Guid memberGuid, _) = await ownerSession.Members.ProvisionMemberAsync(
                "alice@ppn.vn",
                "Alice",
                "Temp-Password-123!",
                mustChangePassword: true,
                roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await memberSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> permPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = memberSession.Subscribe<MemberPermissionsChangedEvent>(
                p => permPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch)));

            Nx.Socket.Identity.SignInWithPasswordOutcome memberSignIn = await memberSession.DeviceSessions.SignInWithPasswordAsync(
                "ppn",
                "alice@ppn.vn",
                "Temp-Password-123!",
                Guid.NewGuid(),
                "AliceDesktop").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, memberSignIn.Status);
            Assert.True(memberSignIn.MustChangePassword);

            (OpStatus changed, _) = await memberSession.DeviceSessions.ChangeOwnPasswordAsync(
                "Temp-Password-123!",
                "Alice-New-Pass-456!").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, changed);

            (OpStatus upsertStatus, Guid _) = await ownerSession.Roles.UpsertOrganizationRoleAsync(
                "support-lead",
                "Support Lead",
                rolePriority: 160,
                permissions: [Permissions.ChatMessagePost, Permissions.ChatMentionAll]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, upsertStatus);

            OpStatus setRolesStatus = await ownerSession.Roles.SetMemberRolesAsync(
                memberGuid,
                [RoleGrantWire.Permanent("support-lead")], [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, setRolesStatus);

            (string[] roleSlugs, string[] effectivePermissions, int permissionEpoch) =
                await permPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Contains("support-lead", roleSlugs);
            Assert.Contains(Permissions.ChatMentionAll, effectivePermissions);
            Assert.True(permissionEpoch >= 2);

            // #4 + #3: Create inherited role "omni-derived" inheriting "member", assign it, then edit it and verify live push.
            (OpStatus derivedStatus, Guid _) = await ownerSession.Roles.UpsertOrganizationRoleAsync(
                "omni-derived",
                "Omni Derived",
                rolePriority: 140,
                permissions: [Permissions.ChatMessagePin],
                inheritedRoleSlugs: [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, derivedStatus);

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> derivedAssignTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChangedEvent>(
                p => derivedAssignTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                Assert.Equal(OpStatus.Ok, await ownerSession.Roles.SetMemberRolesAsync(memberGuid, [RoleGrantWire.Permanent("omni-derived")], [RoleGrantWire.Permanent("support-lead")]).ConfigureAwait(true));
                (_, string[] derivedPerms, _) = await derivedAssignTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Contains(Permissions.ChatMessagePost, derivedPerms);
                Assert.Contains(Permissions.ChatMessagePin, derivedPerms);
            }

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> roleEditPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChangedEvent>(
                p => roleEditPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                (OpStatus rolesStatus, OrganizationRoleDefinitionWire[] stored) = await ownerSession.Roles.ListOrganizationRolesAsync().ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, rolesStatus);

                (OpStatus editStatus, Guid _) = await ownerSession.Roles.UpsertOrganizationRoleAsync(
                    "omni-derived",
                    "Omni Derived+",
                    rolePriority: 140,
                    permissions: [Permissions.ChatMessagePin, Permissions.OmnichannelNoteWrite],
                    inheritedRoleSlugs: [SystemRoleCatalog.MemberSlug],
                    baseRevision: stored.Single(static r => r.Slug == "omni-derived").Revision).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, editStatus);

                (_, string[] editedPerms, _) = await roleEditPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Contains(Permissions.OmnichannelNoteWrite, editedPerms);
            }

            // #5: Assign time-boxed role (+30m), verify allowed before deadline, advance clock, verify live downgrade & Forbidden.
            long expiryUnixMs = _time.GetUtcNow().AddMinutes(30).ToUnixTimeMilliseconds();
            Assert.Equal(
                OpStatus.Ok,
                await ownerSession.Roles.SetMemberRolesAsync(memberGuid, [new RoleGrantWire { Slug = "omni-derived", ExpiresAtUnixMs = expiryUnixMs }], [RoleGrantWire.Permanent("omni-derived")]).ConfigureAwait(true));

            (OpStatus beforeExpChange, _) = await memberSession.DeviceSessions.ChangeOwnPasswordAsync(
                "Alice-New-Pass-456!",
                "Alice-New-Pass-789!").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, beforeExpChange);

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> expiredPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChangedEvent>(
                p => expiredPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                _time.Advance(TimeSpan.FromMinutes(30));
                (OpStatus afterExpChange, _) = await memberSession.DeviceSessions.ChangeOwnPasswordAsync(
                    "Alice-New-Pass-789!",
                    "Alice-New-Pass-000!").ConfigureAwait(true);
                Assert.Equal(OpStatus.Forbidden, afterExpChange);

                (string[] expiredSlugs, _, _) = await expiredPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Empty(expiredSlugs);
            }
        }
        finally
        {
            await memberSession.DisposeAsync().ConfigureAwait(true);
            await ownerSession.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AuthenticateSession_Success_ReturnsRoleSlugsAndEffectivePermissions()
    {
        SocketSession ownerSession = this.CreateClient();
        SocketSession signInSession = this.CreateClient();
        SocketSession resumeSession = this.CreateClient();
        try
        {
            Assert.True((await ownerSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.Equal(
                OpStatus.Ok,
                (await ownerSession.DeviceSessions.SignInWithPasswordAsync("ppn", "owner@ppn.vn", "Owner-Password-123!", Guid.NewGuid(), "OwnerDesktop").ConfigureAwait(true)).Status);

            // The only admin permission of this member comes from a custom role, never from a system role.
            (OpStatus upsertStatus, Guid _) = await ownerSession.Roles.UpsertOrganizationRoleAsync(
                "role-viewer",
                "Role Viewer",
                rolePriority: 160,
                permissions: [Permissions.OrganizationRoleRead]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, upsertStatus);

            (OpStatus provStatus, Guid _, _) = await ownerSession.Members.ProvisionMemberAsync(
                "bob@ppn.vn",
                "Bob",
                "Temp-Password-123!",
                mustChangePassword: false,
                roleGrants: [RoleGrantWire.Permanent("role-viewer")]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Guid deviceId = Guid.NewGuid();
            Assert.True((await signInSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await signInSession.DeviceSessions.SignInWithPasswordAsync(
                "ppn",
                "bob@ppn.vn",
                "Temp-Password-123!",
                deviceId,
                "BobBrowser").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            Assert.True((await resumeSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SessionAuthOutcome resumed = await resumeSession.DeviceSessions.AuthenticateSessionAsync(signIn.SessionToken, deviceId).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, resumed.Status);
            Assert.NotNull(resumed.RoleSlugs);
            Assert.NotNull(resumed.EffectivePermissions);
            Assert.Contains("role-viewer", resumed.RoleSlugs);
            Assert.Contains(Permissions.OrganizationRoleRead, resumed.EffectivePermissions);
            Assert.Equal(signIn.EffectivePermissions.Order(StringComparer.Ordinal), resumed.EffectivePermissions.Order(StringComparer.Ordinal));
        }
        finally
        {
            await resumeSession.DisposeAsync().ConfigureAwait(true);
            await signInSession.DisposeAsync().ConfigureAwait(true);
            await ownerSession.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AuthenticateSession_Failure_ReturnsEmptyPermissionArrays()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SessionAuthOutcome outcome = await session
                .DeviceSessions.AuthenticateSessionAsync("nxs_not-a-real-token", Guid.NewGuid())
                .ConfigureAwait(true);

            Assert.NotEqual(OpStatus.Ok, outcome.Status);
            Assert.Empty(outcome.RoleSlugs ?? []);
            Assert.Empty(outcome.EffectivePermissions ?? []);
            Assert.Equal(Guid.Empty, outcome.OrganizationId);
            Assert.Equal(Guid.Empty, outcome.MemberId);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-standalone",
        });

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
