// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using Nalix.Codec.ProtocolFrames;
using Nalix.SDK.Options;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Protocol;

[Collection("NxHostWebSocket")]
public sealed partial class PipelineFaultWebSocketTests : IAsyncLifetime
{
    private const ushort GuardedRequestOpCode = 0xF041;
    private const ushort SlowRequestOpCode = 0xF042;
    private const ushort ThrowingRequestOpCode = 0xF043;
    private const ushort EchoRequestOpCode = 0xF044;
    private const ushort ReplyOpCode = 0xF045;

    // Far above the handler limit, so a client that waits for its own timeout fails the test instead of passing late.
    private const int RequestTimeoutMs = 10_000;

    private const string Sentinel = "sentinel-0900000000";
    private const ulong ThrowAfterRelease = 1;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly CapturingLogger _logger = new();
    private Func<Exception> _refreshFault = static () => new InvalidOperationException(Sentinel);
    private readonly TaskCompletionSource _releaseSlowHandler = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TestHandlers _handlers;
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public PipelineFaultWebSocketTests() => _handlers = new TestHandlers(_releaseSlowHandler.Task);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-fault-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();


        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "faults",
            OrganizationName = "Faults",
            OwnerEmail = "owner@faults.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        }).ConfigureAwait(false);

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 64,
        };

        ConnectionAuthThrottle authThrottle = new();
        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            _logger,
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

                return new HostServices
                {
                    Identity = new IdentityServices
                    {
                        Sessions = service,
                        Members = members,
                        Rbac = rbac,

                        // Only the pipeline sees the failing resolver, so sign-in itself works.
                        PermissionResolver = new FailingRefreshResolver(permissionResolver, () => _refreshFault()),
                        OnConnectionRemoved = authThrottle.ClearConnection,
                    },
                };
            },
            handlers: b => _ = b.MapHandlers(() => _handlers))).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        _ = _releaseSlowHandler.TrySetResult();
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
    public async Task MiddlewareThrows_RejectsOnce_LogsOnceWithoutTheMessage_AndSkipsTheHandler()
    {
        SocketSession session = await this.SignInAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<GuardedRequest> request = PacketFactory<GuardedRequest>.Acquire();
            await this.AssertRejectedOnceAsync(session, request.Value, ProtocolReason.INTERNAL_ERROR).ConfigureAwait(true);

            Assert.Equal(0, _handlers.GuardedCalls);
            string entry = Assert.Single(_logger.Entries, e => e.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
            Assert.Contains("OpCode=0xF041", entry, StringComparison.Ordinal);
            Assert.Contains("ConnectionId=", entry, StringComparison.Ordinal);
            Assert.Contains(nameof(FailingRefreshResolver), entry, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, _logger.Dump(), StringComparison.Ordinal);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MiddlewareCancellationOfAnotherSource_IsAFault_NotATimeout()
    {
        _refreshFault = static () => new TaskCanceledException();
        SocketSession session = await this.SignInAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<GuardedRequest> request = PacketFactory<GuardedRequest>.Acquire();
            await this.AssertRejectedOnceAsync(session, request.Value, ProtocolReason.INTERNAL_ERROR).ConfigureAwait(true);

            string entry = Assert.Single(_logger.Entries, e => e.Contains(nameof(TaskCanceledException), StringComparison.Ordinal));
            Assert.Contains("[Error]", entry, StringComparison.Ordinal);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HandlerRepliesAfterItsLimit_CallerGetsThatReplyAndNothingElse()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            ConcurrentQueue<ProtocolReason> directives = new();
            using IDisposable onDirective = session.Subscribe<Directive>(d => directives.Enqueue(d.Reason));
            using PacketScope<SlowRequest> request = PacketFactory<SlowRequest>.Acquire();
            request.Value.Nonce = 71;
            Task<Reply> pending = session.RequestAsync<Reply>(request.Value, RequestTimeoutMs).AsTask();

            await this.WaitForTimeLimitWarningAsync().ConfigureAwait(true);
            _ = _releaseSlowHandler.TrySetResult();

            using Reply reply = await pending.ConfigureAwait(true);
            Assert.Equal(71UL, reply.Nonce);
            await EchoAsync(session).ConfigureAwait(true);
            Assert.Empty(directives);
            _ = Assert.Single(_logger.Entries, IsTimeLimitWarning);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HandlerThrowsAfterItsLimit_RejectsOnce()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<SlowRequest> request = PacketFactory<SlowRequest>.Acquire();
            request.Value.Nonce = ThrowAfterRelease;
            Task rejected = this.AssertRejectedOnceAsync(session, request.Value, ProtocolReason.INTERNAL_ERROR);

            await this.WaitForTimeLimitWarningAsync().ConfigureAwait(true);
            _ = _releaseSlowHandler.TrySetResult();

            await rejected.ConfigureAwait(true);
            _ = Assert.Single(_logger.Entries, IsTimeLimitWarning);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HandlerThatDoesNotEnd_LeavesTheClientToItsOwnTimeout()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            ConcurrentQueue<ProtocolReason> directives = new();
            using IDisposable onDirective = session.Subscribe<Directive>(d => directives.Enqueue(d.Reason));
            using PacketScope<SlowRequest> request = PacketFactory<SlowRequest>.Acquire();

            _ = await Assert.ThrowsAsync<TimeoutException>(async () =>
            {
                using Reply reply = await session.RequestAsync<Reply>(request.Value, timeoutMs: 1_000).ConfigureAwait(false);
            }).ConfigureAwait(true);

            await EchoAsync(session).ConfigureAwait(true);
            Assert.Empty(directives);
            _ = Assert.Single(_logger.Entries, IsTimeLimitWarning);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HandlerThrows_RejectsOnce()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        try
        {
            using PacketScope<ThrowingRequest> request = PacketFactory<ThrowingRequest>.Acquire();
            await this.AssertRejectedOnceAsync(session, request.Value, ProtocolReason.INTERNAL_ERROR).ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task AssertRejectedOnceAsync(SocketSession session, IPacket request, ProtocolReason reason)
    {
        ConcurrentQueue<ushort> directives = new();
        ConcurrentQueue<ushort> results = new();
        using IDisposable onDirective = session.Subscribe<Directive>(d => directives.Enqueue(d.Header.SequenceId));
        using IDisposable onResult = session.Subscribe<MutationResult>(r => results.Enqueue(r.Header.SequenceId));

        RequestRejectedException rejection = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
        {
            using Reply reply = await session.RequestAsync<Reply>(request, RequestTimeoutMs).ConfigureAwait(false);
        }).ConfigureAwait(true);
        Assert.Equal(reason, rejection.Reason);
        Assert.Equal(request.Header.SequenceId, rejection.SequenceId);

        await EchoAsync(session).ConfigureAwait(true);

        _ = Assert.Single(directives, id => id == rejection.SequenceId);
        Assert.DoesNotContain(rejection.SequenceId, results);
    }

    // Positive control: a later request is answered after everything the server sent for the earlier one.
    private static async Task EchoAsync(SocketSession session)
    {
        using PacketScope<EchoRequest> echo = PacketFactory<EchoRequest>.Acquire();
        using Reply control = await session.RequestAsync<Reply>(echo.Value, RequestTimeoutMs).ConfigureAwait(false);
    }

    private static bool IsTimeLimitWarning(string entry)
        => entry.Contains("Request over its time limit", StringComparison.Ordinal);

    private async Task WaitForTimeLimitWarningAsync()
    {
        using CancellationTokenSource bound = new(RequestTimeoutMs);
        while (!_logger.Entries.Any(IsTimeLimitWarning))
        {
            await Task.Delay(10, bound.Token).ConfigureAwait(false);
        }
    }

    private async Task<SocketSession> ConnectAsync()
    {
        SocketSession session = this.CreateClient();
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        return session;
    }

    private async Task<SocketSession> SignInAsync()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(false);
        Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await session.DeviceSessions.SignInWithPasswordAsync(
            "faults", "owner@faults.vn", "Test-Password-123!", Guid.NewGuid(), "Phone").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
        return session;
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Android,
            Build = "test-faults",
        });

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class GuardedRequest : PacketBase<GuardedRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => GuardedRequestOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class SlowRequest : PacketBase<SlowRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => SlowRequestOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class ThrowingRequest : PacketBase<ThrowingRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ThrowingRequestOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class EchoRequest : PacketBase<EchoRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => EchoRequestOpCode;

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

    [PacketHandler("Nx.Tests.Faults")]
    public sealed class TestHandlers(Task releaseSlow)
    {
        private readonly Task _releaseSlow = releaseSlow;
        private int _calls;
        private int _guardedCalls;

        public int GuardedCalls => Volatile.Read(ref _guardedCalls);

        [PacketOpcode(GuardedRequestOpCode)]
        [PacketPermission(PermissionLevel.GUEST)]
        [PacketEncryption(true)]
        public ValueTask HandleGuardedAsync(IPacketContext<GuardedRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _guardedCalls);
            return ReplyAsync(context.Sender, context.Packet.Nonce);
        }

        [PacketOpcode(SlowRequestOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        [PacketTimeout(200)]
        public async ValueTask HandleSlowAsync(IPacketContext<SlowRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            ulong nonce = context.Packet.Nonce;
            IPacketSender sender = context.Sender;
            await _releaseSlow.ConfigureAwait(false);
            if (nonce == ThrowAfterRelease)
            {
                throw new InvalidOperationException("late handler fault");
            }

            await ReplyAsync(sender, nonce).ConfigureAwait(false);
        }

        [PacketOpcode(ThrowingRequestOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public async ValueTask HandleThrowingAsync(IPacketContext<ThrowingRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            await Task.Yield();
            throw new InvalidOperationException("handler fault " + Interlocked.Increment(ref _calls));
        }

        [PacketOpcode(EchoRequestOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleEchoAsync(IPacketContext<EchoRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _calls);
            return ReplyAsync(context.Sender, context.Packet.Nonce);
        }

        private static ValueTask ReplyAsync(IPacketSender sender, ulong nonce)
        {
            PacketScope<Reply> lease = PacketFactory<Reply>.Acquire();
            lease.Value.Nonce = nonce;
            return sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }
    }

    private sealed class FailingRefreshResolver(IMemberPermissionResolver inner, Func<Exception> fault) : IMemberPermissionResolver
    {
        public Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(MemberRecord member, CancellationToken ct = default)
            => inner.ResolveEffectivePermissionsAsync(member, ct);

        public Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(
            OrganizationId organizationId,
            MemberId memberId,
            bool forceEmptyWhenNoAssignments,
            CancellationToken ct = default)
            => inner.RefreshMemberPermissionsAsync(organizationId, memberId, forceEmptyWhenNoAssignments, ct);

        public Task<IReadOnlyList<EffectivePermissionSet>> RefreshMembersPermissionsAsync(
            OrganizationId organizationId,
            IReadOnlyList<MemberId> memberIds,
            CancellationToken ct = default)
            => inner.RefreshMembersPermissionsAsync(organizationId, memberIds, ct);

        public async ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(
            OrganizationId organizationId,
            MemberId memberId,
            EffectivePermissionSet currentPermissions,
            CancellationToken ct = default)
        {
            await Task.Yield();
            throw fault();
        }
    }
}
