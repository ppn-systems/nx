// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Identity;
using Nx.Handlers.Session;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Identity;
using ClientSignInOutcome = Nx.Socket.Identity.SignInWithPasswordOutcome;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

// Every test class that builds a host or resumes sessions is in the "NxHostWebSocket" collection, which xUnit runs
// serially, so swapping the static IdentityHandlers.ResumeGate here cannot throttle any other test; the original
// gate is restored in DisposeAsync.
[Collection("NxHostWebSocket")]
public sealed class ResumeStormWebSocketIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_hangGuard = TimeSpan.FromSeconds(10);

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

            ushort port = AllocateFreeTcpPort();
            _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

            TestPbkdf2Config.EnsureFastIterations();
            _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
            {
                OrganizationSlug = "storm-org",
                OrganizationName = "Storm Org",
                OwnerEmail = "owner@storm.vn",
                OwnerDisplayName = "Admin Owner",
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
                        NullLogger<IdentitySessionService>.Instance);
                    _gated.Inner = service;
                    return (_gated, rbac, authThrottle.ClearConnection);
                },
                memberAdminFactory: realtime => new MemberAdminService(
                    _store,
                    _store,
                    _store,
                    new MemberPermissionResolver(_store, _store, _store, realtime, _time),
                    realtime,
                    _time));

            await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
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
        // 127.0.0.1; a larger simultaneous wave made Nalix drop requests silently (no reply), which is not what this test pins.
        const int N = 5;
        List<(string Token, Guid DeviceId)> members = await this.PrepareMembersAsync(N).ConfigureAwait(true);

        int rateLimitedCount = 0;
        TaskCompletionSource firstRejection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentBag<SessionAuthOutcome> rejected = [];
        using SemaphoreSlim retryTurn = new(1, 1); // rejected clients retry one at a time, like jittered reconnects, instead of spinning
        SocketSession[] clients = new SocketSession[N];
        try
        {
            for (int i = 0; i < N; i++)
            {
                clients[i] = this.CreateClient();
                Assert.True((await clients[i].ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            }

            Task<SessionAuthOutcome>[] resumes = new Task<SessionAuthOutcome>[N];
            for (int i = 0; i < N; i++)
            {
                SocketSession client = clients[i];
                (string token, Guid deviceId) = members[i];
                resumes[i] = Task.Run(async () =>
                {
                    for (int attempt = 0; attempt < 5_000; attempt++)
                    {
                        SessionAuthOutcome outcome;
                        if (attempt == 0)
                        {
                            outcome = await client.AuthenticateSessionAsync(token, deviceId).ConfigureAwait(false);
                        }
                        else
                        {
                            // Retry only after the blocked resumes are let go, one at a time (like jittered reconnects),
                            // which keeps each connection far below its packet rate limit.
                            await _gated.ReleaseAll.Task.ConfigureAwait(false);
                            await retryTurn.WaitAsync().ConfigureAwait(false);
                            try
                            {
                                outcome = await client.AuthenticateSessionAsync(token, deviceId).ConfigureAwait(false);
                            }
                            finally
                            {
                                // Client-side pacing, not a wait for server state: the endpoint's token bucket refills
                                // 20 tokens/s, so spacing retries by 60 ms keeps the retries inside it.
                                await Task.Delay(60).ConfigureAwait(false);
                                _ = retryTurn.Release();
                            }
                        }

                        if (outcome.Status != OpStatus.RateLimited)
                        {
                            return outcome;
                        }

                        rejected.Add(outcome);
                        _ = Interlocked.Increment(ref rateLimitedCount);
                        _ = firstRejection.TrySetResult();
                    }

                    throw new InvalidOperationException("resume kept being rate limited");
                });
            }

            await _gated.Started.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);
            await firstRejection.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);
            _ = _gated.ReleaseAll.TrySetResult();

            SessionAuthOutcome[] outcomes = await Task.WhenAll(resumes).WaitAsync(s_hangGuard).ConfigureAwait(true);

            Assert.All(outcomes, o =>
            {
                Assert.Equal(OpStatus.Ok, o.Status);
                Assert.False(string.IsNullOrEmpty(o.RotatedSessionToken));
            });
            Assert.Equal(2, _gated.MaxInFlight);
            Assert.True(Volatile.Read(ref rateLimitedCount) >= 1);
            Assert.Contains(rejected, o => o.Failure == IdentityAuthFailure.RateLimited && string.IsNullOrEmpty(o.RotatedSessionToken));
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

            Task<SessionAuthOutcome> holdA = a.AuthenticateSessionAsync(members[0].Token, members[0].DeviceId);
            Task<SessionAuthOutcome> holdB = b.AuthenticateSessionAsync(members[1].Token, members[1].DeviceId);
            await _gated.Started.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);
            Assert.Equal(2, _gated.Calls);

            SessionAuthOutcome rejected = await c.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.RateLimited, rejected.Status);
            Assert.Equal(IdentityAuthFailure.RateLimited, rejected.Failure);
            Assert.True(string.IsNullOrEmpty(rejected.RotatedSessionToken));
            Assert.Equal(2, _gated.Calls); // the service was not called for the rejected resume

            _ = _gated.ReleaseAll.TrySetResult();
            Assert.Equal(OpStatus.Ok, (await holdA.WaitAsync(s_hangGuard).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Ok, (await holdB.WaitAsync(s_hangGuard).ConfigureAwait(true)).Status);

            // The rejection did not rotate: the original token still resumes.
            SessionAuthOutcome retry = await c.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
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
                .SignInWithPasswordAsync("storm-org", "owner@storm.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            Task<SessionAuthOutcome> holdA = a.AuthenticateSessionAsync(members[0].Token, members[0].DeviceId);
            Task<SessionAuthOutcome> holdB = b.AuthenticateSessionAsync(members[1].Token, members[1].DeviceId);
            await _gated.Started.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);

            SessionAuthOutcome duplicate = await bound.AuthenticateSessionAsync(members[2].Token, members[2].DeviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Conflict, duplicate.Status);
            Assert.Equal(2, _gated.Calls);

            _ = _gated.ReleaseAll.TrySetResult();
            _ = await holdA.WaitAsync(s_hangGuard).ConfigureAwait(true);
            _ = await holdB.WaitAsync(s_hangGuard).ConfigureAwait(true);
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
                .SignInWithPasswordAsync("storm-org", "owner@storm.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, ownerSignIn.Status);

            for (int i = 0; i < count; i++)
            {
                string email = $"member{i}@storm.vn";
                (OpStatus provStatus, _) = await owner
                    .ProvisionMemberAsync(email, $"Member {i}", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                    .ConfigureAwait(false);
                Assert.Equal(OpStatus.Ok, provStatus);

                SocketSession client = this.CreateClient();
                try
                {
                    Guid deviceId = Guid.NewGuid();
                    Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
                    ClientSignInOutcome signIn = await client
                        .SignInWithPasswordAsync("storm-org", email, "Temp-Password-123!", deviceId, "Phone")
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

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-storm",
        });

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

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

        public Task<Nx.Abstractions.Identity.SignInWithPasswordOutcome> SignInWithPasswordAsync(SignInWithPasswordCommand command, CancellationToken ct = default)
            => this.Inner.SignInWithPasswordAsync(command, ct);

        public Task SignOutAsync(RequestContext context, bool allDevices, CancellationToken ct = default)
            => this.Inner.SignOutAsync(context, allDevices, ct);

        public Task<OpStatus> RevokeDeviceSessionAsync(RequestContext context, MemberId targetMemberId, DeviceSessionId targetSessionId, CancellationToken ct = default)
            => this.Inner.RevokeDeviceSessionAsync(context, targetMemberId, targetSessionId, ct);

        public Task<ProvisionMemberOutcome> ProvisionMemberAsync(RequestContext context, ProvisionMemberCommand command, CancellationToken ct = default)
            => this.Inner.ProvisionMemberAsync(context, command, ct);

        public Task<OpStatus> ChangeOwnPasswordAsync(RequestContext context, ChangeOwnPasswordCommand command, CancellationToken ct = default)
            => this.Inner.ChangeOwnPasswordAsync(context, command, ct);

        public Task<(OpStatus Status, IReadOnlyList<MemberRecord> Members)> ListOrganizationMembersAsync(RequestContext context, CancellationToken ct = default)
            => this.Inner.ListOrganizationMembersAsync(context, ct);

        public Task<MemberProfileOutcome> GetMemberProfileAsync(RequestContext context, MemberId? targetMemberId, CancellationToken ct = default)
            => this.Inner.GetMemberProfileAsync(context, targetMemberId, ct);

        public Task<MemberProfileOutcome> UpdateOwnProfileAsync(RequestContext context, UpdateOwnProfileCommand command, CancellationToken ct = default)
            => this.Inner.UpdateOwnProfileAsync(context, command, ct);
    }
}
