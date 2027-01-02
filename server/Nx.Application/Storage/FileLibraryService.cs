// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// The files of the organization, for whoever holds <see cref="Permissions.ComplianceFileRead"/>. Nothing is answered before
/// its audit row is written, and audit rows hold ids and numbers only.
/// </summary>
public sealed class FileLibraryService : IFileLibraryService
{
    /// <summary>Rows of a page when the request names none.</summary>
    public const int PageSize = 50;

    /// <summary>Most rows of a page.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Most files of one link request.</summary>
    public const int MaxLinks = 12;

    /// <summary>Senders listed by the figures.</summary>
    public const int FigureSenders = 20;

    /// <summary>Rooms and conversations listed by the figures.</summary>
    public const int FigurePlaces = 100;

    /// <summary>Different files a member is given links to in an hour.</summary>
    public const int HourLimit = LibraryLinkLimiter.Limit;

    // Links asked of the sidecar at the same time.
    private const int LinksAtOnce = 3;

    // Shared by all links of a request, shorter than the handler's limit with room for its database work.
    private static readonly TimeSpan s_linkLimit = TimeSpan.FromSeconds(3);

    private readonly IFileLibraryStore _store;
    private readonly IStorageLinkIssuer? _links;
    private readonly TimeProvider _time;
    private readonly LibraryLinkLimiter _limiter;
    private readonly StorageFiguresCache<LibraryFigures> _figures;

    /// <summary>Initializes a new <see cref="FileLibraryService"/>.</summary>
    public FileLibraryService(IFileLibraryStore store, IStorageLinkIssuer? links, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _links = links;
        _time = time;
        _limiter = new LibraryLinkLimiter(time);
        _figures = new StorageFiguresCache<LibraryFigures>(time);
    }

    /// <inheritdoc />
    public async Task<LibraryListOutcome> ListAsync(RequestContext context, LibraryListFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return LibraryListOutcome.Refused(guard);
        }

        if (!Enum.IsDefined(filter.Sort)
            || !Enum.IsDefined(filter.Place)
            || !Enum.IsDefined(filter.Kind)
            || filter.MinSizeBytes < 0
            || filter.AfterSizeBytes < 0
            || filter.Limit < 0
            || HasMixedFilters(filter)
            || (filter.FromUtc is { } from && filter.ToUtc is { } to && from >= to))
        {
            return LibraryListOutcome.Refused(OpStatus.Invalid);
        }

        int limit = filter.Limit == 0 ? PageSize : Math.Min(filter.Limit, MaxPageSize);
        DateTimeOffset now = _time.GetUtcNow();
        IReadOnlyList<LibraryFileRow>? rows = await _store
            .ListAsync(
                context.OrganizationId,
                filter with { Limit = limit + 1 },
                now,
                found =>
                {
                    int shown = Math.Min(found.Count, limit);
                    int direct = found.Take(shown).Count(static r => r.Place == LibraryPlace.Direct);
                    return Audit(context, AuditAction.FileListViewed, AuditDetail.FileList(filter, shown, direct), now);
                },
                ct)
            .ConfigureAwait(false);
        if (rows is null)
        {
            return LibraryListOutcome.Refused(OpStatus.Invalid);
        }

