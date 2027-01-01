// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>Which answers of the server end the waiting for its value, and which are tried again.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class KeyShareTransportTests
{
    [Theory]
    [InlineData(LocalDataKeyShareResult.Received, OpStatus.Ok, KeyShareStatus.Received)]
    [InlineData(LocalDataKeyShareResult.Refused, OpStatus.Forbidden, KeyShareStatus.Refused)]
    [InlineData(LocalDataKeyShareResult.Refused, OpStatus.Unauthorized, KeyShareStatus.Refused)]
    [InlineData(LocalDataKeyShareResult.Refused, OpStatus.RateLimited, KeyShareStatus.TryAgain)]
    [InlineData(LocalDataKeyShareResult.Refused, OpStatus.Fault, KeyShareStatus.TryAgain)]
    [InlineData(LocalDataKeyShareResult.NoAnswer, OpStatus.Fault, KeyShareStatus.TryAgain)]
    [InlineData(LocalDataKeyShareResult.MalformedReply, OpStatus.Ok, KeyShareStatus.TryAgain)]
    public async Task TheAnswerOfTheServer_IsMapped(LocalDataKeyShareResult result, OpStatus status, KeyShareStatus expected)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        byte[] value = result == LocalDataKeyShareResult.Received ? LocalDataKey.Share : [];
        _ = socket.DeviceSessions.GetLocalDataKeyShareAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(LocalDataKey.Outcome(result, status, value)));

        KeyShareReply reply = await new SocketSessionTransport(socket).GetKeyShareAsync().ConfigureAwait(true);

        Assert.Equal(expected, reply.Status);
        Assert.Equal(value, reply.Value);
    }
}
