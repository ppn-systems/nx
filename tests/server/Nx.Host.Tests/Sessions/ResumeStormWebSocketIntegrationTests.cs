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
using Nx.Handlers.Identity;
using Nx.Handlers.Session;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using ClientSignInOutcome = Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Sessions;

// Every test class that builds a host or resumes sessions is in the "NxHostWebSocket" collection, which xUnit runs
// serially, so swapping the static IdentityHandlers.ResumeGate here cannot throttle any other test; the original
// gate is restored in DisposeAsync.
[Collection("NxHostWebSocket")]
public sealed class ResumeStormWebSocketIntegrationTests : IAsyncLifetime
{
    // Failure-only cap: never reached when the test passes, so it is not a timing assumption; it must stay above the
    // client's 10 s per-request timeout (SocketSession.cs:30) so a lost reply surfaces as that request's own TimeoutException, not as this cap.
    private static readonly TimeSpan s_failureCap = TimeSpan.FromSeconds(60);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 15, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly GatedIdentityService _gated = new();
    private ResumeAdmissionGate? _savedGate;
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57362/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _savedGate = IdentityHandlers.ResumeGate;
        try
        {
            IdentityHandlers.ResumeGate = new ResumeAdmissionGate(maxConcurrent: 2, queueWait: TimeSpan.Zero, TimeProvider.System);

            _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-storm-" + Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(_tempDir);


            TestPbkdf2Config.EnsureFastIterations();
            _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
            {
                OrganizationSlug = "storm-organization",
                OrganizationName = "Storm Organization",
                OwnerEmail = "owner@storm.vn",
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
                    _gated.Inner = service;
                    IdentityServices identity = new()
                    {
                        Sessions = _gated,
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
        catch
        {
            IdentityHandlers.ResumeGate = _savedGate;
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        _ = _gated.ReleaseAll.TrySetResult();
        IdentityHandlers.ResumeGate = _savedGate ?? IdentityHandlers.ResumeGate;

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
    public async Task ConcurrentResumes_BeyondTheGateSize_AreRejectedFastWithRateLimited_ThenAllEventuallySucceed()
    {
        // 5, not 12: [PacketRateLimit(20, 10)] is a per-endpoint token bucket (burst 10) and every test client shares
        // 127.0.0.1; a larger wave made Nalix drop requests silently (no reply). This test sends exactly N + (N - 2) = 8 requests.
        const int N = 5;
        List<(string Token, Guid DeviceId)> members = await this.PrepareMembersAsync(N).ConfigureAwait(true);

        SocketSession[] clients = new SocketSession[N];
        try
        {
            for (int i = 0; i < N; i++)
            {
                clients[i] = this.CreateClient();
                Assert.True((await clients[i].ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            }

            List<(int Index, Task<SessionAuthOutcome> Task)> pending = [];
            for (int i = 0; i < N; i++)
            {
                pending.Add((i, ResumeAsync(clients[i], i, "first wave", members[i].Token, members[i].DeviceId)));
            }

            // Two resumes are inside the service: the gate is full.
            await _gated.Started.Task.WaitAsync(s_failureCap).ConfigureAwait(true);

            // The three surplus requests are rejected while ReleaseAll is still unset (zero gate wait).
            List<int> rejectedIndexes = [];
            List<SessionAuthOutcome> rejected = [];
            for (int r = 0; r < N - 2; r++)
            {
                Task<SessionAuthOutcome> done = await Task.WhenAny(pending.ConvertAll(p => p.Task)).WaitAsync(s_failureCap).ConfigureAwait(true);
                int at = pending.FindIndex(p => ReferenceEquals(p.Task, done));
                SessionAuthOutcome outcome = await done.ConfigureAwait(true);
                Assert.Equal(OpStatus.RateLimited, outcome.Status);
                Assert.Equal(IdentityAuthFailure.RateLimited, outcome.Failure);
                Assert.True(string.IsNullOrEmpty(outcome.RotatedSessionToken));
                rejectedIndexes.Add(pending[at].Index);
                rejected.Add(outcome);
                pending.RemoveAt(at);
            }

            Assert.Contains(rejected, o => o.Failure == IdentityAuthFailure.RateLimited && string.IsNullOrEmpty(o.RotatedSessionToken));

            _ = _gated.ReleaseAll.TrySetResult();

            List<SessionAuthOutcome> outcomes = [];
            foreach ((int _, Task<SessionAuthOutcome> task) in pending)
            {
                outcomes.Add(await task.WaitAsync(s_failureCap).ConfigureAwait(true));
            }

            // Replies are sent after the gate slot is released, so the gate is provably free here.
            Assert.Equal(2, IdentityHandlers.ResumeGate.Available);

            // Retry the rejected clients strictly one at a time: no contention, so none can be rejected.
            foreach (int index in rejectedIndexes)
            {
                outcomes.Add(await ResumeAsync(clients[index], index, "retry", members[index].Token, members[index].DeviceId).ConfigureAwait(true));
            }

            Assert.Equal(N, outcomes.Count);
            Assert.All(outcomes, o =>
            {
                Assert.Equal(OpStatus.Ok, o.Status);
                Assert.False(string.IsNullOrEmpty(o.RotatedSessionToken));
            });
            Assert.Equal(2, _gated.MaxInFlight);
            Assert.Equal(N, _gated.Calls);
        }
        finally
        {
            _ = _gated.ReleaseAll.TrySetResult();
            foreach (SocketSession? client in clients)
            {
                if (client is not null)
                {
                    await client.DisposeAsync().ConfigureAwait(true);
                }
            }
        }
    }

    [Fact]
    public async Task RejectedResume_DoesNotRotateTheToken_SoTheSameTokenResumesAfterwards()
    {
        List<(string Token, Guid DeviceId)> members = await this.PrepareMembersAsync(3).ConfigureAwait(true);
        SocketSession a = this.CreateClient();
        SocketSession b = this.CreateClient();
        SocketSession c = this.CreateClient();
        try
        {
            Assert.True((await a.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.True((await b.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.True((await c.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            Task<SessionAuthOutcome> holdA = a.DeviceSessions.AuthenticateSessionAsync(members[0].Token, members[0].DeviceId);
            Task<SessionAuthOutcome> holdB = b.DeviceSessions.AuthenticateSessionAsync(members[1].Token, members[1].DeviceId);
            await _gated.Started.Task.WaitAsync(s_failureCap).ConfigureAwait(true);
            Assert.Equal(2, _gated.Calls);

            SessionAuthOutcome rejected = await c.DeviceSessions.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.RateLimited, rejected.Status);
            Assert.Equal(IdentityAuthFailure.RateLimited, rejected.Failure);
            Assert.True(string.IsNullOrEmpty(rejected.RotatedSessionToken));
            Assert.Equal(2, _gated.Calls); // the service was not called for the rejected resume

            _ = _gated.ReleaseAll.TrySetResult();
            Assert.Equal(OpStatus.Ok, (await holdA.WaitAsync(s_failureCap).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Ok, (await holdB.WaitAsync(s_failureCap).ConfigureAwait(true)).Status);

            // The rejection did not rotate: the original token still resumes.
            SessionAuthOutcome retry = await c.DeviceSessions.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, retry.Status);
            Assert.False(string.IsNullOrEmpty(retry.RotatedSessionToken));
        }
        finally
        {
            _ = _gated.ReleaseAll.TrySetResult();
            await a.DisposeAsync().ConfigureAwait(true);
            await b.DisposeAsync().ConfigureAwait(true);
            await c.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DuplicateResumeOnABoundConnection_ReturnsConflict_WithoutTakingAGateSlot()
    {
        List<(string Token, Guid DeviceId)> members = await this.PrepareMembersAsync(3).ConfigureAwait(true);
        SocketSession a = this.CreateClient();
        SocketSession b = this.CreateClient();
        SocketSession bound = this.CreateClient();
        try
        {
            Assert.True((await a.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.True((await b.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.True((await bound.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            // Bind a connection through password sign-in (not gated) before saturating the gate.
            ClientSignInOutcome signIn = await bound
                .DeviceSessions.SignInWithPasswordAsync("storm-organization", "owner@storm.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            Task<SessionAuthOutcome> holdA = a.DeviceSessions.AuthenticateSessionAsync(members[0].Token, members[0].DeviceId);
            Task<SessionAuthOutcome> holdB = b.DeviceSessions.AuthenticateSessionAsync(members[1].Token, members[1].DeviceId);
            await _gated.Started.Task.WaitAsync(s_failureCap).ConfigureAwait(true);

            SessionAuthOutcome duplicate = await bound.DeviceSessions.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Conflict, duplicate.Status);
            Assert.Equal(2, _gated.Calls);

            _ = _gated.ReleaseAll.TrySetResult();
            _ = await holdA.WaitAsync(s_failureCap).ConfigureAwait(true);
            _ = await holdB.WaitAsync(s_failureCap).ConfigureAwait(true);
        }
        finally
        {
            _ = _gated.ReleaseAll.TrySetResult();
            await a.DisposeAsync().ConfigureAwait(true);
            await b.DisposeAsync().ConfigureAwait(true);
            await bound.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task<List<(string Token, Guid DeviceId)>> PrepareMembersAsync(int count)
    {
        List<(string Token, Guid DeviceId)> result = [];
        SocketSession owner = this.CreateClient();
        try
        {
            Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
            ClientSignInOutcome ownerSignIn = await owner
                .DeviceSessions.SignInWithPasswordAsync("storm-organization", "owner@storm.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, ownerSignIn.Status);

            for (int i = 0; i < count; i++)
            {
                string email = $"member{i}@storm.vn";
                (OpStatus provStatus, _, _) = await owner
                    .Members.ProvisionMemberAsync(email, $"Member {i}", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                    .ConfigureAwait(false);
                Assert.Equal(OpStatus.Ok, provStatus);

                SocketSession client = this.CreateClient();
                try
                {
                    Guid deviceId = Guid.NewGuid();
                    Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
                    ClientSignInOutcome signIn = await client
                        .DeviceSessions.SignInWithPasswordAsync("storm-organization", email, "Temp-Password-123!", deviceId, "Phone")
                        .ConfigureAwait(false);
                    Assert.Equal(OpStatus.Ok, signIn.Status);
                    result.Add((signIn.SessionToken, deviceId));
                }
                finally
                {
                    await client.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(false);
        }

        return result;
    }

    private static async Task<SessionAuthOutcome> ResumeAsync(SocketSession client, int index, string phase, string token, Guid deviceId)
    {
        try
        {
            return await client.DeviceSessions.AuthenticateSessionAsync(token, deviceId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"client {index} {phase}: no reply within the client request timeout", ex);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-storm",
        });

    /// <summary>Forwards to the real service; <c>AuthenticateSessionAsync</c> is observable and blocked until <see cref="ReleaseAll"/>.</summary>
    private sealed class GatedIdentityService : IIdentitySessionService
    {
        private int _inFlight;
        private int _maxInFlight;
        private int _calls;

        public IIdentitySessionService Inner { get; set; } = null!;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseAll { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int MaxInFlight => Volatile.Read(ref _maxInFlight);

        public int Calls => Volatile.Read(ref _calls);

        public async Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(string sessionToken, Guid deviceId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _calls);
            int now = Interlocked.Increment(ref _inFlight);
            int seen;
            do
            {
                seen = Volatile.Read(ref _maxInFlight);
            }
            while (now > seen && Interlocked.CompareExchange(ref _maxInFlight, now, seen) != seen);

            if (now >= 2)
            {
                _ = this.Started.TrySetResult();
            }

            try
            {
                await this.ReleaseAll.Task.ConfigureAwait(false);
                return await this.Inner.AuthenticateSessionAsync(sessionToken, deviceId, ct).ConfigureAwait(false);
            }
            finally
            {
                _ = Interlocked.Decrement(ref _inFlight);
            }
        }

        public Task<Nx.Abstractions.Identity.Sessions.SignInWithPasswordOutcome> SignInWithPasswordAsync(SignInWithPasswordCommand command, CancellationToken ct = default)
            => this.Inner.SignInWithPasswordAsync(command, ct);

        public Task SignOutAsync(RequestContext context, bool allDevices, CancellationToken ct = default)
            => this.Inner.SignOutAsync(context, allDevices, ct);

        public Task<OpStatus> RevokeDeviceSessionAsync(RequestContext context, MemberId targetMemberId, DeviceSessionId targetSessionId, CancellationToken ct = default)
            => this.Inner.RevokeDeviceSessionAsync(context, targetMemberId, targetSessionId, ct);
    }
}
