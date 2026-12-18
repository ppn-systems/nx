// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;

    /// <inheritdoc />
    public event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;

    /// <inheritdoc />
    public OmnichannelPermissionSet OmnichannelPermissions => Volatile.Read(ref _channelPermissions);

    private void OnMemberPermissionsPush(string[] nodes)
    {
        OmnichannelPermissionSet next = OmnichannelPermissionSet.Create(nodes);
        Volatile.Write(ref _channelPermissions, next);
        this.OmnichannelPermissionsChanged?.Invoke(next);
    }

    /// <summary>Runs a socket call; cancellation propagates, any other failure becomes <see cref="OpStatus.Fault"/>.</summary>
    private static async Task<OpStatus> GuardStatusAsync(Func<Task<OpStatus>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return OpStatus.Fault;
        }
    }

    /// <summary>Runs a socket call returning a typed outcome; failures map to <paramref name="fault"/>.</summary>
    private static async Task<T> GuardAsync<T>(Func<Task<T>> call, T fault)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return fault;
        }
    }
}
