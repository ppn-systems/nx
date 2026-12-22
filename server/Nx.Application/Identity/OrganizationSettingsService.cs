// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Organization chat privacy settings administration. Every operation first requires an authenticated organization context
/// and the explicit <see cref="Permissions.OrganizationSettingsManage"/> node, and only ever touches the context's organization.
/// </summary>
public sealed class OrganizationSettingsService : IOrganizationSettingsService
{
    private readonly IOrganizationStore _store;
    private readonly TimeProvider _time;
    private readonly ChatReceiptsSettingCache _receiptsCache;

    /// <summary>Initializes a new <see cref="OrganizationSettingsService"/>.</summary>
    public OrganizationSettingsService(IOrganizationStore store, TimeProvider time, ChatReceiptsSettingCache receiptsCache)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(receiptsCache);

        _store = store;
        _time = time;
        _receiptsCache = receiptsCache;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetChatSettingsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, false);
        }

        OrganizationRecord? organization = await _store.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return organization is null ? (OpStatus.NotFound, false) : (OpStatus.Ok, organization.ChatReceiptsEnabled);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetChatReceiptsEnabledAsync(RequestContext context, bool enabled, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        try
        {
            return await _store
                .SetChatReceiptsEnabledAsync(context.OrganizationId, context.MemberId, enabled, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
        }
        finally
        {
            _receiptsCache.Invalidate(context.OrganizationId);
        }
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationSettingsManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}
