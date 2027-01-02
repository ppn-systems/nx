// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Conversations.Search;

/// <summary>Direct tests of <see cref="MessageSearchSessionService"/>.</summary>
public sealed class MessageSearchSessionServiceTests
{
    [Fact]
    public async Task SearchRoomMessages_NotOk_AnswersTheStatusAndNoHit()
    {
        Guid room = SessionHarness.Room;
        ISocketSession socket = Substitute.For<ISocketSession>();
        MessageSearchSessionService service = new(socket.Messages, new LocalizationService(), new FakeWorkspaceSessionState(), static (messages, _, _) => Task.FromResult(messages), static (_, _) => { });
        ChatMessageSnapshot one = new(Guid.CreateVersion7(), room, 1, 1, SessionHarness.Other, Guid.Empty, MessageKind.User, Guid.Empty, "x", [], false, 1, 0, false);
        _ = socket.Messages.SearchRoomMessagesAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Forbidden, (IReadOnlyList<ChatMessageSnapshot>)[one]));

        MessageSearchPage page = await service.SearchRoomMessagesAsync(room, "xin").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, page.Status);
        Assert.Empty(page.Messages);
    }
}
