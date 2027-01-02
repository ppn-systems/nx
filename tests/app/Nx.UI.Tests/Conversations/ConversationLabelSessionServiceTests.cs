// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Socket.Chat.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Xunit;

namespace Nx.UI.Tests.Conversations;

/// <summary>Direct tests of <see cref="ConversationLabelSessionService"/>.</summary>
public sealed class ConversationLabelSessionServiceTests
{
    [Fact]
    public async Task UnansweredChanges_Throw_SoNobodyTakesThemForRefused()
    {
        IConversationLabelSocketClient socket = Substitute.For<IConversationLabelSocketClient>();
        _ = socket.DeleteConversationLabelAsync(default, default).ReturnsForAnyArgs(Task.FromException<OpStatus>(new TimeoutException()));
        _ = socket.SetRoomConversationLabelsAsync(default, default!, default).ReturnsForAnyArgs(Task.FromException<OpStatus>(new TimeoutException()));
        ConversationLabelSessionService service = new(socket, Substitute.For<ILocalWorkspaceStore>());

        _ = await Assert.ThrowsAsync<TimeoutException>(() => service.DeleteLabelAsync(Guid.CreateVersion7(), CancellationToken.None)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<TimeoutException>(() => service.SetRoomLabelsAsync(Guid.CreateVersion7(), [], CancellationToken.None)).ConfigureAwait(true);
    }
}
