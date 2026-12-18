// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

internal sealed record RoomTimelineWorkItem(
    OrganizationId OrganizationId,
    MessageRecord Message,
    ulong? ExcludeConnectionKey,
    TaskCompletionSource Completion);

internal sealed class RoomSerialDispatcher : IAsyncDisposable
{
    private readonly Channel<RoomTimelineWorkItem> _channel;
    private readonly Func<RoomTimelineWorkItem, Task> _worker;
    private readonly Task _pumpTask;

    public RoomSerialDispatcher(Func<RoomTimelineWorkItem, Task> worker)
    {
        _worker = worker;
        _channel = Channel.CreateUnbounded<RoomTimelineWorkItem>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });
        _pumpTask = Task.Run(this.PumpAsync);
    }

    public Task EnqueueAsync(
        OrganizationId organizationId,
        MessageRecord message,
        ulong? excludeConnectionKey,
        CancellationToken ct)
    {
        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RoomTimelineWorkItem item = new(organizationId, message, excludeConnectionKey, tcs);

        if (!_channel.Writer.TryWrite(item))
        {
            _ = tcs.TrySetCanceled(ct);
            return tcs.Task;
        }

        return ct.CanBeCanceled ? tcs.Task.WaitAsync(ct) : tcs.Task;
    }

    public async ValueTask DisposeAsync()
    {
        _ = _channel.Writer.TryComplete();
        await _pumpTask.ConfigureAwait(false);
    }

    private async Task PumpAsync()
    {
        await foreach (RoomTimelineWorkItem item in _channel.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            try
            {
                await _worker(item).ConfigureAwait(false);
                _ = item.Completion.TrySetResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _ = item.Completion.TrySetException(ex);
            }
        }
    }
}
