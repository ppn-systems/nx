// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// The pictures members sent, for whoever holds <see cref="Permissions.CompliancePictureRead"/>. Nothing is answered before
/// its audit row is written, and audit rows hold ids and numbers only.
/// </summary>
public sealed class PictureLibraryService : IPictureLibraryService
{
    /// <summary>Rows of a page when the request names none.</summary>
    public const int PageSize = 50;

    /// <summary>Most rows of a page.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Most messages of one link request.</summary>
    public const int MaxLinks = 12;

    /// <summary>Senders listed by the figures.</summary>
    public const int FigureSenders = 20;

    /// <summary>Rooms listed by the figures.</summary>
    public const int FigurePlaces = 100;

    /// <summary>Different pictures a member is given links to in an hour.</summary>
    public const int HourLimit = PictureLinkLimiter.Limit;

    // Links asked of the sidecar at the same time.
    private const int LinksAtOnce = 3;

    // Shared by all links of a request, shorter than the handler's limit with room for its database work.
    private static readonly TimeSpan s_linkLimit = TimeSpan.FromSeconds(3);

    private readonly IPictureLibraryStore _store;
    private readonly IStorageLinkIssuer? _links;
    private readonly TimeProvider _time;
    private readonly PictureLinkLimiter _limiter;
    private readonly StorageFiguresCache<PictureFigures> _figures;

    /// <summary>Initializes a new <see cref="PictureLibraryService"/>.</summary>
    public PictureLibraryService(IPictureLibraryStore store, IStorageLinkIssuer? links, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _links = links;
        _time = time;
        _limiter = new PictureLinkLimiter(time);
        _figures = new StorageFiguresCache<PictureFigures>(time);
    }

    /// <inheritdoc />
    public async Task<PictureListOutcome> ListAsync(RequestContext context, PictureListFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return PictureListOutcome.Refused(guard);
        }

        if (!Enum.IsDefined(filter.Sort)
            || !Enum.IsDefined(filter.Place)
            || filter.MinSizeBytes < 0
            || filter.AfterSizeBytes < 0
            || filter.Limit < 0
            || (filter.FromUtc is { } from && filter.ToUtc is { } to && from >= to))
        {
            return PictureListOutcome.Refused(OpStatus.Invalid);
        }

        int limit = filter.Limit == 0 ? PageSize : Math.Min(filter.Limit, MaxPageSize);
        DateTimeOffset now = _time.GetUtcNow();
        IReadOnlyList<PictureRow>? rows = await _store
            .ListAsync(
                context.OrganizationId,
                filter with { Limit = limit + 1 },
                now,
                found =>
                {
                    int shown = Math.Min(found.Count, limit);
                    int direct = found.Take(shown).Count(static r => r.Place == PicturePlace.Direct);
                    return Audit(context, AuditAction.PictureListViewed, AuditDetail.PictureList(filter, shown, direct), now);
                },
                ct)
            .ConfigureAwait(false);
        if (rows is null)
        {
            return PictureListOutcome.Refused(OpStatus.Invalid);
        }

