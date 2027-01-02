// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Services.Connection;
using Nx.Shell.Services.Session;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.Connection;

// Sets something the whole process shares: the "Headless" collection runs while no other test does.
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class SocketWorkspaceConnectionTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string ScopeKey = "0123456789abcdef";
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private readonly string? _previousDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    private readonly string _dataHome = Path.Combine(Path.GetTempPath(), "nx-restore-" + Guid.NewGuid().ToString("N"));
    private static readonly SessionServer s_server = new(ServerKey, "chat.example.test:443", "wss://chat.example.test/ws/");

    [Fact]
    public async Task SignOutAsync_SendsSignOutSessionAndDeletesToken()
    {
        Fixture f = new();
        await f.SignInAsync().ConfigureAwait(true);
        await using (f.Session.ConfigureAwait(true))
        {
            await f.Session.SignOutAsync().ConfigureAwait(true);

            _ = await f.Socket.DeviceSessions.Received(1).SignOutSessionAsync(false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Null(await f.Vault.ReadAsync(f.Key).ConfigureAwait(true));
            Assert.Equal(WorkspaceConnectionState.SignedOut, f.Session.ConnectionState);
        }
    }

    [Fact]
    public async Task SessionRevokedPush_RaisesSessionEndedAndDeletesToken()
    {
        Fixture f = new();
        await f.SignInAsync().ConfigureAwait(true);
        await using (f.Session.ConfigureAwait(true))
        {
            TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Session.SessionEnded += () => ended.TrySetResult();

            f.RaiseRevoked(SessionRevokeReason.AdminRevoked);
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Null(await f.Vault.ReadAsync(f.Key).ConfigureAwait(true));
            _ = await f.Socket.DeviceSessions.DidNotReceive().SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(WorkspaceConnectionState.SignedOut, f.Session.ConnectionState);
        }
    }

    [Fact]
    public async Task OrganizationProfilePush_UpdatesTheAccount_AndTheStoredSession()
    {
        Fixture f = new();
        await f.SignInAsync().ConfigureAwait(true);
        await using (f.Session.ConfigureAwait(true))
        {
            Guid logo = Guid.CreateVersion7();
            TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Session.OrganizationProfile.OrganizationProfileChanged += () => changed.TrySetResult();

            f.RaiseOrganizationProfile("Trường Lê Lợi", logo);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal("Trường Lê Lợi", f.Session.Account.OrganizationName);
            Assert.Equal(logo, f.Session.Account.OrganizationLogoObjectId);
            SessionVaultEntry stored = await StoredWithNameAsync(f, "Trường Lê Lợi").ConfigureAwait(true);
            Assert.Equal(logo, stored.OrganizationLogoObjectId);
            Assert.Equal("issued-token", stored.Token);
        }
    }

    [Fact]
    public async Task Reauthenticated_AppliesTheOrganizationNameAndTheRightToChangeTheLogo()
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tôi",
                ["organization.settings.manage"])
            {
                OrganizationName = "Trường Lê Lợi",
            });
        await using (f.Session.ConfigureAwait(true))
        {
            Assert.False(f.Session.OrganizationProfile.CanManageOrganizationProfile);
            TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Session.OrganizationProfile.OrganizationProfileChanged += () => changed.TrySetResult();

            f.Lifecycle.Resume(f.Entry("stored-token"));
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.True(f.Session.OrganizationProfile.CanManageOrganizationProfile);
            Assert.Equal("Trường Lê Lợi", f.Session.Account.OrganizationName);
            Assert.Equal("Trường Lê Lợi", (await f.Vault.ReadAsync(f.Key).ConfigureAwait(true))!.OrganizationName);
        }
    }

    // The push stores the entry without the caller waiting for it.
    private static async Task<SessionVaultEntry> StoredWithNameAsync(Fixture f, string name)
    {
        for (int i = 0; i < 500; i++)
        {
            SessionVaultEntry? entry = await f.Vault.ReadAsync(f.Key).ConfigureAwait(true);
            if (entry?.OrganizationName == name)
            {
                return entry;
            }

            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.Fail("The stored session never got the new name.");
        return new SessionVaultEntry(f.Key, string.Empty, string.Empty, Guid.Empty, string.Empty, string.Empty, string.Empty, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reauthenticated_EndsThePasswordRequirement_OnlyWhenTheServerNoLongerAsks(bool stillAsks)
    {
        Fixture f = new(mustChangePassword: true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tôi",
                []) with
            { MustChangePassword = stillAsks });
        SessionVaultEntry stored = f.Entry("stored-token") with { MustChangePassword = true };
        await f.Vault.WriteAsync(stored).ConfigureAwait(true);
        await using (f.Session.ConfigureAwait(true))
        {
            int ended = 0;
            f.Session.PasswordChangeRequirementEnded += () => ended++;
            TaskCompletionSource authenticated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += _ => authenticated.TrySetResult();

            f.Lifecycle.Resume(stored);
            await authenticated.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(stillAsks, f.Session.IsPasswordChangeRequired);
            Assert.Equal(stillAsks ? 0 : 1, ended);
        }
    }

    [Fact]
    public async Task ChangingTheTemporaryPassword_ClearsTheStoredRequirement()
    {
        Fixture f = new(mustChangePassword: true);
        _ = f.Socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SignInWithPasswordOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "issued-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tôi",
                [],
                true,
                string.Empty));
        _ = f.Socket.DeviceSessions.ChangeOwnPasswordAsync("temporary", "chosen-password", false, Arg.Any<CancellationToken>())
            .Returns(new PasswordWriteSnapshot(OpStatus.Ok, 0));
        await f.SignInAsync().ConfigureAwait(true);
        await using (f.Session.ConfigureAwait(true))
        {
            Assert.True((await f.Vault.ReadAsync(f.Key).ConfigureAwait(true))!.MustChangePassword);

            _ = await f.Session.ChangeOwnPasswordAsync("temporary", "chosen-password").ConfigureAwait(true);

            Assert.False((await f.Vault.ReadAsync(f.Key).ConfigureAwait(true))!.MustChangePassword);
        }
    }

    [Fact]
    public async Task Reauthenticated_UpdatesOmnichannelPermissions()
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tên mới",
                [OmnichannelPermissions.Read, OmnichannelPermissions.Assign]));
        await using (f.Session.ConfigureAwait(true))
        {
            Assert.False(f.Session.OmnichannelPermissions.CanRead);
            TaskCompletionSource authenticated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += _ => authenticated.TrySetResult();
            List<OmnichannelPermissionSet> raised = [];
            f.Session.OmnichannelPermissionsChanged += raised.Add;

            f.Lifecycle.Resume(f.Entry("stored-token"));
            await authenticated.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            OmnichannelPermissionSet permissions = Assert.Single(raised);
            Assert.True(permissions.CanRead);
            Assert.True(permissions.CanAssign);
            Assert.True(f.Session.OmnichannelPermissions.CanAssign);
            Assert.Equal("Tên mới", f.Session.Account.DisplayName);
            Assert.Contains(OmnichannelPermissions.Read, f.Session.Account.EffectivePermissions);
            Assert.Equal(WorkspaceConnectionState.Connected, f.Session.ConnectionState);
            Assert.Equal("rotated-token", (await f.Vault.ReadAsync(f.Key).ConfigureAwait(true))!.Token);
        }
    }

    [Fact]
    public async Task Reauthenticated_ReadsTheAnnouncementsAgain()
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tôi",
                []));
        await using (f.Session.ConfigureAwait(true))
        {
            TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Session.Announcements.AnnouncementsChanged += () => changed.TrySetResult();

            // No push arrives: what changed while the device was away is learnt from signing in again.
            f.Lifecycle.Resume(f.Entry("stored-token"));

            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
    }

    private static SessionAuthOutcome Reply(string token, string displayName, params string[] grants)
        => new(
            OpStatus.Ok,
            IdentityAuthFailure.None,
            token,
            s_organization,
            s_member,
            Guid.CreateVersion7(),
            displayName,
            grants);

    [Fact]
    public async Task Reauthenticated_SameGrants_DoesNotRaiseOmnichannelPermissionsChanged()
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Reply("rotated-1", "Tên một", OmnichannelPermissions.Read, OmnichannelPermissions.Assign));
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("rotated-1", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Reply("rotated-2", "Tên hai", OmnichannelPermissions.Assign, OmnichannelPermissions.Read));
        await using (f.Session.ConfigureAwait(true))
        {
            TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += _ => first.TrySetResult();
            f.Lifecycle.Resume(f.Entry("stored-token"));
            await first.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.True(f.Session.OmnichannelPermissions.CanRead);

            List<OmnichannelPermissionSet> raised = [];
            f.Session.OmnichannelPermissionsChanged += raised.Add;
            TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += principal =>
            {
                if (f.Session.Account.DisplayName == "Tên hai")
                {
                    _ = second.TrySetResult();
                }
            };

            f.Lifecycle.Resume(f.Entry("rotated-1"));
            await second.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Empty(raised);
            Assert.True(f.Session.OmnichannelPermissions.CanRead);
            Assert.True(f.Session.OmnichannelPermissions.CanAssign);
            Assert.Equal("Tên hai", f.Session.Account.DisplayName);
        }
    }

    [Fact]
    public async Task Reauthenticated_ChangedGrants_RaiseExactlyOnce()
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Reply("rotated-1", "Tên một", OmnichannelPermissions.Read));
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("rotated-1", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Reply("rotated-2", "Tên hai", OmnichannelPermissions.Read, OmnichannelPermissions.Assign));
        await using (f.Session.ConfigureAwait(true))
        {
            List<OmnichannelPermissionSet> raised = [];
            f.Session.OmnichannelPermissionsChanged += raised.Add;
            TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += principal =>
            {
                if (f.Session.Account.DisplayName == "Tên hai")
                {
                    _ = second.TrySetResult();
                }
                else
                {
                    _ = first.TrySetResult();
                }
            };

            f.Lifecycle.Resume(f.Entry("stored-token"));
            await first.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            _ = Assert.Single(raised);
            Assert.True(raised[0].CanRead);
            Assert.False(raised[0].CanAssign);

            f.Lifecycle.Resume(f.Entry("rotated-1"));
            await second.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(2, raised.Count);
            Assert.True(raised[1].CanRead);
            Assert.True(raised[1].CanAssign);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reauthenticated_AppliesServerComputedOrganizationAdminFlag(bool isOrganizationAdmin)
    {
        Fixture f = new();
        await f.Vault.WriteAsync(f.Entry("stored-token")).ConfigureAwait(true);
        _ = f.Socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated-token",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tên mới",
                [],
                IsOrganizationAdmin: isOrganizationAdmin));
        await using (f.Session.ConfigureAwait(true))
        {
            Assert.False(f.Session.Account.IsOrganizationAdmin);
            TaskCompletionSource authenticated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Lifecycle.Authenticated += _ => authenticated.TrySetResult();
            List<bool> raised = [];
            f.Session.OrganizationAdminChanged += raised.Add;

            f.Lifecycle.Resume(f.Entry("stored-token"));
            await authenticated.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(isOrganizationAdmin, f.Session.Account.IsOrganizationAdmin);
            if (isOrganizationAdmin)
            {
                Assert.Equal([true], raised);
            }
            else
            {
                Assert.Empty(raised);
            }
        }
    }

    [Fact]
    public async Task OrganizationAdminPush_RaisesOrganizationAdminChangedAfterAccountIsUpdated()
    {
        Fixture f = new();
        await using (f.Session.ConfigureAwait(true))
        {
            List<(bool Flag, bool AccountFlag)> seen = [];
            f.Session.OrganizationAdminChanged += flag => seen.Add((flag, f.Session.Account.IsOrganizationAdmin));

            f.RaiseOrganizationAdmin(true);
            f.RaiseOrganizationAdmin(true);
            f.RaiseOrganizationAdmin(false);

            Assert.Equal([(true, true), (false, false)], seen);
        }
    }

    [Fact]
    public async Task OrganizationAdminPush_UpdatesAccount()
    {
        Fixture f = new();
        await using (f.Session.ConfigureAwait(true))
        {
            Assert.False(f.Session.Account.IsOrganizationAdmin);

            f.RaiseOrganizationAdmin(true);
            Assert.True(f.Session.Account.IsOrganizationAdmin);

            f.RaiseOrganizationAdmin(false);
            Assert.False(f.Session.Account.IsOrganizationAdmin);
        }
    }

    [Fact]
    public async Task RestoreLastSession_PinnedHost_ReturnsReconnectingSessionWithoutWaitingForTheNetwork()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // The local store opens under the per-user data directory; keep this test inside a temp directory.
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", _dataHome);
        SessionVaultKey key = SessionVaultKey.Create(ServerKey, "acme", s_member);
        InMemorySessionTokenVault vault = new();
        await vault.WriteAsync(new SessionVaultEntry(key, "127.0.0.1:1", "ws://127.0.0.1:1/ws/", s_organization, "Tôi", "me@example.test", "stored-token", 1)).ConfigureAwait(true);
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync("127.0.0.1:1", Arg.Any<CancellationToken>())
            .Returns(new KnownHostRecord("127.0.0.1:1", "ws://127.0.0.1:1/ws/", ServerKey.ToUpperInvariant(), DateTimeOffset.UnixEpoch));
        ServerConnectionGateway gateway = new(hosts, ServerConnectionGateway.CreateSocket, new FakeTimeProvider(), sessionVault: vault);

        IWorkspaceSession? restored = await gateway.RestoreLastSessionAsync().ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            Assert.Equal(WorkspaceConnectionState.Reconnecting, restored.ConnectionState);
            Assert.Empty(restored.Account.EffectivePermissions);
            Assert.Equal(s_member, restored.Account.MemberId);
        }

        Assert.NotNull(await vault.ReadAsync(key).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreLastSession_HostNotPinnedOrKeyDiffers_ReturnsNullAndDeletesOnlyThatEntry(bool pinnedWithOtherKey)
    {
        SessionVaultKey key = SessionVaultKey.Create(ServerKey, "acme", s_member);
        SessionVaultKey other = SessionVaultKey.Create(new string('b', 64), "acme", s_member);
        InMemorySessionTokenVault vault = new();
        await vault.WriteAsync(new SessionVaultEntry(key, "chat.example.test:443", s_server.WebSocketUrl, s_organization, "Tôi", "me@example.test", "stored-token", 9)).ConfigureAwait(true);
        await vault.WriteAsync(new SessionVaultEntry(other, "other.example.test:443", "wss://other.example.test/ws/", s_organization, "Tôi", "me@example.test", "other-token", 1)).ConfigureAwait(true);
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync("chat.example.test:443", Arg.Any<CancellationToken>())
            .Returns(pinnedWithOtherKey
                ? new KnownHostRecord("chat.example.test:443", s_server.WebSocketUrl, new string('c', 64), DateTimeOffset.UnixEpoch)
                : null);
        ServerConnectionGateway gateway = new(hosts, ServerConnectionGateway.CreateSocket, new FakeTimeProvider(), sessionVault: vault);

        IWorkspaceSession? restored = await gateway.RestoreLastSessionAsync().ConfigureAwait(true);

        Assert.Null(restored);
        Assert.Null(await vault.ReadAsync(key).ConfigureAwait(true));
        Assert.NotNull(await vault.ReadAsync(other).ConfigureAwait(true));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", _previousDataHome);
        if (Directory.Exists(_dataHome))
        {
            try
            {
                Directory.Delete(_dataHome, recursive: true);
            }
            catch (IOException)
            {
                // A still-closing store must not fail the test run.
            }
        }
    }

    [Fact]
    public async Task WithoutLifecycle_ConnectionStateIsConnected()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        SocketWorkspaceSession session = new(Account(), socket, localStore: MemoryStore.Open(ScopeKey));
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(WorkspaceConnectionState.Connected, session.ConnectionState);
            await session.SignOutAsync().ConfigureAwait(true);
            _ = await socket.DeviceSessions.DidNotReceive().SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    private static ServerAccountDescriptor Account()
        => new()
        {
            ScopeKey = ScopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = s_server.HostKey,
                WebSocketUrl = s_server.WebSocketUrl,
                ServerPublicKeyHex = ServerKey,
            },
            OrganizationId = s_organization,
            OrganizationName = "acme",
            OrganizationSlug = "acme",
            MemberId = s_member,
            DisplayName = "Tôi",
            EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };

    private sealed class Fixture
    {
        private Action<SessionRevokeReason>? _revoked;
        private Action<bool>? _organizationAdmin;
        private Action<string, Guid>? _organizationProfile;

        public Fixture(bool mustChangePassword = false)
        {
            this.Socket = Substitute.For<ISocketSession>();
            _ = this.Socket.IsNegotiated.Returns(true);
            _ = this.Socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
                .Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
            _ = this.Socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = this.Socket.DeviceSessions.SubscribeSessionRevoked(Arg.Do<Action<SessionRevokeReason>>(cb => _revoked = cb))
                .Returns(Substitute.For<IDisposable>());
            _ = this.Socket.Roles.SubscribeOrganizationAdminChanged(Arg.Do<Action<bool>>(cb => _organizationAdmin = cb))
                .Returns(Substitute.For<IDisposable>());
            _ = this.Socket.Settings.SubscribeOrganizationProfileChanged(Arg.Do<Action<string, Guid>>(cb => _organizationProfile = cb))
                .Returns(Substitute.For<IDisposable>());
            _ = this.Socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new SignInWithPasswordOutcome(
                    OpStatus.Ok,
                    IdentityAuthFailure.None,
                    "issued-token",
                    s_organization,
                    s_member,
                    Guid.CreateVersion7(),
                    "Tôi",
                    [],
                    false,
                    string.Empty));

            this.Vault = new InMemorySessionTokenVault();
            this.Key = SessionVaultKey.Create(ServerKey, "acme", s_member);
            this.Lifecycle = new SessionLifecycle(
                new SocketSessionTransport(this.Socket),
                this.Vault,
                s_server,
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero)),
                () => 0.5);
            this.Session = new SocketWorkspaceSession(
                Account(),
                this.Socket,
                localStore: MemoryStore.Open(ScopeKey),
                lifecycle: this.Lifecycle,
                mustChangePassword: mustChangePassword);
        }

        public ISocketSession Socket { get; }

        public InMemorySessionTokenVault Vault { get; }

        public SessionVaultKey Key { get; }

        public SessionLifecycle Lifecycle { get; }

        public SocketWorkspaceSession Session { get; }

        public async Task SignInAsync()
        {
            SessionSignInResult result = await this.Lifecycle.SignInAsync("acme", "me@example.test", "pw", "device").ConfigureAwait(true);
            Assert.Equal(SessionSignInStatus.SignedIn, result.Status);
        }

        public SessionVaultEntry Entry(string token)
            => new(this.Key, s_server.HostKey, s_server.WebSocketUrl, s_organization, "Tôi", "me@example.test", token, 1);

        public void RaiseOrganizationProfile(string name, Guid logoObjectId) => _organizationProfile!(name, logoObjectId);

        public void RaiseRevoked(SessionRevokeReason reason) => _revoked!(reason);

        public void RaiseOrganizationAdmin(bool isOrganizationAdmin) => _organizationAdmin!(isOrganizationAdmin);
    }
}
