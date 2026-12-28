// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

/// <summary>
/// Which transport faults of the real <see cref="SocketsHttpHandler"/> leave a reply unsent: each stage against a listener on
/// the loopback address.
/// </summary>
public sealed class MessengerUnsentSendTests : IDisposable
{
    private const string Sent = "HTTP/1.1 200 OK\r\nContent-Length: 18\r\n\r\n{\"message_id\":\"m\"}";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpListener> _listeners = [];
    private int _requests;

    public MessengerUnsentSendTests()
    {
        TestData.SeedToken(_accounts, _protector, _organization, _account);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (TcpListener listener in _listeners)
        {
            listener.Dispose();
        }

        _stop.Dispose();
        _protector.Dispose();
    }

    [Fact]
    public async Task ClosedPort_IsRetried()
    {
        OutboundJobRecord job = this.Queue()[0];

        await this.SendAsync("http://127.0.0.1:" + ClosedPort() + "/").ConfigureAwait(true);

        this.AssertRetried(job);
    }

    [Fact]
    public async Task FailedNameLookup_IsRetried()
    {
        OutboundJobRecord job = this.Queue()[0];
        // The resolver's own answer for an unknown name, without asking a name server outside the machine.
        using SocketsHttpHandler handler = new()
        {
            UseProxy = false,
            ConnectCallback = static (_, _) => throw new SocketException((int)SocketError.HostNotFound),
        };

        await this.SendAsync("http://graph.invalid/", handler).ConfigureAwait(true);

        this.AssertRetried(job);
    }

    [Fact]
    public async Task FailedTlsHandshake_IsRetried()
    {
        OutboundJobRecord job = this.Queue()[0];
        int port = this.Serve(async stream =>
        {
            _ = await stream.ReadAsync(new byte[4096]).ConfigureAwait(false);
            await stream.WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray()).ConfigureAwait(false);
        });

        await this.SendAsync("https://127.0.0.1:" + port + "/").ConfigureAwait(true);

        this.AssertRetried(job);
    }

    [Fact]
    public async Task ConnectionCutAfterTheRequestWasWritten_IsUnknownAndNeverSentAgain()
    {
        OutboundJobRecord job = this.Queue()[0];
        int port = this.Serve(async stream => _ = await this.ReadRequestAsync(stream).ConfigureAwait(false));

        await this.SendAsync("http://127.0.0.1:" + port + "/").ConfigureAwait(true);

        Assert.Equal(1, _requests);
        this.AssertUnknown(job);
    }

    [Fact]
    public async Task CutOnAReusedConnection_IsUnknownAndNeverSentAgain()
    {
        List<OutboundJobRecord> jobs = this.Queue(2);
        int connections = 0;
        int port = this.Serve(async stream =>
        {
            _ = Interlocked.Increment(ref connections);
            if (await this.ReadRequestAsync(stream).ConfigureAwait(false))
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes(Sent)).ConfigureAwait(false);
                _ = await this.ReadRequestAsync(stream).ConfigureAwait(false);
            }
        });

        await this.SendAsync("http://127.0.0.1:" + port + "/").ConfigureAwait(true);

        Assert.Equal(1, connections);
        Assert.Equal(2, _requests);
        this.AssertUnknown(jobs[1]);
    }

    // A redirect comes after the request was written, so a connection that cannot be opened for it says nothing about that.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedirectThatCannotConnect_IsUnknown(bool sameAddress)
    {
        OutboundJobRecord job = this.Queue()[0];
        TcpListener listener = new(IPAddress.Loopback, 0);
        _listeners.Add(listener);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string location = sameAddress
            ? "http://127.0.0.1:" + port + "/v21.0/123/messages"
            : "http://127.0.0.1:" + ClosedPort() + "/";
        Task server = Task.Run(async () =>
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            _ = await this.ReadRequestAsync(stream).ConfigureAwait(false);
            listener.Stop();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 307 Temporary Redirect\r\nLocation: " + location + "\r\nConnection: close\r\nContent-Length: 0\r\n\r\n")).ConfigureAwait(false);
        });

        await this.SendAsync("http://127.0.0.1:" + port + "/").ConfigureAwait(true);
        await server.WaitAsync(s_wait).ConfigureAwait(true);

        this.AssertUnknown(job);
    }

    [Fact]
    public async Task LaterMessageOfTheConversation_WaitsForTheRetry()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account) with { ConversationId = first.ConversationId };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(first));

        await this.SendAsync("http://127.0.0.1:" + ClosedPort() + "/").ConfigureAwait(true);

        this.AssertRetried(first);
        _ = _jobs.DidNotReceive().GetOutboundDispatchAsync(_organization, second.Id, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1),
            Arg.Any<CancellationToken>());
    }

    private static int ClosedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private int Serve(Func<NetworkStream, Task> exchange)
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        _listeners.Add(listener);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                await exchange(client.GetStream()).ConfigureAwait(false);
            }
        });
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // Reads one whole request: the headers and as many bytes as they announce.
    private async Task<bool> ReadRequestAsync(NetworkStream stream)
    {
        StringBuilder request = new();
        byte[] buffer = new byte[4096];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            _ = request.Append(Encoding.Latin1.GetString(buffer, 0, read));
            string text = request.ToString();
            int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int length = text.IndexOf("Content-Length: ", StringComparison.OrdinalIgnoreCase);
            if (end < 0 || length < 0)
            {
                continue;
            }

            int digits = text.IndexOf('\r', length) - length - 16;
            if (text.Length - end - 4 >= int.Parse(text.AsSpan(length + 16, digits), System.Globalization.CultureInfo.InvariantCulture))
            {
                _ = Interlocked.Increment(ref _requests);
                return true;
            }
        }
    }

    private List<OutboundJobRecord> Queue(int count = 1)
    {
        List<OutboundJobRecord> jobs = [];
        for (int i = 0; i < count; i++)
        {
            OutboundJobRecord job = TestData.Job(_organization, _account);
            jobs.Add(job);
            _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job));
        }

        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(jobs);
        return jobs;
    }

    private async Task SendAsync(string baseAddress, SocketsHttpHandler? handler = null)
    {
        using SocketsHttpHandler direct = new() { UseProxy = false };
        using HttpClient http = new(handler ?? direct, disposeHandler: false) { BaseAddress = new Uri(baseAddress), Timeout = Timeout.InfiniteTimeSpan };
        MessengerOutboundSender sender = new(_jobs, _accounts, new MessengerGraphClient(http, "v21.0", NullLogger.Instance), TestData.Options(), _time, NullLogger.Instance, TestData.MediaGate, _protector);
        await sender.ProcessAccountAsync(_organization, _account, default).WaitAsync(s_wait).ConfigureAwait(false);
    }

    private void AssertRetried(OutboundJobRecord job)
        => _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "transport_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());

    private void AssertUnknown(OutboundJobRecord job)
        => _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
}
