// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Outbound;

/// <summary>
/// The sender calls the library once, so this runs the real <see cref="ZaloSessionApi"/> to pin that the library does not
/// send the same message again on another host. Every request goes to a loopback proxy: none can reach Zalo.
/// </summary>
public sealed class ZaloOutboundResendTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureAfterTheRequestLeft_PostsOnce_AndIsNotRetried(bool dropConnection)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        using TcpListener proxy = new(IPAddress.Loopback, 0);
        proxy.Start();
        ConcurrentQueue<string> requests = new();
        using CancellationTokenSource stop = new();
        Task serving = ServeAsync(proxy, dropConnection, requests, stop.Token);

        IChannelAccountStore accounts = Substitute.For<IChannelAccountStore>();
        IOutboundJobStore jobs = Substitute.For<IOutboundJobStore>();
        IZaloSessionProvider sessions = Substitute.For<IZaloSessionProvider>();
        OutboundJobRecord job = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };
        ZaloSessionMaterial material = TestData.Material(secret: Convert.ToBase64String(TestData.NewKey()));
        ZaloSession session = TestData.Session(material) with
        {
            ServiceMap = new Dictionary<string, string[]> { ["chat"] = ["http://zalo.invalid"] },
            Proxy = new WebProxy(new Uri("http://127.0.0.1:" + ((IPEndPoint)proxy.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture))),
        };
        _ = accounts.GetChannelAccountAsync(organization, account, Arg.Any<CancellationToken>()).Returns(TestData.Account(organization, account));
        _ = sessions.GetSession(account).Returns(session);
        _ = jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = jobs.ClaimOutboundJobsAsync(organization, account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = jobs.GetOutboundDispatchAsync(organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(account, job.MessageId, "thread-9", "xin chào", null));
        ZaloOutboundDelivery sender = new(
            jobs,
            Substitute.For<IReactionJobStore>(),
            Substitute.For<IChannelMessageStateStore>(),
            accounts,
            Substitute.For<IMediaObjectStore>(),
            sessions,
            new ZaloSessionApi(),
            TimeProvider.System,
            TimeSpan.Zero,
            NullLogger.Instance);

        await sender.ProcessAccountAsync(organization, account, default).WaitAsync(s_wait).ConfigureAwait(true);
        await stop.CancelAsync().ConfigureAwait(true);
        await serving.WaitAsync(s_wait).ConfigureAwait(true);

        string request = Assert.Single(requests);
        Assert.StartsWith("POST http://zalo.invalid/api/message/sms?", request, StringComparison.Ordinal);
        _ = jobs.Received(1).FailOutboundJobAsync(organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    // Takes the whole request, records its first line, then either answers 502 or closes without an answer.
    private static async Task ServeAsync(TcpListener proxy, bool dropConnection, ConcurrentQueue<string> requests, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                using TcpClient client = await proxy.AcceptTcpClientAsync(stop).ConfigureAwait(false);
                NetworkStream stream = client.GetStream();

                // Latin-1 keeps one char per byte, so Content-Length counts chars too.
                using StreamReader reader = new(stream, Encoding.Latin1, false, 1024, leaveOpen: true);
                string first = await reader.ReadLineAsync(stop).ConfigureAwait(false) ?? string.Empty;
                int length = 0;
                for (string? line = first; !string.IsNullOrEmpty(line); line = await reader.ReadLineAsync(stop).ConfigureAwait(false))
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        length = int.Parse(line.AsSpan("Content-Length:".Length), CultureInfo.InvariantCulture);
                    }
                }

                // A tunnel request has no body, and an empty read would wait for bytes that never come.
                if (length > 0)
                {
                    _ = await reader.ReadBlockAsync(new char[length], stop).ConfigureAwait(false);
                }

                requests.Enqueue(first);
                if (!dropConnection)
                {
                    await stream.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The test has what it needs.
        }
    }
}
