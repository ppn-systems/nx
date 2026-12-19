// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(Guid roomId, string customerName, string customerPhone, CancellationToken ct = default)
        => _channelContacts.UpdateOmnichannelCustomerInfoAsync(roomId, customerName, customerPhone, ct);

    /// <inheritdoc />
    public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
        => _channelContactMerge.MergeAsync(roomId, sourceContactIds, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default)
        => _channelContacts.LoadOmnichannelContactAsync(roomId, ct);
}
