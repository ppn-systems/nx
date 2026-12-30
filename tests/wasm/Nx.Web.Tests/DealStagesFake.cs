// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;

namespace Nx.Web.Tests;

/// <summary>A deal client that answers Ok and remembers who listens for changed steps.</summary>
internal sealed class DealStagesFake
{
    public static readonly Guid PipelineId = Guid.CreateVersion7();
    public static readonly DealStageSnapshot New = new(Guid.CreateVersion7(), "Mới", 0xFF1E88E5, 0, false, PipelineId);
    public static readonly DealStageSnapshot Advise = new(Guid.CreateVersion7(), "Tư vấn", 0xFF43A047, 1, false, PipelineId);
    public static readonly DealStageSnapshot Quote = new(Guid.CreateVersion7(), "Báo giá", 0xFFFB8C00, 2, false, PipelineId);
    public static readonly DealStageSnapshot Old = new(Guid.CreateVersion7(), "Hẹn thử", 0xFF8E24AA, 3, true, PipelineId);

    public DealStagesFake(params DealStageSnapshot[] stages)
        : this(Substitute.For<IDealSocketClient>(), stages)
    {
    }

    public DealStagesFake(IDealSocketClient client, params DealStageSnapshot[] stages)
    {
        this.Client = client;
        this.Returns(OpStatus.Ok, stages);
        _ = client.SubscribeDealStagesChanged(Arg.Do<Action<IReadOnlyList<DealStageSnapshot>>>(cb => this.Push = cb)).Returns(this.Subscription);
        _ = client.UpsertDealStageAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new UpsertDealStageOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        _ = client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = client.ReorderDealStagesAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
    }

    public IDealSocketClient Client { get; }

    public Action<IReadOnlyList<DealStageSnapshot>>? Push { get; private set; }

    public IDisposable Subscription { get; } = Substitute.For<IDisposable>();

    public void Returns(OpStatus status, params DealStageSnapshot[] stages)
        => _ = this.Client.ListDealStagesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListDealStagesOutcome(status, stages)));
}
