// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>The row a send gives back is the one the server's copy will look like.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class SentRowTests : IAsyncDisposable
{
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private readonly LocalWorkspaceStore _store = MemoryStore.Open("0123456789abcdef");
    private readonly FakeWorkspaceSessionState _state = new();

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync().ConfigureAwait(false);
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ATextInAnInternalRoom_HasTheSendersColour()
    {
        // A member whose colour is not the first one, which is what a row without a colour shows.
        Guid member = Guid.CreateVersion7();
        while (AvatarPalette.FromId(member) == 0)
        {
            member = Guid.CreateVersion7();
        }

        _state.Account = _state.Account with { MemberId = member };
        _ = _socket.Messages.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 3, 1_700_000_000_000));
        ChatMessageSendService service = new(_socket.Messages, _socket.ChannelMessages, _store, TimeProvider.System, _state, new ChannelRoomStore(_store));

        ChatMessageItem sent = await service.SendInternalAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "hello", null, false, [], false, default).ConfigureAwait(true);

        Assert.Equal(AvatarPalette.FromId(member), sent.SenderColorIndex);
    }
}
