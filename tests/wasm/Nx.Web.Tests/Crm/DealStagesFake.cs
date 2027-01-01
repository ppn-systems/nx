// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm;

namespace Nx.Web.Tests.Crm;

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
        _ = client.SubscribeDealStagesChanged(Arg.Do<Action<IReadOnlyList<DealStageSnapshot>>>(cb => this.Signal = cb)).Returns(this.Subscription);
        _ = client.UpsertDealStageAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new UpsertDealStageOutcome(OpStatus.Ok, Guid.CreateVersion7())));
        _ = client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = client.ReorderDealStagesAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
    }

    public IDealSocketClient Client { get; }

    /// <summary>Gets the callback of whoever listens for changed steps.</summary>
    public Action<IReadOnlyList<DealStageSnapshot>>? Signal { get; private set; }

    /// <summary>Gets or sets the clock of the screens listening: a signal is read after it has moved.</summary>
    public FakeTimeProvider Time { get; set; } = new();

    public IDisposable Subscription { get; } = Substitute.For<IDisposable>();

    /// <summary>The one pipeline of an organization that made no other.</summary>
    public static DealPipelineSnapshot Sales(IReadOnlyList<DealStageSnapshot> stages)
        => new(PipelineId, "Bán hàng", 0, false, Guid.Empty, true, [], true, true, true, stages);

    public void Returns(OpStatus status, params DealStageSnapshot[] stages)
        => this.ReturnsPipelines(status, Sales(stages));

    public void ReturnsPipelines(OpStatus status, params DealPipelineSnapshot[] pipelines)
        => _ = this.Client.ListDealPipelinesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListDealPipelinesOutcome(status, status == OpStatus.Ok ? pipelines : [])));

    /// <summary>The server's steps changed: the event is sent and the screen reads again.</summary>
    public void Change(params DealStageSnapshot[] stages)
    {
        this.Returns(OpStatus.Ok, stages);
        this.Announce();
    }

    /// <summary>Sends the event and lets the gathered read start.</summary>
    public void Announce()
    {
        this.Signal!([]);
        this.Time.Advance(CustomerListScreen.Gather);
    }
}
