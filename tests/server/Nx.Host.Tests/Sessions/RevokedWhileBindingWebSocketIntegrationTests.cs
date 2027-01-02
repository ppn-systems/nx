// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Sessions;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Xunit;
using ClientSignInOutcome = Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome;
using ServiceSignInOutcome = Nx.Abstractions.Identity.Sessions.SignInWithPasswordOutcome;

namespace Nx.Host.Tests.Sessions;

/// <summary>
/// Something ends or changes a session after it was committed and before its connection is bound. The service double holds
/// the handler there, inside the authentication gate, until the change has run to its end.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class RevokedWhileBindingWebSocketIntegrationTests : IAsyncLifetime
{
    // Failure-only cap on waits for a signal.
    private static readonly TimeSpan s_failureCap = TimeSpan.FromSeconds(30);

    private const string MemberEmail = "member@race.vn";
    private const string MemberPassword = "Temp-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly HoldingIdentityService _held = new();
    private readonly List<SocketSession> _clients = [];
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57363/ws/");
    private string _serverPublicKeyHex = string.Empty;

    /// <summary>What ends the session while it is being bound.</summary>
    public enum Ending
    {
        Disable,
        PasswordReset,
        DeviceRevoked,
    }

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-race-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "race-organization",
            OrganizationName = "Race Organization",
            OwnerEmail = "owner@race.vn",
            OwnerDisplayName = "Admin Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();
        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime.Publisher, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime.Publisher, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _store);
                _held.Inner = service;
                IdentityServices identity = new()
                {
                    Sessions = _held,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    MemberAdmin = new MemberAdminService(
                        _store,
                        _store,
                        _store,
                        new MemberPermissionResolver(_store, _store, _store, realtime.Publisher, _time),
                        realtime.Publisher,
                        _time,
                        new InMemoryPushDeviceRegistry(),
                        new InMemoryDataSubjectStore(), _store),
                };
            })).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        _held.Release();
        foreach (SocketSession client in _clients)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }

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

    [Theory]
    [InlineData(Ending.Disable, SessionRevokeReason.AccountDisabled)]
    [InlineData(Ending.PasswordReset, SessionRevokeReason.AdminRevoked)]
    [InlineData(Ending.DeviceRevoked, SessionRevokeReason.AdminRevoked)]
    public async Task SignIn_SessionEndedBeforeTheBind_IsRefusedWithTheRevokedNoticeAndClosed(Ending ending, SessionRevokeReason reason)
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        Guid memberId = await ProvisionAsync(owner, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        SocketSession victim = await this.ConnectAsync().ConfigureAwait(true);
        TaskCompletionSource<SessionRevokeReason> notice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = victim.DeviceSessions.SubscribeSessionRevoked(r => notice.TrySetResult(r));

        _held.HoldNext();
        Task<ClientSignInOutcome> signIn = victim.DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, Guid.NewGuid(), "Phone");
        Guid sessionId = await _held.Committed.WaitAsync(s_failureCap).ConfigureAwait(true);
        await EndAsync(owner, ending, memberId, sessionId).ConfigureAwait(true);
        _held.Release();
        ClientSignInOutcome outcome = await signIn.WaitAsync(s_failureCap).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, outcome.Status);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        Assert.True(string.IsNullOrEmpty(outcome.SessionToken));
        Assert.Equal(Guid.Empty, outcome.DeviceSessionId);
        Assert.Equal(reason, await notice.Task.WaitAsync(s_failureCap).ConfigureAwait(true));
        AssertClosed(victim);
    }

    [Theory]
    [InlineData(Ending.Disable, SessionRevokeReason.AccountDisabled)]
    [InlineData(Ending.PasswordReset, SessionRevokeReason.AdminRevoked)]
    [InlineData(Ending.DeviceRevoked, SessionRevokeReason.AdminRevoked)]
    public async Task Resume_SessionEndedBeforeTheBind_IsRefusedWithTheRevokedNoticeAndClosed(Ending ending, SessionRevokeReason reason)
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        Guid memberId = await ProvisionAsync(owner, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        Guid deviceId = Guid.NewGuid();
        (string token, Guid sessionId) = await this.SignInMemberAsync(deviceId).ConfigureAwait(true);
        SocketSession victim = await this.ConnectAsync().ConfigureAwait(true);
        TaskCompletionSource<SessionRevokeReason> notice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = victim.DeviceSessions.SubscribeSessionRevoked(r => notice.TrySetResult(r));

        _held.HoldNext();
        Task<SessionAuthOutcome> resume = victim.DeviceSessions.AuthenticateSessionAsync(token, deviceId);
        Assert.Equal(sessionId, await _held.Committed.WaitAsync(s_failureCap).ConfigureAwait(true));
        await EndAsync(owner, ending, memberId, sessionId).ConfigureAwait(true);
        _held.Release();
        SessionAuthOutcome outcome = await resume.WaitAsync(s_failureCap).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, outcome.Status);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        Assert.True(string.IsNullOrEmpty(outcome.RotatedSessionToken));
        Assert.Equal(Guid.Empty, outcome.DeviceSessionId);
        Assert.Equal(reason, await notice.Task.WaitAsync(s_failureCap).ConfigureAwait(true));
        AssertClosed(victim);
    }

    [Fact]
    public async Task SignIn_AllDevicesSignedOutBeforeTheBind_IsRefused_AndASignInBegunAfterStaysLive()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        _ = await ProvisionAsync(owner, SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        SocketSession other = await this.ConnectAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await other.DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, Guid.NewGuid(), "Desktop").ConfigureAwait(true)).Status);
        SocketSession victim = await this.ConnectAsync().ConfigureAwait(true);
        TaskCompletionSource<SessionRevokeReason> notice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = victim.DeviceSessions.SubscribeSessionRevoked(r => notice.TrySetResult(r));

        _held.HoldNext();
        Task<ClientSignInOutcome> signIn = victim.DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, Guid.NewGuid(), "Phone");
        _ = await _held.Committed.WaitAsync(s_failureCap).ConfigureAwait(true);
        // Signing out every device closes the caller too, possibly before its reply: the push it receives says it ran.
        TaskCompletionSource signedOut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable otherSubscription = other.DeviceSessions.SubscribeSessionRevoked(_ => signedOut.TrySetResult());
        Task<OpStatus> signOut = other.DeviceSessions.SignOutSessionAsync(allDevices: true);
        await signedOut.Task.WaitAsync(s_failureCap).ConfigureAwait(true);
        _held.Release();
        ClientSignInOutcome outcome = await signIn.WaitAsync(s_failureCap).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, outcome.Status);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        Assert.True(string.IsNullOrEmpty(outcome.SessionToken));
        Assert.Equal(SessionRevokeReason.UserSignOut, await notice.Task.WaitAsync(s_failureCap).ConfigureAwait(true));
        AssertClosed(victim);
        _ = await Task.WhenAny(signOut).WaitAsync(s_failureCap).ConfigureAwait(true);
        _ = signOut.Exception;

        SocketSession again = await this.ConnectAsync().ConfigureAwait(true);
        ClientSignInOutcome fresh = await again.DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, Guid.NewGuid(), "Phone").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, fresh.Status);
        // An authenticated request on the new connection is answered.
        (OpStatus status, _) = await again.DeviceSessions.ListMemberDeviceSessionsAsync(fresh.MemberId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task SignIn_RoleTakenAwayBeforeTheBind_BindsAndRepliesWithTheNewPermissions()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        Guid memberId = await ProvisionAsync(owner, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        SocketSession victim = await this.ConnectAsync().ConfigureAwait(true);

        _held.HoldNext();
        Task<ClientSignInOutcome> signIn = victim.DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, Guid.NewGuid(), "Phone");
        _ = await _held.Committed.WaitAsync(s_failureCap).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await owner.Roles.SetMemberRolesAsync(memberId, [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)], [RoleGrantWire.Permanent(SystemRoleCatalog.AdminSlug)]).ConfigureAwait(true));
        _held.Release();
        ClientSignInOutcome outcome = await signIn.WaitAsync(s_failureCap).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.False(outcome.IsOrganizationAdmin);
        // The connection itself lost the role too: an admin request is refused.
        (OpStatus status, _) = await victim.Members.ListMembersForAdminAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, status);
    }

    private static async Task EndAsync(SocketSession owner, Ending ending, Guid memberId, Guid sessionId)
    {
        Task<OpStatus> change = ending switch
        {
            Ending.Disable => owner.Members.SetMemberDisabledAsync(memberId, disabled: true),
            Ending.PasswordReset => StatusOfAsync(owner.Members.ResetMemberPasswordAsync(memberId, "Reset-Password-456!")),
            Ending.DeviceRevoked => owner.DeviceSessions.RevokeDeviceSessionAsync(memberId, sessionId),
            _ => throw new ArgumentOutOfRangeException(nameof(ending)),
        };

        // Completes while the other connection still holds its authentication gate.
        Assert.Equal(OpStatus.Ok, await change.WaitAsync(s_failureCap).ConfigureAwait(false));
    }

    private static async Task<OpStatus> StatusOfAsync(Task<PasswordWriteSnapshot> write)
        => (await write.ConfigureAwait(false)).Status;

    // The server closes after its reply, so the close is awaited, up to the failure cap.
    private static void AssertClosed(SocketSession client)
        => Assert.True(SpinWait.SpinUntil(() => !client.IsNegotiated, s_failureCap));

    private static async Task<Guid> ProvisionAsync(SocketSession owner, string roleSlug)
    {
        (OpStatus status, Guid memberId, _) = await owner
            .Members.ProvisionMemberAsync(MemberEmail, "Member", MemberPassword, mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(roleSlug)])
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return memberId;
    }

    private async Task<SocketSession> ConnectAsync()
    {
        SocketSession client = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-race",
        });
        _clients.Add(client);
        Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        return client;
    }

    private async Task<SocketSession> SignInOwnerAsync()
    {
        SocketSession owner = await this.ConnectAsync().ConfigureAwait(false);
        ClientSignInOutcome outcome = await owner
            .DeviceSessions.SignInWithPasswordAsync("race-organization", "owner@race.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return owner;
    }

    private async Task<(string Token, Guid SessionId)> SignInMemberAsync(Guid deviceId)
    {
        SocketSession client = await this.ConnectAsync().ConfigureAwait(false);
        ClientSignInOutcome outcome = await client
            .DeviceSessions.SignInWithPasswordAsync("race-organization", MemberEmail, MemberPassword, deviceId, "Phone")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return (outcome.SessionToken, outcome.DeviceSessionId);
    }

    /// <summary>Forwards to the real service and, once armed, holds the next successful answer after its commit.</summary>
    private sealed class HoldingIdentityService : IIdentitySessionService
    {
        private readonly TaskCompletionSource<Guid> _committed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;

        public IIdentitySessionService Inner { get; set; } = null!;

        /// <summary>Completes with the session id of the held answer.</summary>
        public Task<Guid> Committed => _committed.Task;

        public void HoldNext() => Volatile.Write(ref _armed, 1);

        public void Release() => _ = _release.TrySetResult();

        public async Task<ServiceSignInOutcome> SignInWithPasswordAsync(SignInWithPasswordCommand command, CancellationToken ct = default)
        {
            ServiceSignInOutcome outcome = await this.Inner.SignInWithPasswordAsync(command, ct).ConfigureAwait(false);
            await this.HoldAsync(outcome.DeviceSessionId).ConfigureAwait(false);
            return outcome;
        }

        public async Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(string sessionToken, Guid deviceId, CancellationToken ct = default)
        {
            AuthenticateSessionOutcome outcome = await this.Inner.AuthenticateSessionAsync(sessionToken, deviceId, ct).ConfigureAwait(false);
            await this.HoldAsync(outcome.DeviceSessionId).ConfigureAwait(false);
            return outcome;
        }

        public Task SignOutAsync(RequestContext context, bool allDevices, CancellationToken ct = default)
            => this.Inner.SignOutAsync(context, allDevices, ct);

        public Task<OpStatus> RevokeDeviceSessionAsync(RequestContext context, MemberId targetMemberId, DeviceSessionId targetSessionId, CancellationToken ct = default)
            => this.Inner.RevokeDeviceSessionAsync(context, targetMemberId, targetSessionId, ct);

        private async Task HoldAsync(DeviceSessionId sessionId)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                _ = _committed.TrySetResult(sessionId.Value);
                await _release.Task.ConfigureAwait(false);
            }
        }
    }
}
