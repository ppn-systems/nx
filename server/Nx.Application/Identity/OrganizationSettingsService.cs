// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Application.Chat;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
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
    private readonly ChatReceiptsSettingCache? _receiptsCache;

    /// <summary>Initializes a new <see cref="OrganizationSettingsService"/>.</summary>
    public OrganizationSettingsService(IOrganizationStore store, TimeProvider time, ChatReceiptsSettingCache? receiptsCache = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);

        this._store = store;
        this._time = time;
        this._receiptsCache = receiptsCache;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetChatSettingsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, false);
        }

        OrganizationRecord? organization = await this._store.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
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
            return await this._store
                .SetChatReceiptsEnabledAsync(context.OrganizationId, context.MemberId, enabled, this._time.GetUtcNow(), ct)
                .ConfigureAwait(false);
        }
        finally
        {
            this._receiptsCache?.Invalidate(context.OrganizationId);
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
