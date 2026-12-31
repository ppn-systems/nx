// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Appointment of the member who re-assigns one channel account's conversations. Permissions are re-checked server-side.</summary>
public interface IChannelAccountManagerService
{
    /// <summary>Appoints, replaces or clears (<see cref="Guid.Empty"/>) the manager of a channel account.</summary>
    Task<OpStatus> SetChannelAccountManagerAsync(RequestContext context, Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);
}
