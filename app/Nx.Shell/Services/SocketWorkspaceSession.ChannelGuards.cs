// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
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
}
