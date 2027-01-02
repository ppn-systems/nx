// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Contracts.Identity.Announcements.C2S;
using Nx.Contracts.Identity.Announcements.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Organizations;

/// <summary>Announcements.</summary>
internal sealed class AnnouncementSocketClient : IAnnouncementSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public AnnouncementSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<AnnouncementSnapshot> Announcements)> ListMyAnnouncementsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListMyAnnouncements, ListMyAnnouncementsReply, (OpStatus, IReadOnlyList<AnnouncementSnapshot>)>(
            static _ => { },
            static reply => (reply.Status, CopyMine(reply)),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DismissAnnouncement>(req => req.AnnouncementId = announcementId, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<ManagedAnnouncementSnapshot> Announcements, bool HasMore)> ListAnnouncementsAsync(
        ManagedAnnouncementSnapshot? after = null,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListAnnouncements, ListAnnouncementsReply, (OpStatus, IReadOnlyList<ManagedAnnouncementSnapshot>, bool)>(
            req => PopulatePage(req, after),
            static reply => (reply.Status, CopyManaged(reply), reply.HasMore),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<OpStatus> CreateAnnouncementAsync(AnnouncementText text, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _channel.SendMutationAsync<CreateAnnouncement>(req => Populate(req, text), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateAnnouncementAsync(Guid announcementId, AnnouncementText text, DateTimeOffset seenUpdatedAt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _channel.SendMutationAsync<UpdateAnnouncement>(req => Populate(req, announcementId, text, seenUpdatedAt), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> EndAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
        => _channel.SendMutationAsync<EndAnnouncement>(req => req.AnnouncementId = announcementId, ct);

    /// <inheritdoc />
    public Task<OpStatus> WithdrawAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
        => _channel.SendMutationAsync<WithdrawAnnouncement>(req => req.AnnouncementId = announcementId, ct);

    /// <inheritdoc />
    public IDisposable SubscribeAnnouncementsChanged(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<AnnouncementsChangedEvent>(_ => callback());
    }

    internal static void PopulatePage(ListAnnouncements req, ManagedAnnouncementSnapshot? after)
    {
        req.BeforeEndsAtUnixMs = after?.EndsAt.ToUnixTimeMilliseconds() ?? 0;
        req.BeforeAnnouncementId = after?.AnnouncementId ?? Guid.Empty;
    }

    // Trimmed like the service does, so stray whitespace cannot push a valid text over the exact wire bound.
    internal static void Populate(CreateAnnouncement req, AnnouncementText text)
    {
        req.Title = text.Title.Trim();
        req.Body = NormalizeBody(text.Body);
        req.Level = text.Level;
        req.StartsAtUnixMs = text.StartsAt?.ToUnixTimeMilliseconds() ?? 0;
        req.EndsAtUnixMs = text.EndsAt.ToUnixTimeMilliseconds();
    }

    internal static void Populate(UpdateAnnouncement req, Guid announcementId, AnnouncementText text, DateTimeOffset seenUpdatedAt)
    {
        req.AnnouncementId = announcementId;
        req.SeenUpdatedAtUnixMs = seenUpdatedAt.ToUnixTimeMilliseconds();
        req.Title = text.Title.Trim();
        req.Body = NormalizeBody(text.Body);
        req.Level = text.Level;
        req.StartsAtUnixMs = text.StartsAt?.ToUnixTimeMilliseconds() ?? 0;
        req.EndsAtUnixMs = text.EndsAt.ToUnixTimeMilliseconds();
    }

    internal static IReadOnlyList<AnnouncementSnapshot> CopyMine(ListMyAnnouncementsReply reply)
    {
        if (reply.Status != OpStatus.Ok || reply.Announcements is not { Length: > 0 } wire)
        {
            return [];
        }

        List<AnnouncementSnapshot> rows = new(wire.Length);
        foreach (AnnouncementWire? item in wire)
        {
            if (item is not null)
            {
                rows.Add(new AnnouncementSnapshot(
                    item.AnnouncementId,
                    item.Title ?? string.Empty,
                    item.Body ?? string.Empty,
                    item.Level,
                    DateTimeOffset.FromUnixTimeMilliseconds(item.StartsAtUnixMs),
                    DateTimeOffset.FromUnixTimeMilliseconds(item.EndsAtUnixMs),
                    item.Dismissed));
            }
        }

        return rows;
    }

    internal static IReadOnlyList<ManagedAnnouncementSnapshot> CopyManaged(ListAnnouncementsReply reply)
    {
        if (reply.Status != OpStatus.Ok || reply.Announcements is not { Length: > 0 } wire)
        {
            return [];
        }

        List<ManagedAnnouncementSnapshot> rows = new(wire.Length);
        foreach (AdminAnnouncementWire? item in wire)
        {
            if (item is not null)
            {
                rows.Add(new ManagedAnnouncementSnapshot(
                    item.AnnouncementId,
                    item.Title ?? string.Empty,
                    item.Body ?? string.Empty,
                    item.Level,
                    DateTimeOffset.FromUnixTimeMilliseconds(item.StartsAtUnixMs),
                    DateTimeOffset.FromUnixTimeMilliseconds(item.EndsAtUnixMs),
                    item.State,
                    item.AuthorName ?? string.Empty,
                    item.AuthorErased,
                    item.ConfirmedCount,
                    DateTimeOffset.FromUnixTimeMilliseconds(item.UpdatedAtUnixMs)));
            }
        }

        return rows;
    }

    private static string NormalizeBody(string body) => body.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
}
