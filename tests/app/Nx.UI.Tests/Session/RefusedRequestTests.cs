// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Shell.Services.Conversations;
using Nx.Socket.Abstractions;
using Nx.UI.Core.Abstractions;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>A request the server rejects comes back as a refusal, so a screen can say why.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RefusedRequestTests
{
    [Fact]
    public async Task ARejectedLabelRequest_IsARefusalWithItsStatus()
    {
        IConversationLabelSocketClient socket = Substitute.For<IConversationLabelSocketClient>();
        _ = socket.UpsertConversationLabelAsync(default, default!, default, default, default!, default)
            .ThrowsAsyncForAnyArgs(new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0));
        ConversationLabelSessionService service = new(socket, Substitute.For<ILocalWorkspaceStore>());

        Assert.Equal((OpStatus.Forbidden, null), await service.UpsertAsync(Guid.Empty, "VIP", 0, 0, [], CancellationToken.None).ConfigureAwait(true));
    }
}
