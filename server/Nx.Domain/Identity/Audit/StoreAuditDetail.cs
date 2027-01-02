// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Audit;

/// <summary>
/// The details that are built inside a store, from what the store reads or decides in the transaction of the audit row.
/// </summary>
public static class StoreAuditDetail
{
    /// <summary>A created organization unit: its kind as an integer.</summary>
    public static string OrganizationUnitCreated(OrganizationUnitKind kind)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Kind, (int)kind));

    /// <summary>How many members a change of a unit added and removed, and how many joined and left its room.</summary>
    public static string OrganizationUnitMembersChanged(int added, int removed, int roomAdded, int roomRemoved)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Added, added);
            w.WriteNumber(AuditDetailKeys.Removed, removed);
            w.WriteNumber(AuditDetailKeys.RoomAdded, roomAdded);
            w.WriteNumber(AuditDetailKeys.RoomRemoved, roomRemoved);
        });

    /// <summary>Whether an administrator made a member an owner of a room, as <c>1</c> or <c>0</c>.</summary>
    public static string RoomRole(RoomMemberRole role)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Owner, role == RoomMemberRole.Owner ? 1 : 0));

    /// <summary>Whether an administrator closed a room, as <c>1</c> or <c>0</c>.</summary>
    public static string RoomClosed(bool isClosed)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Closed, isClosed ? 1 : 0));

    /// <summary>A page of rooms an overseer listed: how many rows and the cursor it started after.</summary>
    public static string OverseeRoomsListed(int count, RoomId afterRoomId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Count, count);
            if (afterRoomId.IsEmpty)
            {
                w.WriteNull(AuditDetailKeys.AfterRoomId);
            }
            else
            {
                w.WriteString(AuditDetailKeys.AfterRoomId, afterRoomId.Value);
            }
        });

    /// <summary>A page of a room an overseer read: what was asked for and which sequence numbers were given.</summary>
    public static string OverseeRoomRead(long beforeSeq, int limit, long fromSeq, long toSeq, int count)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.BeforeSeq, beforeSeq);
            w.WriteNumber(AuditDetailKeys.Limit, limit);
            w.WriteNumber(AuditDetailKeys.FromSeq, fromSeq);
            w.WriteNumber(AuditDetailKeys.ToSeq, toSeq);
            w.WriteNumber(AuditDetailKeys.Count, count);
        });

    /// <summary>A message a moderator removed: ids and a reason code, never the text.</summary>
    public static string MessageRemovedByModerator(RoomId roomId, MessageId messageId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.Reason, "moderator_remove");
            w.WriteString(AuditDetailKeys.RoomId, roomId.Value);
            w.WriteString(AuditDetailKeys.MessageId, messageId.Value);
        });

    /// <summary>Something that happened to a channel account: its id.</summary>
    public static string ChannelAccount(Guid channelAccountId)
        => AuditDetailJson.Write(w => w.WriteString(AuditDetailKeys.ChannelAccountId, channelAccountId));

    /// <summary>A proxy assigned to a channel account, or taken from it.</summary>
    public static string ChannelAccountProxy(Guid channelAccountId, Guid proxyId, bool removed)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ChannelAccountId, channelAccountId);
            w.WriteString(AuditDetailKeys.ProxyId, proxyId);
            w.WriteBoolean(AuditDetailKeys.Removed, removed);
        });

    /// <summary>Something that happened to a proxy: its id.</summary>
    public static string EgressProxy(Guid proxyId)
        => AuditDetailJson.Write(w => w.WriteString(AuditDetailKeys.ProxyId, proxyId));

    /// <summary>Merged contacts: the ids and how many conversations moved, never a name, phone or provider id.</summary>
    public static string ContactsMerged(Guid survivorId, IReadOnlyList<Guid> mergedIds, int conversationCount)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.SurvivorId, survivorId);
            AuditDetailJson.WriteIds(w, AuditDetailKeys.MergedIds, mergedIds);
            w.WriteNumber(AuditDetailKeys.ConversationCount, conversationCount);
        });
}
