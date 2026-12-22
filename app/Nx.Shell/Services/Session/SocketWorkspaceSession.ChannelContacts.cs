// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default)
        => _channelContacts.UpdateOmnichannelCustomerInfoAsync(roomId, customerName, customerPhone, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default)
        => _channelContacts.LoadOmnichannelContactAsync(roomId, ct);
}