        return rows.Count > limit
            ? new LibraryListOutcome(OpStatus.Ok, [.. rows.Take(limit).Select(r => Shown(context, r))], true)
            : new LibraryListOutcome(OpStatus.Ok, [.. rows.Select(r => Shown(context, r))], false);
    }

    /// <inheritdoc />
    public async Task<LibraryFiguresOutcome> GetFiguresAsync(RequestContext context, CancellationToken ct = default)
    {
        // Before the cache: a figure already held is for the same right only.
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return new LibraryFiguresOutcome(guard, null, default);
        }

        OrganizationId organizationId = context.OrganizationId;
        FiguresSnapshot<LibraryFigures> snapshot = await _figures
            .GetAsync(
                organizationId,
                token => _store.GetFiguresAsync(organizationId, _time.GetUtcNow(), FigureSenders, FigurePlaces, token),
                ct)
            .ConfigureAwait(false);
        await _store
            .RecordAsync(organizationId, Audit(context, AuditAction.FileFiguresViewed, null, _time.GetUtcNow()), ct)
            .ConfigureAwait(false);
        return new LibraryFiguresOutcome(OpStatus.Ok, Shown(context, snapshot.Sums), snapshot.ReadAt);
    }

    /// <inheritdoc />
    public async Task<LibraryLinksOutcome> IssueLinksAsync(
        RequestContext context,
        IReadOnlyList<Guid> objectIds,
        LibraryLinkIntent intent,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return LibraryLinksOutcome.Refused(guard);
        }

        if (!Enum.IsDefined(intent)
            || objectIds.Count == 0
            || objectIds.Count > (intent == LibraryLinkIntent.Tiles ? MaxLinks : 1))
        {
            return LibraryLinksOutcome.Refused(OpStatus.Invalid);
        }

        Guid[] asked = [.. objectIds.Distinct()];
        DateTimeOffset now = _time.GetUtcNow();
        Dictionary<Guid, OpStatus> answers = asked.ToDictionary(static id => id, static _ => OpStatus.NotFound);
        List<LibrarySource> given = [];
        List<LibrarySource> refused = [];
        LibraryGrant? grant = null;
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
                        List<LibrarySource> allowed = [];
                        foreach (LibrarySource source in found)
                        {
                            // Closed files, staff records and exports: refused to everyone, with nothing signed.
                            if (!FileLibraryPolicy.MayOpen(source.Place, source.RoomKind, source.Purpose))
                            {
                                answers[source.ObjectId.Value] = OpStatus.Forbidden;
                                refused.Add(source);
                            }
                            else if (intent == LibraryLinkIntent.Download && source.SharingBlocked)
                            {
                                answers[source.ObjectId.Value] = OpStatus.Forbidden;
                            }
                            else
                            {
                                allowed.Add(source);
                            }
                        }

                        grant = _limiter.Take(context.OrganizationId, context.MemberId, [.. allowed.Select(static s => s.ObjectId.Value)]);
                        foreach (LibrarySource source in allowed)
                        {
                            if (grant.Allowed.Contains(source.ObjectId.Value))
                            {
                                given.Add(source);
                            }
                            else
                            {
                                answers[source.ObjectId.Value] = OpStatus.RateLimited;
                            }
                        }

                        return AuditLinks(context, intent, given, refused, grant.ReportLimit, now);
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

        Dictionary<Guid, StorageLink> links = [];
        try
        {
            links = await this.IssueAsync(context.OrganizationId, given, ct).ConfigureAwait(false);
        }
        finally
        {
            // A file that got no link does not use up the hour.
            if (grant is not null)
            {
                _limiter.GiveBack(
                    context.OrganizationId,
                    context.MemberId,
                    grant with { NewlyCounted = [.. grant.NewlyCounted.Where(id => !links.ContainsKey(id))], ReportLimit = false });
            }
        }

        bool named = intent != LibraryLinkIntent.Tiles;
        Dictionary<Guid, LibrarySource> sources = given.ToDictionary(static s => s.ObjectId.Value);
        return new LibraryLinksOutcome(
            OpStatus.Ok,
            [
                .. asked.Select(id => links.TryGetValue(id, out StorageLink? link)
                    ? new LibraryLinkResult(
                        id,
                        OpStatus.Ok,
                        link.Url,
                        named ? sources[id].FileName : string.Empty,
                        named ? Masked(sources[id].GroupMemberName) : string.Empty)
                    : new LibraryLinkResult(
                        id,
                        sources.ContainsKey(id) ? OpStatus.Unavailable : answers[id],
                        string.Empty,
                        string.Empty,
                        string.Empty)),
            ]);
    }

    /// <summary>Drops the held figures of an organization, after files of it were deleted.</summary>
    public void Forget(OrganizationId organizationId) => _figures.Forget(organizationId);

    // A conversation and a contact each stand alone, beside none of each other, a room or a member.
    private static bool HasMixedFilters(LibraryListFilter filter)
        => (filter.ConversationId != Guid.Empty || filter.SenderContactId != Guid.Empty)
            && (filter.RoomId != Guid.Empty || filter.SenderId != Guid.Empty
                || (filter.ConversationId != Guid.Empty && filter.SenderContactId != Guid.Empty));

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.ComplianceFileRead) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    // One row for each sender of a tile batch, with the sender as target when it is a member; one row for a file opened or
    // downloaded.
    private static List<AuditLogEntry> AuditLinks(
        RequestContext context,
        LibraryLinkIntent intent,
        List<LibrarySource> given,
        List<LibrarySource> refused,
        bool limitReached,
        DateTimeOffset now)
    {
        List<AuditLogEntry> rows = [];
        if (intent == LibraryLinkIntent.Tiles)
        {
            foreach (IGrouping<Guid, LibrarySource> sender in given.GroupBy(static s => s.SenderId))
            {
                rows.Add(Audit(
                    context,
                    AuditAction.FileLinksGiven,
                    AuditDetail.FileLinks([.. sender.Select(static s => s.ObjectId.Value)]),
                    now,
                    Member(sender.Key)));
            }
        }
        else
        {
            AuditAction action = intent == LibraryLinkIntent.Open ? AuditAction.FileOpened : AuditAction.FileDownloaded;
            rows.AddRange(given.Select(s => Audit(
                context, action, AuditDetail.LibraryFile(s.ObjectId.Value, s.MessageId, s.PlaceId), now, Member(s.SenderId))));
        }

        if (refused.Count > 0)
        {
            rows.Add(Audit(
                context, AuditAction.FileLinksGiven, AuditDetail.FileRefused([.. refused.Select(static s => s.ObjectId.Value)]), now));
        }

        if (limitReached)
        {
            rows.Add(Audit(context, AuditAction.FileLinksGiven, AuditDetail.FileLimitReached(HourLimit), now));
        }

        return rows;
    }

    private static MemberId? Member(Guid id) => id == Guid.Empty ? null : new MemberId(id);

    private static AuditLogEntry Audit(
        RequestContext context,
        AuditAction action,
        string? detail,
        DateTimeOffset now,
        MemberId? sender = null)
        => AuditLogEntry.Create(context.OrganizationId, context.MemberId, action, now, targetMemberId: sender, detailJson: detail);

    // A customer's shown name is often their phone number, which a list does not show whole.
    private static string Masked(string name)
        => VietnamesePhoneDetector.TryDetect(name, out string phone) ? CustomerBookRules.MaskPhone(phone) : name;

    // A private channel is named only where the page of chat rooms would name it to the same member: with the right to
    // administer rooms, and not once it is deleted.
    private static bool MayName(RequestContext context, bool isDeleted)
        => !isDeleted && RoomAdministrationPolicy.CanAdminister(context.Permissions);

    private static LibraryFileRow Shown(RequestContext context, LibraryFileRow row)
    {
        LibraryFileRow shown = row with
        {
            PlaceName = row.Place == LibraryPlace.Customer ? Masked(row.PlaceName) : row.PlaceName,
            SenderName = row.SenderIsCustomer ? Masked(row.SenderName) : row.SenderName,
            MayOpen = FileLibraryPolicy.MayOpen(row.Place, row.RoomKind, row.Purpose),
        };
        // Of a staff record's file and of an export: kind, size and time only.
        if (row.Place is LibraryPlace.StaffRecord or LibraryPlace.DataExport)
        {
            return shown with { ContentType = string.Empty, Width = 0, Height = 0, IsAlsoElsewhere = false };
        }

        if (!FileLibraryPolicy.IsClosed(row.Place, row.RoomKind, row.Purpose))
        {
            return shown;
        }

        // Of a closed file: who, when, kind and size. A 1-1 room has no name and no id here.
        bool named = row.PlaceIsPrivate && MayName(context, row.PlaceIsDeleted);
        return shown with
        {
            MessageId = Guid.Empty,
            PlaceId = named ? row.PlaceId : Guid.Empty,
            PlaceName = named ? row.PlaceName : string.Empty,
            PlaceIsArchived = false,
            PlaceIsDeleted = false,
            FileName = string.Empty,
            ContentType = string.Empty,
            Width = 0,
            Height = 0,
            HasText = false,
            IsAlsoElsewhere = false,
        };
    }

    private static LibraryFigures Shown(RequestContext context, LibraryFigures figures)
        => figures with
        {
            Senders = [.. figures.Senders.Select(static s => s.IsCustomer ? s with { Name = Masked(s.Name) } : s)],
            Places =
            [
                .. figures.Places.Select(p => p.Place == LibraryPlace.Customer
                    ? p with { Name = Masked(p.Name) }
                    : p.IsPrivate && !MayName(context, p.IsDeleted)
                        ? p with { PlaceId = Guid.Empty, Name = string.Empty, IsArchived = false, IsDeleted = false }
                        : p),
            ],
        };

    // What is not ready when the shared limit ends has no entry: the caller may ask again.
    private async Task<Dictionary<Guid, StorageLink>> IssueAsync(
        OrganizationId organizationId,
        List<LibrarySource> sources,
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
                links[sources[i].ObjectId.Value] = link;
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
