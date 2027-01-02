// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Groups;

/// <summary>
/// Shared helper that dispatches a <see cref="ChannelToolExecutionRequest"/> and awaits its terminal
/// <see cref="ChannelToolResult"/> via push or fallback poll, with bounded timeout.
/// </summary>
internal sealed class ChannelGroupOperationAwaiter
{
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(15);

    private readonly IChannelToolsWorkspaceSession _tools;
    private readonly TimeProvider _time;

    public ChannelGroupOperationAwaiter(IChannelToolsWorkspaceSession tools, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(time);
        _tools = tools;
        _time = time;
    }

    public async Task<ChannelToolResult> ExecuteAsync(ChannelToolExecutionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ChannelToolResult initial = await _tools.RunOperationAsync(request, ct).ConfigureAwait(true);
        if (initial.Status != OpStatus.Ok || initial.State != ChannelOperationState.Pending || initial.CommandId == Guid.Empty)
        {
            return initial;
        }

        Guid commandId = initial.CommandId;
        TaskCompletionSource<ChannelToolResult> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnFinished(ChannelToolResult result)
        {
            if (result.CommandId == commandId)
            {
                _ = finished.TrySetResult(result);
            }
        }

        _tools.OperationFinished += OnFinished;
        try
        {
            long started = _time.GetTimestamp();
            while (_time.GetElapsedTime(started) < s_timeout && !ct.IsCancellationRequested)
            {
                Task delay = Task.Delay(s_pollInterval, _time, ct);
                Task completed = await Task.WhenAny(finished.Task, delay).ConfigureAwait(true);
                if (ReferenceEquals(completed, finished.Task))
                {
                    return await finished.Task.ConfigureAwait(true);
                }

                ChannelToolResult polled = await _tools.GetOperationResultAsync(commandId, ct).ConfigureAwait(true);
                if (polled.Status != OpStatus.Ok || polled.State != ChannelOperationState.Pending)
                {
                    return polled;
                }
            }

            return initial with { State = ChannelOperationState.Expired };
        }
        catch (OperationCanceledException)
        {
            return initial with { State = ChannelOperationState.Failed };
        }
        finally
        {
            _tools.OperationFinished -= OnFinished;
        }
    }
}
