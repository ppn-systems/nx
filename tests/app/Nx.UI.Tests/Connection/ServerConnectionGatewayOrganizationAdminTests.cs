// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform.Vault;
using Nx.Shell.Services.Connection;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>The gateway maps the server-computed organization Admin/Owner flag on sign-in and on resume.</summary>
// Sets something the whole process shares: the "Headless" collection runs while no other test does.
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class ServerConnectionGatewayOrganizationAdminTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string HostKey = "chat.example.test:443";
    private const string Url = "wss://chat.example.test/ws/";
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private readonly string? _previousDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    private readonly string _dataHome = Path.Combine(Path.GetTempPath(), "nx-gateway-admin-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignInWithPasswordAsync_MapsOrganizationAdminFlagToAccount(bool flag)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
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
                string.Empty,
                IsOrganizationAdmin: flag));
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => socket, new FakeTimeProvider(), sessionVault: new InMemorySessionTokenVault());
        PinnedServerEndpoint server = new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };

        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        IWorkspaceSession session = outcome.Session!;
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(flag, session.Account.IsOrganizationAdmin);
        }
    }

    [Theory]
    [InlineData("Trường Lê Lợi", "Trường Lê Lợi")]
    [InlineData("", "acme")]
    public async Task SignInWithPasswordAsync_ShowsTheOrganizationName_AndTheSlugWithoutOne(string sent, string shown)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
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
                string.Empty)
            {
                OrganizationName = sent,
            });
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => socket, new FakeTimeProvider(), sessionVault: new InMemorySessionTokenVault());
        PinnedServerEndpoint server = new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };

        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);

        IWorkspaceSession session = outcome.Session!;
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(shown, session.Account.OrganizationName);
            Assert.Equal("acme", session.Account.OrganizationSlug);
        }
    }

    [Theory]
    [InlineData("Trường Lê Lợi", "Trường Lê Lợi")]
    [InlineData(null, "acme")]
    public async Task RestoreLastSessionAsync_BeforeAnyConnection_ShowsTheStoredName_AndTheSlugForAnOlderEntry(string? stored, string shown)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid logo = Guid.CreateVersion7();
        IWorkspaceSession? restored = await this.RestoreAsync(gate, stored, logo).ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            Assert.Equal(shown, restored.Account.OrganizationName);
            Assert.Equal(logo, restored.Account.OrganizationLogoObjectId);
            _ = gate.TrySetCanceled();
        }
    }

    [Fact]
    public async Task RestoreLastSessionAsync_BeforeAuthentication_AccountIsNotOrganizationAdmin()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IWorkspaceSession? restored = await this.RestoreAsync(gate).ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            Assert.False(restored.Account.IsOrganizationAdmin);
            _ = gate.TrySetCanceled();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreLastSessionAsync_AfterAuthentication_AppliesServerFlag(bool flag)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IWorkspaceSession? restored = await this.RestoreAsync(gate).ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            // A restored session starts fail closed (empty grants), so the first authenticated reply must carry a
            // real grant change for the permissions event to be a legitimate completion signal. ConnectionStateChanged
            // is not usable here: SessionLifecycle publishes Connected before Authenticated, i.e. before Account is replaced.
            TaskCompletionSource authenticated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            restored.OmnichannelPermissionsChanged += _ => authenticated.TrySetResult();

            gate.SetResult(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "rotated",
                s_organization,
                s_member,
                Guid.CreateVersion7(),
                "Tôi",
                [OmnichannelPermissions.Read],
                IsOrganizationAdmin: flag));
            await authenticated.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(flag, restored.Account.IsOrganizationAdmin);
            Assert.True(restored.OmnichannelPermissions.CanRead);
        }
    }

    [Fact]
    public async Task RestoreSessionAsync_RestoresTheNewestAccountOfThatOrganization()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        InMemorySessionTokenVault vault = new();
        await vault.WriteAsync(StoredEntry("older", s_organization, 1)).ConfigureAwait(true);
        await vault.WriteAsync(StoredEntry("newer", s_organization, 2)).ConfigureAwait(true);
        await vault.WriteAsync(StoredEntry("elsewhere", Guid.CreateVersion7(), 3)).ConfigureAwait(true);
        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ServerConnectionGateway gateway = PinnedGateway(vault, ServerKey, gate);

        IWorkspaceSession? restored = await gateway.RestoreSessionAsync(s_organization).ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            Assert.Equal("newer", restored.Account.OrganizationSlug);
            Assert.Equal(s_organization, restored.Account.OrganizationId);

            // Closing waits for the sign-in that resumes, so it has to end.
            _ = gate.TrySetCanceled();
        }

        Assert.Null(await gateway.RestoreSessionAsync(Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task EveryStoredAccountOfAFileVault_IsListedByUse_RestoredOnce_AndNoneDeleted()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        string path = Path.Combine(this._dataHome, "vault", "sessions.bin");
        SessionVaultEntry[] entries =
        [
            StoredEntry("middle", s_organization, 2),
            StoredEntry("newest", s_organization, 3),
            StoredEntry("oldest", Guid.CreateVersion7(), 1),
        ];
        entries = [.. entries.Select(static (entry, i) => entry with { Key = SessionVaultKey.Create(ServerKey, entry.Key.OrganizationSlug, Guid.CreateVersion7()) })];
        // The same account stored under a second spelling of its organization is one account.
        entries = [.. entries, entries[2] with { Key = SessionVaultKey.Create(ServerKey, "oldest-again", entries[2].Key.MemberId), LastUsedAtUnixMs = 0 }];
        FileSessionTokenVault vault = new(path);
        foreach (SessionVaultEntry entry in entries)
        {
            await vault.WriteAsync(entry).ConfigureAwait(true);
        }

        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int sockets = 0;
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);
        // Each restored session connects in a loop of its own, on a pool thread that may start late.
        TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int connects = 0;
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (Interlocked.Increment(ref connects) == 3)
            {
                _ = connected.TrySetResult();
            }

            return new WireHelloOutcome(WireHelloStatus.Ok, 0);
        });
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync(HostKey, Arg.Any<CancellationToken>())
            .Returns(new KnownHostRecord(HostKey, Url, ServerKey, DateTimeOffset.UnixEpoch));
        ServerConnectionGateway gateway = new(
            hosts,
            (_, _) =>
            {
                sockets++;
                return socket;
            },
            new FakeTimeProvider(),
            sessionVault: new FileSessionTokenVault(path));

        IReadOnlyList<string> accounts = await gateway.ListStoredAccountsAsync().ConfigureAwait(true);
        List<IWorkspaceSession> restored = [];
        foreach (string scopeKey in accounts)
        {
            IWorkspaceSession? session = (await gateway.RestoreAccountAsync(scopeKey).ConfigureAwait(true)).Session;
            Assert.NotNull(session);
            Assert.Equal(scopeKey, session.Account.ScopeKey);
            restored.Add(session);
        }

        Assert.Equal(["newest", "middle", "oldest"], restored.Select(static session => session.Account.OrganizationSlug));
        Assert.Equal(AccountRestoreStatus.Fault, (await gateway.RestoreAccountAsync(accounts[0]).ConfigureAwait(true)).Status);
        Assert.Equal(AccountRestoreStatus.NoStoredSignIn, (await gateway.RestoreAccountAsync("no-such-account").ConfigureAwait(true)).Status);
        Assert.Equal(4, sockets);
        Assert.Equal(4, (await new FileSessionTokenVault(path).ReadAllAsync().ConfigureAwait(true)).Count);

        // Closing ends a loop that has not connected yet, so all three are awaited first.
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        // Closing waits for the sign-in that resumes, so it has to end.
        _ = gate.TrySetCanceled();
        foreach (IWorkspaceSession session in restored)
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }

        _ = await socket.Received(3).ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RestoreSessionAsync_RemovesAnEntryWhoseHostIsNotPinnedWithTheSameKey()
    {
        InMemorySessionTokenVault vault = new();
        SessionVaultEntry entry = StoredEntry("acme", s_organization, 1);
        SessionVaultEntry other = StoredEntry("elsewhere", Guid.CreateVersion7(), 2);
        await vault.WriteAsync(entry).ConfigureAwait(true);
        await vault.WriteAsync(other).ConfigureAwait(true);
        ServerConnectionGateway gateway = PinnedGateway(vault, new string('b', 64), new TaskCompletionSource<SessionAuthOutcome>());

        Assert.Null(await gateway.RestoreSessionAsync(s_organization).ConfigureAwait(true));

        Assert.Null(await vault.ReadAsync(entry.Key).ConfigureAwait(true));
        Assert.Equal(other, await vault.ReadAsync(other.Key).ConfigureAwait(true));
    }

    [Fact]
    public async Task RestoreSessionAsync_OfAnAccountThatSignedInMeanwhile_GivesNothingAndKeepsItsPrivacyClient()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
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
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync(HostKey, Arg.Any<CancellationToken>())
            .Returns(new KnownHostRecord(HostKey, Url, ServerKey, DateTimeOffset.UnixEpoch));
        InMemorySessionTokenVault vault = new();
        ServerConnectionGateway gateway = new(hosts, (_, _) => socket, new FakeTimeProvider(), sessionVault: vault);
        PinnedServerEndpoint server = new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };
        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);
        IWorkspaceSession fresh = outcome.Session!;
        await using (fresh.ConfigureAwait(true))
        {
            IPrivacyNoticeClient? client = gateway.Find(fresh.Account.ScopeKey);

            Assert.Null(await gateway.RestoreSessionAsync(s_organization).ConfigureAwait(true));

            Assert.NotNull(client);
            Assert.Same(client, gateway.Find(fresh.Account.ScopeKey));
            Assert.NotNull(await vault.ReadMostRecentOfOrganizationAsync(s_organization).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SignInWithPasswordAsync_WithATemporaryPassword_GivesASessionThatMustChangeIt()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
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
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => socket, new FakeTimeProvider(), sessionVault: new InMemorySessionTokenVault());
        PinnedServerEndpoint server = new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };

        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);

        IWorkspaceSession session = outcome.Session!;
        await using (session.ConfigureAwait(true))
        {
            Assert.True(session.IsPasswordChangeRequired);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreLastSessionAsync_BeforeAnyConnection_KeepsTheStoredPasswordRequirement(bool mustChangePassword)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        TaskCompletionSource<SessionAuthOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IWorkspaceSession? restored = await this.RestoreAsync(gate, mustChangePassword: mustChangePassword).ConfigureAwait(true);

        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            bool required = restored.IsPasswordChangeRequired;

            // Closing waits for the sign-in that resumes, so it has to end before anything can fail.
            _ = gate.TrySetCanceled();
            Assert.Equal(mustChangePassword, required);
        }
    }

    private static SessionVaultEntry StoredEntry(string slug, Guid organizationId, long lastUsed)
        => new(SessionVaultKey.Create(ServerKey, slug, s_member), HostKey, Url, organizationId, "Tôi", "me@example.test", "stored-token", lastUsed);

    private static ServerConnectionGateway PinnedGateway(InMemorySessionTokenVault vault, string pinnedKey, TaskCompletionSource<SessionAuthOutcome> gate)
    {
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync(HostKey, Arg.Any<CancellationToken>())
            .Returns(new KnownHostRecord(HostKey, Url, pinnedKey, DateTimeOffset.UnixEpoch));
        return new ServerConnectionGateway(hosts, (_, _) => socket, new FakeTimeProvider(), sessionVault: vault);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._previousDataHome);
        if (Directory.Exists(_dataHome))
        {
            try
            {
                Directory.Delete(_dataHome, recursive: true);
            }
            catch (IOException)
            {
                // A still-closing SQLite handle must not fail the test run.
            }
        }
    }

    private static ISocketSession NewSocket()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.IsNegotiated.Returns(true);
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        return socket;
    }

    private async Task<IWorkspaceSession?> RestoreAsync(
        TaskCompletionSource<SessionAuthOutcome> gate,
        string? organizationName = null,
        Guid logoObjectId = default,
        bool mustChangePassword = false)
    {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", this._dataHome);
        ISocketSession socket = NewSocket();
        _ = socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);
        InMemorySessionTokenVault vault = new();
        SessionVaultKey key = SessionVaultKey.Create(ServerKey, "acme", s_member);
        await vault.WriteAsync(new SessionVaultEntry(key, HostKey, Url, s_organization, "Tôi", "me@example.test", "stored-token", 1)
        {
            OrganizationName = organizationName,
            OrganizationLogoObjectId = logoObjectId,
            MustChangePassword = mustChangePassword,
        }).ConfigureAwait(true);
        IKnownHostStore hosts = Substitute.For<IKnownHostStore>();
        _ = hosts.GetAsync(HostKey, Arg.Any<CancellationToken>())
            .Returns(new KnownHostRecord(HostKey, Url, ServerKey, DateTimeOffset.UnixEpoch));
        ServerConnectionGateway gateway = new(hosts, (_, _) => socket, new FakeTimeProvider(), sessionVault: vault);
        return await gateway.RestoreLastSessionAsync().ConfigureAwait(true);
    }
}
