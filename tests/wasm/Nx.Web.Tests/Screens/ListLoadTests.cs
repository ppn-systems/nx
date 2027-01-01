// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class ListLoadTests
{
    private readonly ListLoad _list = new();
    private readonly List<string> _applied = [];

    [Fact]
    public async Task ALateAnswerOfAnEarlierLoad_ChangesNothing()
    {
        TaskCompletionSource<(OpStatus Status, string Value)> early = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(OpStatus Status, string Value)> late = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task first = this.RunAsync(() => early.Task);
        Task second = this.RunAsync(() => late.Task);

        early.SetResult((OpStatus.Ok, "old"));
        await first.ConfigureAwait(true);

        Assert.Empty(this._applied);
        Assert.False(this._list.IsLoaded);
        Assert.True(this._list.IsLoading);
        Assert.Null(this._list.ErrorKey);

        late.SetResult((OpStatus.Ok, "new"));
        await second.ConfigureAwait(true);

        Assert.Equal(["new"], this._applied);
        Assert.True(this._list.IsLoaded);
        Assert.False(this._list.IsLoading);
    }

    [Fact]
    public async Task ARefusal_ShowsTheTextOfItsStatus_AndTheNextLoadClearsIt()
    {
        await this.RunAsync(static () => Task.FromResult((OpStatus.Forbidden, "no"))).ConfigureAwait(true);

        Assert.Equal("Error_Forbidden", this._list.ErrorKey);
        Assert.Empty(this._applied);
        Assert.False(this._list.IsLoaded);
        Assert.False(this._list.IsLoading);

        await this.RunAsync(static () => Task.FromResult((OpStatus.Ok, "yes"))).ConfigureAwait(true);

        Assert.Null(this._list.ErrorKey);
    }

    [Fact]
    public async Task AFailedRequest_ShowsTheNetworkText()
    {
        await this.RunAsync(static () => throw new InvalidOperationException()).ConfigureAwait(true);

        Assert.Equal(ScreenErrors.Network, this._list.ErrorKey);
        Assert.False(this._list.IsLoading);
    }

    [Fact]
    public async Task AnOvertakenAnswer_IsDropped_AndStillEndsTheLoading()
    {
        await this._list.RunAsync(
            static () => Task.FromResult<(OpStatus Status, string Value)>((OpStatus.Forbidden, "stale")),
            static reply => reply.Status,
            reply => this._applied.Add(reply.Value),
            CancellationToken.None,
            overtaken: static () => true).ConfigureAwait(true);

        Assert.Empty(this._applied);
        Assert.Null(this._list.ErrorKey);
        Assert.False(this._list.IsLoading);
    }

    [Fact]
    public async Task AnotherFlag_IsSetInPlaceOfLoading()
    {
        bool more = false;
        TaskCompletionSource<(OpStatus Status, string Value)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task load = this._list.RunAsync(
            () => answer.Task,
            static reply => reply.Status,
            reply => this._applied.Add(reply.Value),
            CancellationToken.None,
            loading: v => more = v);

        Assert.True(more);
        Assert.False(this._list.IsLoading);

        answer.SetResult((OpStatus.Ok, "page"));
        await load.ConfigureAwait(true);

        Assert.False(more);
    }

    [Fact]
    public async Task Arrived_MarksTheListLoaded_AndDropsTheError()
    {
        await this.RunAsync(static () => Task.FromResult((OpStatus.Fault, "no"))).ConfigureAwait(true);

        this._list.MarkLoaded();

        Assert.True(this._list.IsLoaded);
        Assert.Null(this._list.ErrorKey);
    }

    [Fact]
    public async Task Reset_ForgetsTheFlags_AndALoadStillRunningChangesNothing()
    {
        await this.RunAsync(static () => Task.FromResult((OpStatus.Ok, "kept"))).ConfigureAwait(true);
        await this.RunAsync(static () => Task.FromResult((OpStatus.Fault, "no"))).ConfigureAwait(true);
        TaskCompletionSource<(OpStatus Status, string Value)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = this.RunAsync(() => answer.Task);

        this._list.Reset();

        Assert.False(this._list.IsLoaded);
        Assert.False(this._list.IsLoading);
        Assert.Null(this._list.ErrorKey);
        answer.SetResult((OpStatus.Ok, "dropped"));
        await running.ConfigureAwait(true);
        Assert.Equal(["kept"], this._applied);
        Assert.False(this._list.IsLoaded);
    }

    private Task RunAsync(Func<Task<(OpStatus Status, string Value)>> request)
        => this._list.RunAsync(request, static reply => reply.Status, reply => this._applied.Add(reply.Value), CancellationToken.None);
}
