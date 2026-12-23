// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Storage;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Direct tests of <see cref="WorkspaceObjectTransferService.DownloadProfileMediaAsync"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and the in-memory sidecar handler hold no unmanaged resources; the transfer service is disposed by the test.")]
public sealed class ProfileMediaDownloadTests
{
    private static readonly Guid s_avatar = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_cover = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static ObjectDownloadTicketOutcome Fault(Guid id) => new(OpStatus.Fault, id, "", "", "", "", 0, 0);

    [Fact]
    public async Task DownloadProfileMedia_StartsCoverTicketWhileAvatarTicketIsPending()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        TaskCompletionSource<ObjectDownloadTicketOutcome> avatarGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource coverRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = socket.Storage.RequestObjectDownloadAsync(s_avatar, Arg.Any<CancellationToken>()).Returns(avatarGate.Task);
        _ = socket.Storage.RequestObjectDownloadAsync(s_cover, Arg.Any<CancellationToken>()).Returns(callInfo =>
        {
            _ = callInfo.ArgAt<Guid>(0);
            _ = coverRequested.TrySetResult();
            return Task.FromResult(Fault(s_cover));
        });

        Task<(byte[]? AvatarBytes, byte[]? CoverBytes)> pending = transfer.DownloadProfileMediaAsync(s_avatar, s_cover);
        await coverRequested.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.False(avatarGate.Task.IsCompleted);
        avatarGate.SetResult(Fault(s_avatar));
        (byte[]? avatar, byte[]? cover) = await pending.ConfigureAwait(true);

        Assert.Null(avatar);
        Assert.Null(cover);
    }

    [Fact]
    public async Task DownloadProfileMedia_SameObjectId_RequestsOneTicket()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        TaskCompletionSource<ObjectDownloadTicketOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = socket.Storage.RequestObjectDownloadAsync(s_avatar, Arg.Any<CancellationToken>()).Returns(gate.Task);

        // The ticket stays pending until both profile slots have joined the same in-flight download.
        Task<(byte[]? AvatarBytes, byte[]? CoverBytes)> pending = transfer.DownloadProfileMediaAsync(s_avatar, s_avatar);
        gate.SetResult(Fault(s_avatar));
        (byte[]? avatar, byte[]? cover) = await pending.ConfigureAwait(true);

        Assert.Null(avatar);
        Assert.Null(cover);
        _ = socket.Storage.Received(1).RequestObjectDownloadAsync(s_avatar, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DownloadProfileMedia_EmptyIds_MakeNoSocketCall()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));

        (byte[]? avatar, byte[]? cover) = await transfer.DownloadProfileMediaAsync(Guid.Empty, Guid.Empty).ConfigureAwait(true);

        Assert.Null(avatar);
        Assert.Null(cover);
        Assert.Empty(socket.FeatureCalls());
    }

    [Fact]
    public async Task DownloadProfileMedia_AvatarTicketThrows_PropagatesTheSameException()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        using HttpClient http = new(new FakeSidecarHandler());
        using WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        _ = socket.Storage.RequestObjectDownloadAsync(s_avatar, Arg.Any<CancellationToken>())
            .Returns<Task<ObjectDownloadTicketOutcome>>(_ => throw new InvalidOperationException("avatar down"));
        _ = socket.Storage.RequestObjectDownloadAsync(s_cover, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Fault(s_cover)));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => transfer.DownloadProfileMediaAsync(s_avatar, s_cover)).ConfigureAwait(true);
    }
}
