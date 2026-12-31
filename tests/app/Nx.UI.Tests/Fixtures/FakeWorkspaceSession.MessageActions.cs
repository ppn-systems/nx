// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
    {
        _ = (roomId, messageId, body, ct);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        _ = (roomId, messageId, ct);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        _ = (roomId, messageId, ct);
        return Task.FromResult(new ChannelRecallResult(OpStatus.Ok, Task.FromResult(true)));
    }
}
