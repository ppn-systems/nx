// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeChannelTools? _channelToolCalls;

    /// <inheritdoc />
    public IChannelToolsWorkspaceSession ChannelTools => _channelToolCalls ??= new FakeChannelTools();

    private sealed class FakeChannelTools : IChannelToolsWorkspaceSession
    {
        public event Action<ChannelToolResult>? OperationFinished
        {
            add { }
            remove { }
        }

        public event Action<ChannelToolLiveSignal>? LiveSignalReceived
        {
            add { }
            remove { }
        }

        public Task<ChannelToolResult> RunOperationAsync(ChannelToolExecutionRequest request, CancellationToken ct = default)
            => throw new NotSupportedException("FakeWorkspaceSession.ChannelTools.RunOperationAsync is not configured.");

        public Task<ChannelToolResult> GetOperationResultAsync(Guid commandId, CancellationToken ct = default)
            => throw new NotSupportedException("FakeWorkspaceSession.ChannelTools.GetOperationResultAsync is not configured.");

        public Task<OpStatus> SendTypingAsync(Guid conversationId, bool isTyping, CancellationToken ct = default)
            => Task.FromResult(OpStatus.Ok);

        public Task<(OpStatus Status, Guid ObjectId)> UploadMediaAsync(PickedMediaFile file, CancellationToken ct = default)
            => Task.FromResult((OpStatus.Ok, Guid.CreateVersion7()));
    }
}
