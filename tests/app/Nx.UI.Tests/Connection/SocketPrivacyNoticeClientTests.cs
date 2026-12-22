// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Shell.Services.Connection;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Connection;

public sealed class SocketPrivacyNoticeClientTests
{
    [Fact]
    public async Task GetStatus_SnapshotMapsCurrentAndAcknowledgedVersion()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>())
            .Returns(new PrivacyNoticeStatusSnapshot(3, 2, DateTimeOffset.UnixEpoch));

        PrivacyNoticeStatus? status = await new SocketPrivacyNoticeClient(socket.Compliance).GetStatusAsync().ConfigureAwait(true);

        Assert.Equal(new PrivacyNoticeStatus(3, 2), status);
    }

    [Fact]
    public async Task GetStatus_NullSnapshot_ReturnsNull()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).Returns((PrivacyNoticeStatusSnapshot?)null);

        Assert.Null(await new SocketPrivacyNoticeClient(socket.Compliance).GetStatusAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task GetStatus_TransportException_ReturnsNullWithoutThrowing()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Compliance.GetPrivacyNoticeStatusAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        Assert.Null(await new SocketPrivacyNoticeClient(socket.Compliance).GetStatusAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Acknowledge_Ok_ReturnsOk()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Compliance.AcknowledgePrivacyNoticeAsync(1, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        Assert.Equal(OpStatus.Ok, await new SocketPrivacyNoticeClient(socket.Compliance).AcknowledgeAsync(1).ConfigureAwait(true));
    }

    [Fact]
    public async Task Acknowledge_Exception_ReturnsNonOkWithoutThrowing()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Compliance.AcknowledgePrivacyNoticeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        Assert.NotEqual(OpStatus.Ok, await new SocketPrivacyNoticeClient(socket.Compliance).AcknowledgeAsync(1).ConfigureAwait(true));
    }
}
