// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity;

/// <summary>
/// Announcements: every member reads and closes the active ones; writing them needs
/// <see cref="Permissions.OrganizationAnnouncementManage"/>. Only the context's organization is ever touched.
/// </summary>
public sealed class AnnouncementService : IAnnouncementService
{
    /// <summary>Rows of one page of the administrator's list.</summary>
    public const int PageSize = 50;

    private readonly IAnnouncementStore _store;
    private readonly IAnnouncementRealtimeNotifier _realtime;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="AnnouncementService"/>.</summary>
    public AnnouncementService(IAnnouncementStore store, IAnnouncementRealtimeNotifier realtime, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _realtime = realtime;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<MemberAnnouncement> Announcements)> ListMineAsync(RequestContext context, CancellationToken ct = default)
    {
        if (!Authenticated(context))
        {
            return (OpStatus.Unauthorized, []);
        }

        IReadOnlyList<MemberAnnouncement> active = await _store
            .ListActiveAsync(context.OrganizationId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return (OpStatus.Ok, active);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DismissAsync(RequestContext context, Guid announcementId, CancellationToken ct = default)
    {
        if (!Authenticated(context))
        {
            return OpStatus.Unauthorized;
        }

        (OpStatus status, bool recorded) = await _store
            .DismissAsync(context.OrganizationId, context.MemberId, announcementId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        // The member's other devices drop the banner. Only a new receipt is news, so reading again cannot echo.
        if (recorded)
        {
            await _realtime
                .PublishAnnouncementsChangedToMemberAsync(context.OrganizationId, context.MemberId, CancellationToken.None)
                .ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ManagedAnnouncementPage? Page)> ListAsync(RequestContext context, long beforeEndsAtUnixMs, Guid beforeId, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationAnnouncementManage);
        if (guard != OpStatus.Ok)
        {
            return (guard, null);
        }

        if (beforeEndsAtUnixMs < 0 || beforeEndsAtUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return (OpStatus.Invalid, null);
        }

        DateTimeOffset? before = beforeEndsAtUnixMs == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(beforeEndsAtUnixMs);
        DateTimeOffset now = _time.GetUtcNow();
        IReadOnlyList<ManagedAnnouncement> rows = await _store
            .ListAsync(context.OrganizationId, before, beforeId, PageSize + 1, ct)
            .ConfigureAwait(false);
        bool more = rows.Count > PageSize;
        List<ManagedAnnouncement> page = [.. rows];
        if (more)
        {
            page.RemoveRange(PageSize, page.Count - PageSize);
        }

        return (OpStatus.Ok, new ManagedAnnouncementPage(page, more, now));
    }

    /// <inheritdoc />
    public async Task<OpStatus> CreateAsync(RequestContext context, AnnouncementInput input, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationAnnouncementManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (!TryDraft(input, now, out AnnouncementDraft? draft))
        {
            return OpStatus.Invalid;
        }

        OpStatus status = await _store.CreateAsync(context.OrganizationId, context.MemberId, draft, now, ct).ConfigureAwait(false);
        await this.AfterChangeAsync(context.OrganizationId, status, publish: false).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateAsync(RequestContext context, Guid announcementId, AnnouncementInput input, long seenUpdatedAtUnixMs, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationAnnouncementManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (seenUpdatedAtUnixMs <= 0 || seenUpdatedAtUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            || !TryDraft(input, now, out AnnouncementDraft? draft))
        {
            return OpStatus.Invalid;
        }

        OpStatus status = await _store
            .UpdatePlannedAsync(context.OrganizationId, context.MemberId, announcementId, draft, DateTimeOffset.FromUnixTimeMilliseconds(seenUpdatedAtUnixMs), now, ct)
            .ConfigureAwait(false);
        await this.AfterChangeAsync(context.OrganizationId, status, publish: false).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> EndAsync(RequestContext context, Guid announcementId, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationAnnouncementManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        OpStatus status = await _store
            .EndAsync(context.OrganizationId, context.MemberId, announcementId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.AfterChangeAsync(context.OrganizationId, status, publish: true).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> WithdrawAsync(RequestContext context, Guid announcementId, CancellationToken ct = default)
    {
        OpStatus guard = CallerAccess.RequirePermission(context, Permissions.OrganizationAnnouncementManage);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        OpStatus status = await _store
            .WithdrawAsync(context.OrganizationId, context.MemberId, announcementId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await this.AfterChangeAsync(context.OrganizationId, status, publish: true).ConfigureAwait(false);
        return status;
    }

    /// <inheritdoc />
    public async Task ProcessDueAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        if (await _store.ProcessDueAsync(organizationId, _time.GetUtcNow(), ct).ConfigureAwait(false))
        {
            await _realtime.PublishAnnouncementsChangedAsync(organizationId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // The change has committed: a cancelled request must not keep it from the connected members. A new announcement that
    // starts at once is handled here, without waiting for the sweep.
    private async Task AfterChangeAsync(OrganizationId organizationId, OpStatus status, bool publish)
    {
        if (status != OpStatus.Ok)
        {
            return;
        }

        if (publish)
        {
            await _realtime.PublishAnnouncementsChangedAsync(organizationId, CancellationToken.None).ConfigureAwait(false);
        }

        await this.ProcessDueAsync(organizationId, CancellationToken.None).ConfigureAwait(false);
    }

    private static bool TryDraft(AnnouncementInput input, DateTimeOffset now, out AnnouncementDraft draft)
    {
        bool ok = AnnouncementPolicy.TryCreateDraft(
            input.Title, input.Body, input.Level, input.StartsAtUnixMs, input.EndsAtUnixMs, now, out AnnouncementDraft? created);
        draft = created!;
        return ok;
    }

    private static bool Authenticated(RequestContext context) => !context.OrganizationId.IsEmpty && !context.MemberId.IsEmpty;
}
