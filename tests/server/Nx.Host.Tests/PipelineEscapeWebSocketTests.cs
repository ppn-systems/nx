// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Security;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Codec.ProtocolFrames;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Host.Configuration;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// What leaves the whole pipeline, past the fault boundary of Nx, can still be read in the log: Nalix writes it as
/// <c>handler-error</c> and the redacting logger keeps its type and stack but not its message. The client gets one
/// <c>FAIL</c> for its request.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed partial class PipelineEscapeWebSocketTests : IAsyncLifetime
{
    private const ushort AtOnceOpCode = 0xF0E1;
    private const ushort AfterAwaitOpCode = 0xF0E2;

    private const string Sentinel = "sentinel-0900000000";

    private readonly CapturingLogger _logger = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-escape-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 16,
        };

        _runtime = Startup.BuildHost(
            options,
            _logger,
            configureExtraHandlers: b => _ = b
                .MapHandlers(() => new EscapeHandlers())
                .ConfigureDispatchOptions(o => _ = o.WithMiddleware(new EscapingMiddleware())));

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
    public Task ExceptionThrownAtOnce_IsLoggedWithItsTypeAndStack_WithoutItsMessage()
        => this.AssertHandlerErrorAsync<AtOnceRequest>(AtOnceOpCode, nameof(EscapingMiddleware.ThrowAtOnce));

    [Fact]
    public Task ExceptionThrownAfterAnAwait_IsLoggedWithItsTypeAndStack_WithoutItsMessage()
        => this.AssertHandlerErrorAsync<AfterAwaitRequest>(AfterAwaitOpCode, nameof(EscapingMiddleware.ThrowAfterAwaitAsync));

    // The control for WireHelloWebSocketIntegrationTests, which asks for Debug and finds the line.
    [Fact]
    public async Task ByDefault_TheDebugLineAboutAClosedConnectionStaysOut()
    {
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (session.ConfigureAwait(true))
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        }

        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (_runtime!.ConnectionHub.Count != 0 || !_logger.Entries.Any(static e => e.Contains("UnregisterConnection", StringComparison.Ordinal)))
        {
            await Task.Delay(10, bound.Token).ConfigureAwait(true);
        }

        Assert.DoesNotContain(_logger.Entries, static e => e.Contains("WebSocketConnection:Disconnect", StringComparison.Ordinal));
    }

    private async Task AssertHandlerErrorAsync<TRequest>(ushort opCode, string throwingMethod)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-escape",
        });
        await using (session.ConfigureAwait(true))
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            using PacketScope<TRequest> request = PacketFactory<TRequest>.Acquire();

            ConcurrentQueue<ushort> answered = new();
            using IDisposable subscription = session.Subscribe<Directive>(d =>
            {
                if (d.Type == ControlType.FAIL)
                {
                    answered.Enqueue(d.Header.SequenceId);
                }
            });

            _ = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
            {
                using MutationResult reply = await session.RequestAsync<MutationResult>(request.Value, timeoutMs: 10_000).ConfigureAwait(false);
            }).ConfigureAwait(true);
            ushort sequenceId = request.Value.Header.SequenceId;

            // The control for "exactly one": a later request is answered, so a second answer to the first would be here.
            using PacketScope<TRequest> later = PacketFactory<TRequest>.Acquire();
            _ = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
            {
                using MutationResult reply = await session.RequestAsync<MutationResult>(later.Value, timeoutMs: 10_000).ConfigureAwait(false);
            }).ConfigureAwait(true);
            using CancellationTokenSource delivered = new(TimeSpan.FromSeconds(15));
            while (!answered.Contains(later.Value.Header.SequenceId))
            {
                await Task.Delay(10, delivered.Token).ConfigureAwait(true);
            }

            Assert.NotEqual(sequenceId, later.Value.Header.SequenceId);
            _ = Assert.Single(answered, id => id == sequenceId);

            using CancellationTokenSource bound = new(TimeSpan.FromSeconds(15));
            while (!_logger.Entries.Any(IsHandlerError))
            {
                await Task.Delay(10, bound.Token).ConfigureAwait(true);
            }
        }

        // Nalix writes one line for faults that follow one another closely.
        string entry = Assert.Single(_logger.Entries, IsHandlerError);
        Assert.Contains($"opcode={opCode} ", entry, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), entry, StringComparison.Ordinal);
        Assert.Contains(throwingMethod, entry, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, _logger.Dump(), StringComparison.Ordinal);
        Assert.DoesNotContain(_logger.States, s => s.Contains(Sentinel, StringComparison.Ordinal));
    }

    private static bool IsHandlerError(string entry)
        => entry.Contains("handler-error", StringComparison.Ordinal);

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Runs outside Nalix's permission check and the fault boundary of Nx, so nothing catches what it throws.</summary>
    [MiddlewareOrder(-100)]
    [MiddlewareStage(MiddlewareStage.Inbound)]
    private sealed class EscapingMiddleware : IPacketMiddleware<IPacket>
    {
        public ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
            => context.Packet.Header.OpCode switch
            {
                AtOnceOpCode => ThrowAtOnce(),
                AfterAwaitOpCode => ThrowAfterAwaitAsync(),
                _ => next(context.CancellationToken),
            };

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ValueTask ThrowAtOnce() => throw new InvalidOperationException(Sentinel);

        public static async ValueTask ThrowAfterAwaitAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException(Sentinel);
        }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class AtOnceRequest : PacketBase<AtOnceRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => AtOnceOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class AfterAwaitRequest : PacketBase<AfterAwaitRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => AfterAwaitOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [PacketHandler("Nx.Tests.Escape")]
    public sealed class EscapeHandlers
    {
        private int _handled;

        // The dispatcher runs middleware only for an opcode that has a handler.
        [PacketOpcode(AtOnceOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleAtOnceAsync(IPacketContext<AtOnceRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _handled);
            return ValueTask.CompletedTask;
        }

        [PacketOpcode(AfterAwaitOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleAfterAwaitAsync(IPacketContext<AfterAwaitRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _handled);
            return ValueTask.CompletedTask;
        }
    }
}
