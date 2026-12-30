// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Exceptions;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nalix.Network.Connections;
using Nalix.SDK.Options;
using Nalix.SDK.Transport;
using Nalix.SDK.Transport.Extensions;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Host.Configuration;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Trust;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed partial class WireHelloWebSocketIntegrationTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const ushort TestPingRequestOpCode = 0xF001;
    private const ushort TestPingReplyOpCode = 0xF002;

    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57300/ws/");
    private string _serverPublicKeyHex = string.Empty;
    private int _pingCount;
    // Debug: the lines that say why a connection was closed (issue 243).
    private readonly CapturingLogger _logger = new(LogLevel.Debug);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        HostOptions options = new()
        {
            WebSocketHost = "*",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        _runtime = Startup.BuildHost(
            options,
            _logger,
            configureExtraHandlers: b => _ = b.MapHandlers(() => new TestPingHandlers(() => Interlocked.Increment(ref _pingCount))));

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        // Shown only for a test that fails: a hello without an answer is explained by the server or by nothing.
        output.WriteLine("Server log:" + Environment.NewLine + _logger.Dump());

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
    public async Task ConnectAndNegotiate_ValidKeyAndProtocolVersion_SucceedsAndAllowsSubsequentRequests()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-1",
        });
        try
        {
            WireHelloOutcome outcome = await session.ConnectAndNegotiateAsync().ConfigureAwait(true);

            Assert.True(outcome.IsOk);
            Assert.Equal(WireHelloStatus.Ok, outcome.Status);
            Assert.Equal(WireProtocol.Version, outcome.RequiredVersion);
            Assert.True(session.IsNegotiated);

            using PacketScope<TestPingRequest> pingLease = PacketFactory<TestPingRequest>.Acquire();
            pingLease.Value.Nonce = 42_007UL;

            using TestPingReply reply = await session.RequestAsync<TestPingReply>(pingLease.Value, timeoutMs: 5_000).ConfigureAwait(true);
            Assert.Equal(42_007UL, reply.Nonce);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConnectAndNegotiate_VersionMismatch_ReturnsMismatchAndDisconnects()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-mismatch",
            ProtocolVersionOverride = WireProtocol.Version + 1,
        });
        try
        {
            WireHelloOutcome outcome = await session.ConnectAndNegotiateAsync().ConfigureAwait(true);

            Assert.False(outcome.IsOk);
            Assert.Equal(WireHelloStatus.VersionMismatch, outcome.Status);
            Assert.Equal(WireProtocol.Version, outcome.RequiredVersion);
            Assert.False(session.IsNegotiated);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WireHello_SentTwiceOnSameConnection_ReturnsAlreadyNegotiated()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-repeat",
        });
        try
        {
            WireHelloOutcome first = await session.ConnectAndNegotiateAsync().ConfigureAwait(true);
            Assert.True(first.IsOk);

            using PacketScope<WireHello> secondLease = PacketFactory<WireHello>.Acquire();
            secondLease.Value.ProtocolVersion = WireProtocol.Version;
            secondLease.Value.Platform = ClientPlatform.Windows;
            secondLease.Value.Build = "test-repeat";

            using WireHelloReply secondReply = await session.RequestAsync<WireHelloReply>(secondLease.Value, timeoutMs: 5_000).ConfigureAwait(true);
            Assert.Equal(WireHelloStatus.AlreadyNegotiated, secondReply.Status);
            Assert.Equal(WireProtocol.Version, secondReply.RequiredVersion);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ProtocolGate_PacketBeforeWireHello_DisconnectsWithoutInvokingHandler()
    {
        int countBefore = Volatile.Read(ref _pingCount);

        TransportOptions transportOptions = new()
        {
            Address = _wsUri.Host,
            Port = (ushort)_wsUri.Port,
            ServerPublicKey = _serverPublicKeyHex,
            AllowTofu = false,
            PersistTofuKey = false,
            EncryptRequestsByDefault = true,
            ResumeEnabled = false,
        };
        WebSocketTransportOptions wsOptions = new()
        {
            Path = "/ws/",
            UseTls = false,
        };

        WebSocketSession raw = new(transportOptions, wsOptions);
        try
        {
            await raw.ConnectAsync(_wsUri.Host, (ushort)_wsUri.Port).ConfigureAwait(true);
            await raw.HandshakeAsync().ConfigureAwait(true);

            using PacketScope<TestPingRequest> pingLease = PacketFactory<TestPingRequest>.Acquire();
            pingLease.Value.Nonce = 999UL;

            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                using TestPingReply _ = await raw.RequestAsync<TestPingReply>(
                    pingLease.Value,
                    RequestOptions.Default.WithTimeout(1_500).WithEncrypt(true)).ConfigureAwait(true);
            }).ConfigureAwait(true);

            Assert.Equal(countBefore, Volatile.Read(ref _pingCount));
        }
        finally
        {
            await raw.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConnectAndNegotiate_WrongPinnedServerPublicKey_FailsHandshake()
    {
        char flipped = _serverPublicKeyHex[0] == '0' ? '1' : '0';
        string wrongKey = flipped + _serverPublicKeyHex[1..];

        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = wrongKey,
            Platform = ClientPlatform.Windows,
            Build = "test-wrong-key",
        });
        try
        {
            _ = await Assert.ThrowsAnyAsync<Exception>(() => session.ConnectAndNegotiateAsync()).ConfigureAwait(true);
            Assert.False(session.IsNegotiated);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SocketSession_PinnedToAnotherKey_IsAKeyMismatch_AndLeavesNoConnectionOpen()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);

        SocketSession right = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (right.ConfigureAwait(true))
        {
            Assert.True((await right.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            // The control: a good connection stays, so the hub does see what a client holds open.
            Assert.Equal(1, hub.Count);
        }

        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);

        // What the SDK throws has no type of its own, so this notices a changed text in Nalix.
        SocketSession other = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = new string('a', 64) });
        await using (other.ConfigureAwait(true))
        {
            Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => other.ConnectAndNegotiateAsync()).ConfigureAwait(true);

            Assert.True(ServerKeyMismatch.IsMatch(thrown), thrown.ToString());
            Assert.False(ServerKeyMismatch.CameAfterProof(thrown));

            // Still undisposed: the session itself closed it. Far sooner than the server would drop it on its own.
            await UntilAsync(() => hub.Count == 0, seconds: 8).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SocketSession_AnyOtherFailureAfterTheHandshake_LeavesNoConnectionOpen()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);

        // A build stamp over the wire bound: the handshake succeeds and the hello that follows fails.
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex, Build = new string('b', 4_000) });
        await using (session.ConfigureAwait(true))
        {
            Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => session.ConnectAndNegotiateAsync()).ConfigureAwait(true);

            Assert.False(ServerKeyMismatch.IsMatch(thrown), thrown.ToString());
            Assert.True(ServerKeyMismatch.CameAfterProof(thrown), thrown.ToString());
            await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SocketSession_ARequestBeingRetriedWhileTheReconnectStalls_NeverReachesTheUnprovedConnection()
    {
        using StallingRelay relay = new(_wsUri);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = relay.Uri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (session.ConfigureAwait(true))
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            relay.Hold();

            // The request a sync would make, with a shorter attempt so that its retry comes soon.
            using PacketScope<SyncRooms> lease = PacketFactory<SyncRooms>.Acquire();
            Task pending = ((ISocketRequestChannel)session)
                .RequestIdempotentAsync<SyncRoomsReply>(lease.Value, timeoutMs: 1_000, CancellationToken.None)
                .AsTask();
            await UntilAsync(() => relay.Held[0] == 1).ConfigureAwait(true);

            // The first attempt has timed out and the retry waits its 300 ms; the drop and the reconnect fit in there.
            await Task.Delay(TimeSpan.FromMilliseconds(1_050)).ConfigureAwait(true);
            await relay.DropFirstAsync().ConfigureAwait(true);
            await UntilAsync(() => !session.IsNegotiated).ConfigureAwait(true);

            using CancellationTokenSource stop = new();
            Task reconnect = session.ConnectAndNegotiateAsync(stop.Token);
            await UntilAsync(() => relay.Held is [_, > 0]).ConfigureAwait(true);

            // The request gives up in its retry window, as a network failure and not as a cancellation nobody asked for.
            _ = await Assert.ThrowsAsync<NetworkException>(() => pending).ConfigureAwait(true);

            // A new request fails the same way while the reconnect is stalled.
            _ = await Assert.ThrowsAsync<NetworkException>(() => session.Rooms.SyncRoomsAsync()).ConfigureAwait(true);

            // Past every retry, with the handshake of the second connection still the only thing it got.
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.Equal(1, relay.Held[1]);

            await stop.CancelAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<Exception>(() => reconnect).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SocketSession_ASubscription_FollowsTheSessionOntoTheNextConnection_UntilDisposed()
    {
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (session.ConfigureAwait(true))
        {
            int heard = 0;
            using IDisposable subscription = session.Subscribe<TestPingReply>(_ => Interlocked.Increment(ref heard));
            await PingAsync(session).ConfigureAwait(true);
            await UntilAsync(() => Volatile.Read(ref heard) == 1).ConfigureAwait(true);

            await session.DropConnectionAsync().ConfigureAwait(true);
            await PingAsync(session).ConfigureAwait(true);
            await UntilAsync(() => Volatile.Read(ref heard) == 2).ConfigureAwait(true);

            subscription.Dispose();
            await PingAsync(session).ConfigureAwait(true);
            await Task.Delay(TimeSpan.FromMilliseconds(200)).ConfigureAwait(true);
            Assert.Equal(2, Volatile.Read(ref heard));
        }
    }

    [Fact]
    public async Task SocketSession_DisposedWhileTheHelloIsUnanswered_EndsTheConnect_AndClosesTheConnection()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);

        // The control: a connect sends two handshake messages and then the hello.
        using HelloRelay control = new(_wsUri, passed: int.MaxValue);
        SocketSession whole = new(new SocketSessionOptions { WebSocketUri = control.Uri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (whole.ConfigureAwait(true))
        {
            Assert.True((await whole.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.Equal(3, control.Sent);
        }

        using HelloRelay relay = new(_wsUri, passed: 2);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = relay.Uri, ServerPublicKeyHex = _serverPublicKeyHex })
        {
            HelloTimeoutMs = 120_000,
        };
        Task connect = session.ConnectAndNegotiateAsync();
        await relay.Held.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
        await relay.Closed.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
    }

    [Fact]
    public async Task SocketSession_DisposedAsTheHelloIsAnswered_ReportsNoSuccess()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StageReached = stage =>
        {
            if (stage != SocketSession.ConnectStage.Answered)
            {
                return Task.CompletedTask;
            }

            answered.SetResult();
            return release.Task;
        };
        Task<WireHelloOutcome> connect = session.ConnectAndNegotiateAsync();
        await answered.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Task dispose = session.DisposeAsync().AsTask();
        release.SetResult();

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => connect.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
        await dispose.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.False(session.IsNegotiated);
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
    }

    [Fact]
    public async Task SocketSession_Disposed_IsNeitherNegotiatedNorAuthenticated_AndTheServerSeesItGo()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        using CancellationTokenSource stop = new();
        Assert.True((await session.ConnectAndNegotiateAsync(stop.Token).ConfigureAwait(true)).IsOk);

        // The token was for the connect only: cancelling it afterwards leaves the connection alone.
        await stop.CancelAsync().ConfigureAwait(true);
        using (PacketScope<TestPingRequest> lease = PacketFactory<TestPingRequest>.Acquire())
        {
            using TestPingReply reply = await session.RequestAsync<TestPingReply>(lease.Value).ConfigureAwait(true);
        }

        ((ISocketRequestChannel)session).MarkAuthenticated();
        Assert.True(session.IsAuthenticated);

        await session.DisposeAsync().ConfigureAwait(true);

        Assert.False(session.IsNegotiated);
        Assert.False(session.IsAuthenticated);
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
    }

    [Fact]
    public async Task SocketSession_ANewConnectDoesNotWaitForTheDialItsCallerGaveUp()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
        using HelloRelay relay = new(_wsUri, passed: int.MaxValue, holdFirst: true);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = relay.Uri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (session.ConfigureAwait(true))
        {
            int heard = 0;
            using IDisposable subscription = session.Subscribe<TestPingReply>(_ => Interlocked.Increment(ref heard));
            using CancellationTokenSource stop = new();
            Task first = session.ConnectAndNegotiateAsync(stop.Token);
            await relay.Asked.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await stop.CancelAsync().ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(15))).ConfigureAwait(true);

            // The first upgrade is still unanswered.
            await PingAsync(session).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
            await UntilAsync(() => Volatile.Read(ref heard) == 1).ConfigureAwait(true);

            relay.Release();
            await relay.FirstClosed.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            Assert.Equal(0, relay.FirstSent);
            Assert.True(session.IsNegotiated);
        }

        await UntilAsync(() => hub.Count == 0).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheServerLogSaysWhyAConnectionWasClosed()
    {
        ConnectionHub hub = _runtime!.ConnectionHub;
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = _serverPublicKeyHex });
        await using (session.ConfigureAwait(true))
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        }

        await UntilAsync(() => hub.Count == 0 && _logger.Entries.Any(IsDisconnectLine)).ConfigureAwait(true);
    }

    private static bool IsDisconnectLine(string entry)
        => entry.Contains("[Debug]", StringComparison.Ordinal) && entry.Contains("WebSocketConnection:Disconnect", StringComparison.Ordinal);

    private static async Task PingAsync(SocketSession session)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        using PacketScope<TestPingRequest> lease = PacketFactory<TestPingRequest>.Acquire();
        using TestPingReply reply = await session.RequestAsync<TestPingReply>(lease.Value).ConfigureAwait(true);
    }

    private static async Task UntilAsync(Func<bool> condition, int seconds = 30)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(seconds));
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(true);
        }
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Relays one connection, passing on only the first messages the client sends.</summary>
    private sealed class HelloRelay : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Uri _upstream;
        private readonly int _passed;
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _firstClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _holdFirst;
        private int _sent;
        private int _firstSent;

        public HelloRelay(Uri upstream, int passed, bool holdFirst = false)
        {
            _holdFirst = holdFirst;
            _upstream = upstream;
            _passed = passed;
            ushort port = AllocateFreeTcpPort();
            this.Uri = new Uri($"ws://127.0.0.1:{port}/ws/");
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/ws/");
            _listener.Start();
            _ = this.ServeAsync();
        }

        public Uri Uri { get; }

        public int Sent => Volatile.Read(ref _sent);

        public Task Held => _held.Task;

        /// <summary>Gets a task that completes when the upgrade that is held has arrived.</summary>
        public Task Asked => _asked.Task;

        /// <summary>Gets a task that completes when the held connection, once answered, has ended.</summary>
        public Task FirstClosed => _firstClosed.Task;

        public int FirstSent => Volatile.Read(ref _firstSent);

        public void Release() => _ = _release.TrySetResult();

        public Task Closed => _closed.Task;

        public void Dispose()
        {
            try
            {
                _listener.Close();
            }
            catch (ObjectDisposedException)
            {
                // HttpListener writes to a connection it closes, and fails when the connection is closing itself just then.
            }
        }

        private async Task ServeAsync()
        {
            try
            {
                HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                if (_holdFirst)
                {
                    _ = this.ServeHeldAsync(context);
                    context = await _listener.GetContextAsync().ConfigureAwait(false);
                }

                HttpListenerWebSocketContext accepted = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
                using WebSocket client = accepted.WebSocket;
                using ClientWebSocket server = new();
                await server.ConnectAsync(_upstream, CancellationToken.None).ConfigureAwait(false);
                _ = PumpAsync(server, client, () => true);
                await PumpAsync(client, server, this.Pass).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException or WebSocketException)
            {
                // One side went away.
            }

            _ = _closed.TrySetResult();
        }

        // Answers only on Release, and passes nothing on: it counts what the client sends and waits for the close.
        private async Task ServeHeldAsync(HttpListenerContext context)
        {
            _ = _asked.TrySetResult();
            await _release.Task.ConfigureAwait(false);
            HttpListenerWebSocketContext accepted = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
            using WebSocket client = accepted.WebSocket;
            byte[] buffer = new byte[64 * 1024];
            try
            {
                while ((await client.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false)).MessageType != WebSocketMessageType.Close)
                {
                    _ = Interlocked.Increment(ref _firstSent);
                }
            }
            catch (WebSocketException)
            {
                // Dropped without a close frame: ended all the same.
            }

            _ = _firstClosed.TrySetResult();
        }

        private bool Pass()
        {
            if (Interlocked.Increment(ref _sent) <= _passed)
            {
                return true;
            }

            _ = _held.TrySetResult();
            return false;
        }

        private static async Task PumpAsync(WebSocket from, WebSocket to, Func<bool> pass)
        {
            byte[] buffer = new byte[64 * 1024];
            using MemoryStream message = new();
            while (true)
            {
                WebSocketReceiveResult part = await from.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                await message.WriteAsync(buffer.AsMemory(0, part.Count)).ConfigureAwait(false);
                if (!part.EndOfMessage)
                {
                    continue;
                }

                if (pass())
                {
                    await to.SendAsync(message.ToArray(), part.MessageType, endOfMessage: true, CancellationToken.None).ConfigureAwait(false);
                }

                message.SetLength(0);
            }
        }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestPingRequest : PacketBase<TestPingRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => TestPingRequestOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestPingReply : PacketBase<TestPingReply>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => TestPingReplyOpCode;

        [SerializeOrder(0)]
        public ulong Nonce { get; set; }
    }

    [PacketHandler("Nx.Tests")]
    public sealed class TestPingHandlers(Action onPing)
    {
        private readonly Action _onPing = onPing;

        [PacketOpcode(TestPingRequestOpCode)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandlePingAsync(IPacketContext<TestPingRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _onPing();

            IPacketSender sender = context.Sender;
            CancellationToken ct = context.CancellationToken;
            ulong nonce = context.Packet.Nonce;

            PacketScope<TestPingReply> lease = PacketFactory<TestPingReply>.Acquire();
            try
            {
                lease.Value.Nonce = nonce;
                return sender.ReplyAsync(lease.Value, ct).DisposeOnCompletionAsync(lease);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
    }

    [Fact]
    public async Task ServerProbeClient_UnknownPinnedAndMismatchedKeys_ReturnExpectedStatus()
    {
        ServerProbeOutcome unknown = await ServerProbeClient.ProbeAsync(_wsUri.ToString()).ConfigureAwait(true);
        Assert.True(
            unknown.Status == ServerProbeStatus.TofuConfirmationRequired,
            $"Expected TofuConfirmationRequired, got {unknown.Status}");
        Assert.Equal(_serverPublicKeyHex, unknown.ServerPublicKeyHex, ignoreCase: true);

        ServerProbeOutcome pinned = await ServerProbeClient.ProbeAsync(
            _wsUri.ToString(),
            pinnedPublicKeyHex: unknown.ServerPublicKeyHex).ConfigureAwait(true);
        Assert.Equal(ServerProbeStatus.TrustedPinned, pinned.Status);

        string wrongKey = new('f', 64);
        if (string.Equals(wrongKey, unknown.ServerPublicKeyHex, StringComparison.OrdinalIgnoreCase))
        {
            wrongKey = new string('a', 64);
        }

        ServerProbeOutcome mismatch = await ServerProbeClient.ProbeAsync(
            _wsUri.ToString(),
            pinnedPublicKeyHex: wrongKey).ConfigureAwait(true);
        Assert.Equal(ServerProbeStatus.HostKeyMismatch, mismatch.Status);

        ServerProbeOutcome localhostProbe = await ServerProbeClient.ProbeAsync(
            $"localhost:{_wsUri.Port}",
            pinnedPublicKeyHex: unknown.ServerPublicKeyHex).ConfigureAwait(true);
        Assert.Equal(ServerProbeStatus.TrustedPinned, localhostProbe.Status);
        Assert.Equal($"localhost:{_wsUri.Port}", localhostProbe.HostKey);
    }
}
