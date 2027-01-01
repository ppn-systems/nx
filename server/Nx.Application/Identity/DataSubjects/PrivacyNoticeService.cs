// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>Reads and records the caller's own privacy-notice acknowledgement.</summary>
public sealed class PrivacyNoticeService : IPrivacyNoticeService
{
    private readonly IPrivacyNoticeStore _store;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    public PrivacyNoticeService(IPrivacyNoticeStore store, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, PrivacyAckRecord? Latest)> GetStatusAsync(RequestContext context, CancellationToken ct = default)
    {
        PrivacyAckRecord? latest = await _store
            .GetLatestAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        return (OpStatus.Ok, latest);
    }

    /// <inheritdoc />
    public async Task<OpStatus> AcknowledgeAsync(RequestContext context, int version, CancellationToken ct = default)
    {
        if (version != PrivacyNoticePolicy.CurrentVersion)
        {
            return OpStatus.Invalid;
        }

        _ = await _store
            .AcknowledgeAsync(context.OrganizationId, context.MemberId, version, _timeProvider.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return OpStatus.Ok;
    }
}
