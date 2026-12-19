// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Connects Facebook Page channel accounts. Re-checks permissions server-side.</summary>
public interface IFacebookPageAccountService
{
    /// <summary>Connects a Page (or replaces the token of an existing Page account). The token is write-only.</summary>
    Task<OpStatus> ConnectFacebookPageAsync(RequestContext context, Guid channelAccountId, string pageId, string displayName, string pageAccessToken, CancellationToken ct = default);
}
