// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions.S2C;

namespace Nx.Application.Identity.Sessions;

/// <summary>Reads the caller's local data key share, which is made at the first request.</summary>
public sealed class LocalDataKeyShareService : ILocalDataKeyShareService
{
    private readonly ILocalDataKeyShareStore _store;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    public LocalDataKeyShareService(ILocalDataKeyShareStore store, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, byte[] KeyShare)> GetOrCreateAsync(RequestContext context, CancellationToken ct = default)
    {
        byte[] candidate = new byte[GetLocalDataKeyShareReply.KeyShareLength];
        try
        {
            Csprng.Fill(candidate);
            byte[]? share = await _store
                .GetOrCreateAsync(context.OrganizationId, context.MemberId, context.DeviceSessionId, candidate, _timeProvider.GetUtcNow(), ct)
                .ConfigureAwait(false);
            return share is null ? (OpStatus.Forbidden, []) : (OpStatus.Ok, share);
        }
        finally
        {
            MemorySecurity.ZeroMemory(candidate);
        }
    }
}
