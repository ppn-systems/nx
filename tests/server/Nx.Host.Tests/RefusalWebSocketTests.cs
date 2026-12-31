// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Security;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nalix.SDK.Options;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Handlers.Security;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// A refused request ends the waiting call at once whatever reply type it waits for, and a handler's fault is logged
/// without its message.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed partial class RefusalWebSocketTests : IAsyncLifetime
{
    private const ushort AnonymousTypedOpCode = 0xF051;
    private const ushort AnonymousMutationOpCode = 0xF052;
    private const ushort ForbiddenTypedOpCode = 0xF053;
    private const ushort ForbiddenMutationOpCode = 0xF054;
    private const ushort ThrowingOpCode = 0xF055;
    private const ushort ReplyOpCode = 0xF056;
    private const ushort LimitedOpCode = 0xF057;

    // One a second and two at once: of requests sent beside each other, all but the first few are refused.
    private const int LimitedBurst = 2;

    // A client that waits for its own timeout takes this long; a refusal has to be far quicker.
    private const int RequestTimeoutMs = 10_000;
    private static readonly TimeSpan s_refusalBudget = TimeSpan.FromSeconds(5);

    private const string Sentinel = "sentinel-0900000000";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly CapturingLogger _logger = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-refusal-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "refusals",
            OrganizationName = "Refusals",
            OwnerEmail = "owner@refusals.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        }).ConfigureAwait(false);

        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 64,
        };

        ConnectionAuthThrottle authThrottle = new();
        _runtime = Startup.BuildHost(
            options,
            _logger,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime, _time);
                IdentitySessionService sessions = new(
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
                    Sessions = sessions,
                    Members = new MemberAccountService(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store),
                    Rbac = new OrganizationRbacService(_store, _store, permissionResolver, realtime, _time),
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            configureExtraHandlers: b => _ = b.MapHandlers(() => new TestHandlers()));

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
                // Ignore temp cleanup races.
            }
        }
    }

    [Fact]
    public async Task TypedRequest_WithoutAPrincipal_IsRejectedAsUnauthorizedAtOnce()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            await AssertTypedRefusalAsync<AnonymousTypedRequest>(session, ProtocolReason.UNAUTHENTICATED, OpStatus.Unauthorized).ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TypedRequest_WithoutThePermission_IsRejectedAsForbiddenEveryTime()
    {
        SocketSession session = await this.SignInAsync().ConfigureAwait(true);
        try
        {
            // Twice in a row: a throttled refusal would leave the second caller waiting.
            await AssertTypedRefusalAsync<ForbiddenTypedRequest>(session, ProtocolReason.UNAUTHORIZED, OpStatus.Forbidden).ConfigureAwait(true);
            await AssertTypedRefusalAsync<ForbiddenTypedRequest>(session, ProtocolReason.UNAUTHORIZED, OpStatus.Forbidden).ConfigureAwait(true);
            Assert.True(session.IsAuthenticated);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task IdempotentRequest_Refused_IsNotSentAgain()
    {
        SocketSession session = await this.SignInAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<ForbiddenTypedRequest> request = PacketFactory<ForbiddenTypedRequest>.Acquire();

            _ = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
            {
                using Reply reply = await ((ISocketRequestChannel)session)
                    .RequestIdempotentAsync<Reply>(request.Value, RequestTimeoutMs, CancellationToken.None)
                    .ConfigureAwait(false);
            }).ConfigureAwait(true);

            _ = Assert.Single(_logger.Entries, e => e.Contains("Permission denied", StringComparison.Ordinal));
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Mutation_WithoutAPrincipal_ReturnsUnauthorized()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            await AssertMutationRefusalAsync<AnonymousMutation>(session, AnonymousMutationOpCode, OpStatus.Unauthorized).ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Mutation_WithoutThePermission_ReturnsForbidden()
    {
        SocketSession session = await this.SignInAsync().ConfigureAwait(true);
        try
        {
            await AssertMutationRefusalAsync<ForbiddenMutation>(session, ForbiddenMutationOpCode, OpStatus.Forbidden).ConfigureAwait(true);
            Assert.True(session.IsAuthenticated);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HandlerThrows_NoLogLineCarriesTheExceptionMessage()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<ThrowingRequest> request = PacketFactory<ThrowingRequest>.Acquire();
            _ = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
            {
                using Reply reply = await session.RequestAsync<Reply>(request.Value, RequestTimeoutMs).ConfigureAwait(false);
            }).ConfigureAwait(true);

            string dump = _logger.Dump();
            Assert.DoesNotContain(Sentinel, dump, StringComparison.Ordinal);
            Assert.DoesNotContain(_logger.States, state => state.Contains(Sentinel, StringComparison.Ordinal));
            string fault = Assert.Single(_logger.Entries, e => e.Contains("Unhandled dispatch fault", StringComparison.Ordinal));
            Assert.Contains("OpCode=0xF055", fault, StringComparison.Ordinal);
            Assert.Contains(typeof(InvalidOperationException).FullName!, fault, StringComparison.Ordinal);
            Assert.Contains(typeof(ArgumentException).FullName!, fault, StringComparison.Ordinal);
            Assert.Contains(nameof(TestHandlers.HandleThrowingAsync), fault, StringComparison.Ordinal);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task RequestsOverTheRateLimit_AreEachRefused_WithoutWaitingForTheTimeout()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            // Too few to be locked out: these are the refusals a member meets who only sends too fast.
            RequestRejectedException?[] outcomes = await SendLimitedAsync(session, count: 6).ConfigureAwait(true);

            RequestRejectedException[] refused = [.. outcomes.OfType<RequestRejectedException>()];
            Assert.True(refused.Length >= 2, $"Refused {refused.Length} of {outcomes.Length}.");
            Assert.All(refused, static rejection => Assert.Equal(ProtocolReason.RATE_LIMITED, rejection.Reason));
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AFlood_IsLockedOut_AndEveryRequestOfItIsStillAnswered()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            RequestRejectedException?[] outcomes = await SendLimitedAsync(session, count: 40).ConfigureAwait(true);
            Assert.All(outcomes.OfType<RequestRejectedException>(), static rejection => Assert.Equal(ProtocolReason.RATE_LIMITED, rejection.Reason));

            // A soft refusal asks for about a second here; only the hard lockout asks for longer.
            RequestRejectedException?[] afterwards = await SendLimitedAsync(session, count: 1).ConfigureAwait(true);
            RequestRejectedException locked = Assert.IsType<RequestRejectedException>(Assert.Single(afterwards));
            Assert.True(locked.RetryAfter > TimeSpan.FromSeconds(5), $"Asked to wait {locked.RetryAfter}.");
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ABurstOfRequestsRefusedByLevel_IsEachAnswered()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            // Level GUEST without a sign-in: the Nalix level check refuses, far quicker than one cooldown lasts.
            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
                AssertTypedRefusalAsync<ForbiddenTypedRequest>(session, ProtocolReason.UNAUTHORIZED, OpStatus.Forbidden))).ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    // Sends beside each other. Each outcome is null for a reply or the refusal; a request that gets neither throws.
    private static async Task<RequestRejectedException?[]> SendLimitedAsync(SocketSession session, int count)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        RequestRejectedException?[] outcomes = await Task.WhenAll(Enumerable.Range(0, count).Select(async _ =>
        {
            using PacketScope<LimitedRequest> request = PacketFactory<LimitedRequest>.Acquire();
            try
            {
                using Reply reply = await session.RequestAsync<Reply>(request.Value, RequestTimeoutMs).ConfigureAwait(false);
                return null;
            }
            catch (RequestRejectedException rejection)
            {
                return rejection;
            }
        })).ConfigureAwait(false);

        Assert.True(elapsed.Elapsed < s_refusalBudget, $"Answered after {elapsed.Elapsed}.");
        return outcomes;
    }

    private static async Task AssertTypedRefusalAsync<TRequest>(SocketSession session, ProtocolReason reason, OpStatus status)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        using PacketScope<TRequest> request = PacketFactory<TRequest>.Acquire();
        Stopwatch elapsed = Stopwatch.StartNew();

        RequestRejectedException rejection = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
        {
            using Reply reply = await session.RequestAsync<Reply>(request.Value, RequestTimeoutMs).ConfigureAwait(false);
        }).ConfigureAwait(false);

        Assert.True(elapsed.Elapsed < s_refusalBudget, $"Refused after {elapsed.Elapsed}.");
        Assert.Equal(reason, rejection.Reason);
        Assert.Equal(status, RequestRejectionMapper.ToStatus(rejection));
    }

    private static async Task AssertMutationRefusalAsync<TRequest>(SocketSession session, ushort opCode, OpStatus status)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        Stopwatch elapsed = Stopwatch.StartNew();

        // The path of every feature client, then the path of a caller that asks for the MutationResult itself.
        Assert.Equal(status, await ((ISocketRequestChannel)session).SendMutationAsync<TRequest>(static _ => { }, CancellationToken.None, RequestTimeoutMs).ConfigureAwait(false));

        using PacketScope<TRequest> request = PacketFactory<TRequest>.Acquire();
        using MutationResult result = await session.RequestAsync<MutationResult>(request.Value, RequestTimeoutMs).ConfigureAwait(false);
        Assert.Equal(status, result.Status);
        Assert.Equal(opCode, result.RequestOpCode);

        Assert.True(elapsed.Elapsed < s_refusalBudget, $"Refused after {elapsed.Elapsed}.");
    }

    private async Task<SocketSession> ConnectAsync()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Android,
            Build = "test-refusal",
        });
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        return session;
    }

    private async Task<SocketSession> SignInAsync()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(false);
        Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await session.DeviceSessions.SignInWithPasswordAsync(
            "refusals", "owner@refusals.vn", "Test-Password-123!", Guid.NewGuid(), "Phone").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
        return session;
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class AnonymousTypedRequest : PacketBase<AnonymousTypedRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => AnonymousTypedOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class AnonymousMutation : PacketBase<AnonymousMutation>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => AnonymousMutationOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class ForbiddenTypedRequest : PacketBase<ForbiddenTypedRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ForbiddenTypedOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class ForbiddenMutation : PacketBase<ForbiddenMutation>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ForbiddenMutationOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class ThrowingRequest : PacketBase<ThrowingRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ThrowingOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class LimitedRequest : PacketBase<LimitedRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => LimitedOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class Reply : PacketBase<Reply>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ReplyOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [PacketHandler("Nx.Tests.Refusals")]
    public sealed class TestHandlers
    {
        private int _reached;

        // Level NONE passes the Nalix level check, so the refusal is the scope middleware's own.
        [PacketOpcode(AnonymousTypedOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.ComplianceOverseeRead)]
        public ValueTask HandleAnonymousTypedAsync(IPacketContext<AnonymousTypedRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return this.Reached(context);
        }

        [PacketOpcode(AnonymousMutationOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.ComplianceOverseeRead)]
        public ValueTask HandleAnonymousMutationAsync(IPacketContext<AnonymousMutation> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return this.Reached(context);
        }

        // The overseer node is explicit-only: not even the owner holds it.
        [PacketOpcode(ForbiddenTypedOpCode)]
        [PacketPermission(PermissionLevel.GUEST)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.ComplianceOverseeRead)]
        public ValueTask HandleForbiddenTypedAsync(IPacketContext<ForbiddenTypedRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return this.Reached(context);
        }

        [PacketOpcode(ForbiddenMutationOpCode)]
        [PacketPermission(PermissionLevel.GUEST)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.ComplianceOverseeRead)]
        public ValueTask HandleForbiddenMutationAsync(IPacketContext<ForbiddenMutation> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return this.Reached(context);
        }

        [PacketOpcode(ThrowingOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public async ValueTask HandleThrowingAsync(IPacketContext<ThrowingRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _reached);
            await Task.Yield();
            throw new InvalidOperationException(Sentinel, new ArgumentException(Sentinel));
        }

        [PacketOpcode(LimitedOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        [PacketRateLimit(1, LimitedBurst)]
        public ValueTask HandleLimitedAsync(IPacketContext<LimitedRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return this.Reached(context);
        }

        // A refused request must not get this far: the reply would end the caller's wait with a success.
        private ValueTask Reached<TRequest>(IPacketContext<TRequest> context)
            where TRequest : IPacket
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _reached);
            PacketScope<Reply> lease = PacketFactory<Reply>.Acquire();
            return context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }
    }
}
