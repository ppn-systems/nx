// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Identifiers;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Security;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class StandaloneAuthWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
    private readonly TestIdentityStore _store = new();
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

        Pbkdf2PasswordHasher hasher = new(iterations: 1_000);
        UuidV7IdGenerator ids = new();
        ServerBootstrapService bootstrap = new(_store, hasher, ids, _time);
        _ = await bootstrap.BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "ppn",
            OrganizationName = "PPN Systems",
            OwnerEmail = "owner@ppn.vn",
            OwnerDisplayName = "System Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);

        ConnectionNonceStore nonceStore = new(_time);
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
                OrganizationRbacService rbac = new(_store, realtime, ids, _time);
                IdentitySessionService service = new(
                    _store,
                    new SandboxOidcVerifier("Development"),
                    hasher,
                    nonceStore,
                    rbac,
                    realtime,
                    ids,
                    _time,
                    NullLogger<IdentitySessionService>.Instance);
                return (service, rbac, nonceStore.ClearConnection);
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

            Nx.Socket.Identity.SignInWithPasswordOutcome ownerSignIn = await ownerSession.SignInWithPasswordAsync(
                "ppn",
                "owner@ppn.vn",
                "Owner-Password-123!",
                Guid.NewGuid(),
                "OwnerDesktop").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, ownerSignIn.Status);

            (OpStatus provStatus, Guid memberGuid, string _) = await ownerSession.ProvisionMemberAsync(
                "alice@ppn.vn",
                "Alice",
                "Temp-Password-123!",
                mustChangePassword: true,
                roleSlugs: [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await memberSession.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> permPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = memberSession.Subscribe<MemberPermissionsChanged>(
                p => permPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch)));

            Nx.Socket.Identity.SignInWithPasswordOutcome memberSignIn = await memberSession.SignInWithPasswordAsync(
                "ppn",
                "alice@ppn.vn",
                "Temp-Password-123!",
                Guid.NewGuid(),
                "AliceDesktop").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, memberSignIn.Status);
            Assert.True(memberSignIn.MustChangePassword);

            OpStatus changed = await memberSession.ChangeOwnPasswordAsync(
                "Temp-Password-123!",
                "Alice-New-Pass-456!").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, changed);

            (OpStatus upsertStatus, Guid _) = await ownerSession.UpsertCustomRoleAsync(
                "support-lead",
                "Support Lead",
                rolePriority: 160,
                permissions: [Permissions.ChatMessagePost, Permissions.ChatMentionAll]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, upsertStatus);

            OpStatus setRolesStatus = await ownerSession.SetMemberRolesAsync(
                memberGuid,
                ["support-lead"]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, setRolesStatus);

            (string[] roleSlugs, string[] effectivePermissions, int permissionEpoch) =
                await permPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Contains("support-lead", roleSlugs);
            Assert.Contains(Permissions.ChatMentionAll, effectivePermissions);
            Assert.True(permissionEpoch >= 2);

            // #4 + #3: Create inherited role "omni-derived" inheriting "member", assign it, then edit it and verify live push.
            (OpStatus derivedStatus, Guid _) = await ownerSession.UpsertCustomRoleAsync(
                "omni-derived",
                "Omni Derived",
                rolePriority: 140,
                permissions: [Permissions.ChatMessagePin],
                inheritedRoleSlugs: [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, derivedStatus);

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> derivedAssignTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChanged>(
                p => derivedAssignTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                Assert.Equal(OpStatus.Ok, await ownerSession.SetMemberRolesAsync(memberGuid, ["omni-derived"]).ConfigureAwait(true));
                (_, string[] derivedPerms, _) = await derivedAssignTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Contains(Permissions.ChatMessagePost, derivedPerms);
                Assert.Contains(Permissions.ChatMessagePin, derivedPerms);
            }

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> roleEditPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChanged>(
                p => roleEditPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                (OpStatus editStatus, Guid _) = await ownerSession.UpsertCustomRoleAsync(
                    "omni-derived",
                    "Omni Derived+",
                    rolePriority: 140,
                    permissions: [Permissions.ChatMessagePin, Permissions.OmnichannelNoteWrite],
                    inheritedRoleSlugs: [SystemRoleCatalog.MemberSlug]).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, editStatus);

                (_, string[] editedPerms, _) = await roleEditPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Contains(Permissions.OmnichannelNoteWrite, editedPerms);
            }

            // #5: Assign time-boxed role (+30m), verify allowed before deadline, advance clock, verify live downgrade & Forbidden.
            long expiryUnixMs = _time.GetUtcNow().AddMinutes(30).ToUnixTimeMilliseconds();
            Assert.Equal(
                OpStatus.Ok,
                await ownerSession.SetMemberRolesAsync(memberGuid, ["omni-derived"], [expiryUnixMs]).ConfigureAwait(true));

            OpStatus beforeExpChange = await memberSession.ChangeOwnPasswordAsync(
                "Alice-New-Pass-456!",
                "Alice-New-Pass-789!").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, beforeExpChange);

            TaskCompletionSource<(string[] RoleSlugs, string[] EffectivePermissions, int PermissionEpoch)> expiredPushTcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (memberSession.Subscribe<MemberPermissionsChanged>(
                p => expiredPushTcs.TrySetResult(([.. p.RoleSlugs], [.. p.EffectivePermissions], p.PermissionEpoch))))
            {
                _time.Advance(TimeSpan.FromMinutes(30));
                OpStatus afterExpChange = await memberSession.ChangeOwnPasswordAsync(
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
