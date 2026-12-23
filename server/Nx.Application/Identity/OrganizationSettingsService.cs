// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Organization settings administration (chat privacy, name, logo). Every operation first requires an authenticated organization context
/// and the explicit <see cref="Permissions.OrganizationSettingsManage"/> node, and only ever touches the context's organization.
/// </summary>
public sealed class OrganizationSettingsService : IOrganizationSettingsService
{
    private readonly IOrganizationStore _store;
    private readonly IOrganizationRealtimeNotifier _realtime;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="OrganizationSettingsService"/>.</summary>
    public OrganizationSettingsService(IOrganizationStore store, IOrganizationRealtimeNotifier realtime, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _realtime = realtime;
        _time = time;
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

        return await _store
            .SetChatReceiptsEnabledAsync(context.OrganizationId, context.MemberId, enabled, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RenameAsync(RequestContext context, string name, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        if (!OrganizationNamePolicy.TryNormalize(name, out string? normalized))
        {
            return OpStatus.Invalid;
        }

        (OpStatus status, OrganizationProfile? changed) = await _store
            .RenameOrganizationAsync(context.OrganizationId, context.MemberId, normalized, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, changed).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetLogoAsync(RequestContext context, StorageObjectId? logoObjectId, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        (OpStatus status, OrganizationProfile? changed) = await _store
            .SetOrganizationLogoAsync(context.OrganizationId, context.MemberId, logoObjectId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context.OrganizationId, changed).ConfigureAwait(false);
        return status;
    }

    // The change has committed: a cancelled request must not leave the connected members with the old values.
    private Task PublishAsync(OrganizationId organizationId, OrganizationProfile? changed)
        => changed is null
            ? Task.CompletedTask
            : _realtime.PublishProfileChangedAsync(organizationId, changed, CancellationToken.None);

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationSettingsManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}
