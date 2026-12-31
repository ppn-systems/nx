// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Connects channel accounts of platforms linked by access token. Re-checks permissions server-side.</summary>
public interface IAccessTokenAccountService
{
    /// <summary>Connects an account (or replaces the token of an existing one of the same kind). The token is write-only.</summary>
    Task<OpStatus> ConnectAccessTokenAccountAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default);
}