        return rows.Count > limit
            ? new PictureListOutcome(OpStatus.Ok, [.. rows.Take(limit)], true)
            : new PictureListOutcome(OpStatus.Ok, rows, false);
    }

    /// <inheritdoc />
    public async Task<PictureFiguresOutcome> GetFiguresAsync(RequestContext context, CancellationToken ct = default)
    {
        // Before the cache: a figure already held is for the same right only.
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return new PictureFiguresOutcome(guard, null, default);
        }

        OrganizationId organizationId = context.OrganizationId;
        FiguresSnapshot<PictureFigures> snapshot = await _figures
            .GetAsync(
                organizationId,
                token => _store.GetFiguresAsync(organizationId, _time.GetUtcNow(), FigureSenders, FigurePlaces, token),
                ct)
            .ConfigureAwait(false);
        await _store
            .RecordAsync(organizationId, Audit(context, AuditAction.PictureFiguresViewed, null, _time.GetUtcNow()), ct)
            .ConfigureAwait(false);
        return new PictureFiguresOutcome(OpStatus.Ok, snapshot.Sums, snapshot.ReadAt);
    }

    /// <inheritdoc />
    public async Task<PictureLinksOutcome> GetLinksAsync(
        RequestContext context,
        IReadOnlyList<Guid> messageIds,
        PictureLinkIntent intent,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return PictureLinksOutcome.Refused(guard);
        }

        if (!Enum.IsDefined(intent)
            || messageIds.Count == 0
            || messageIds.Count > (intent == PictureLinkIntent.Tiles ? MaxLinks : 1))
        {
            return PictureLinksOutcome.Refused(OpStatus.Invalid);
        }

        Guid[] asked = [.. messageIds.Distinct()];
        DateTimeOffset now = _time.GetUtcNow();
        Dictionary<Guid, OpStatus> answers = asked.ToDictionary(static id => id, static _ => OpStatus.NotFound);
        List<PictureSource> given = [];
        PictureGrant? grant = null;
        bool written = false;
        try
        {
            _ = await _store
                .ReadForLinksAsync(
                    context.OrganizationId,
                    asked,
                    now,
                    found =>
                    {
                        List<PictureSource> allowed = [];
                        foreach (PictureSource source in found)
                        {
                            if (intent == PictureLinkIntent.Download && source.SharingBlocked)
                            {
                                answers[source.MessageId] = OpStatus.Forbidden;
                            }
                            else
                            {
                                allowed.Add(source);
                            }
                        }

                        grant = _limiter.Take(context.OrganizationId, context.MemberId, [.. allowed.Select(static s => s.MessageId)]);
                        foreach (PictureSource source in allowed)
                        {
                            if (grant.Allowed.Contains(source.MessageId))
                            {
                                given.Add(source);
                            }
                            else
                            {
                                answers[source.MessageId] = OpStatus.RateLimited;
                            }
                        }

                        return AuditLinks(context, intent, given, grant.ReportLimit, now);
                    },
                    ct)
                .ConfigureAwait(false);
            written = true;
        }
        finally
        {
            if (!written && grant is not null)
            {
                _limiter.GiveBack(context.OrganizationId, context.MemberId, grant);
            }
        }

        Dictionary<Guid, StorageLink> links = await this.IssueAsync(context.OrganizationId, given, ct).ConfigureAwait(false);
        bool named = intent != PictureLinkIntent.Tiles;
        Dictionary<Guid, PictureSource> sources = given.ToDictionary(static s => s.MessageId);
        return new PictureLinksOutcome(
            OpStatus.Ok,
            [
                .. asked.Select(id => links.TryGetValue(id, out StorageLink? link)
                    ? new PictureLinkResult(id, OpStatus.Ok, link.Url, named ? sources[id].FileName : string.Empty)
                    : new PictureLinkResult(id, sources.ContainsKey(id) ? OpStatus.Unavailable : answers[id], string.Empty, string.Empty)),
            ]);
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.CompliancePictureRead) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    // One row for each sender of a tile batch, with the sender as target; one row for a picture opened or downloaded.
    private static List<AuditLogEntry> AuditLinks(
        RequestContext context,
        PictureLinkIntent intent,
        List<PictureSource> given,
        bool limitReached,
        DateTimeOffset now)
    {
        List<AuditLogEntry> rows = [];
        if (intent == PictureLinkIntent.Tiles)
        {
            foreach (IGrouping<Guid, PictureSource> sender in given.GroupBy(static s => s.SenderId))
            {
                rows.Add(Audit(
                    context,
                    AuditAction.PictureLinksGiven,
                    AuditDetail.PictureLinks([.. sender.Select(static s => s.MessageId)]),
                    now,
                    new MemberId(sender.Key)));
            }
        }
        else
        {
            AuditAction action = intent == PictureLinkIntent.Open ? AuditAction.PictureOpened : AuditAction.PictureDownloaded;
            rows.AddRange(given.Select(s => Audit(context, action, AuditDetail.Picture(s.MessageId, s.RoomId), now, new MemberId(s.SenderId))));
        }

        if (limitReached)
        {
            rows.Add(Audit(context, AuditAction.PictureLinksGiven, AuditDetail.PictureLimitReached(HourLimit), now));
        }

        return rows;
    }

    private static AuditLogEntry Audit(
        RequestContext context,
        AuditAction action,
        string? detail,
        DateTimeOffset now,
        MemberId? sender = null)
        => AuditLogEntry.Create(context.OrganizationId, context.MemberId, action, now, targetMemberId: sender, detailJson: detail);

    // What is not ready when the shared limit ends has no entry: the caller may ask again.
    private async Task<Dictionary<Guid, StorageLink>> IssueAsync(
        OrganizationId organizationId,
        List<PictureSource> sources,
        CancellationToken ct)
    {
        Dictionary<Guid, StorageLink> links = [];
        if (_links is null || sources.Count == 0)
        {
            return links;
        }

        using CancellationTokenSource limit = new(s_linkLimit, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using SemaphoreSlim slots = new(LinksAtOnce);
        long expiresAt = _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime).ToUnixTimeMilliseconds();
        StorageLink?[] issued = await Task
            .WhenAll(sources.Select(source => this.IssueOneAsync(
                new StoragePresignTicket
                {
                    Method = StoragePresignMethod.Get,
                    OrganizationId = organizationId,
                    ObjectId = source.ObjectId,
                    ObjectKey = source.ObjectKey,
                    ContentType = source.ContentType,
                    SizeBytes = source.SizeBytes,
                    ExpiresAtUnixMs = expiresAt,
                },
                slots,
                linked.Token,
                ct)))
            .ConfigureAwait(false);
        for (int i = 0; i < issued.Length; i++)
        {
            if (issued[i] is { } link)
            {
                links[sources[i].MessageId] = link;
            }
        }

        return links;
    }

    private async Task<StorageLink?> IssueOneAsync(
        StoragePresignTicket ticket,
        SemaphoreSlim slots,
        CancellationToken limited,
        CancellationToken ct)
    {
        try
        {
            await slots.WaitAsync(limited).ConfigureAwait(false);
            try
            {
                return await _links!.IssueAsync(ticket, limited).ConfigureAwait(false);
            }
            finally
            {
                _ = slots.Release();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
