// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Storage;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Storage;

/// <summary>The detail of the audit rows of stored files: the file library and the storage limit.</summary>
internal static class FileAuditDetail
{
    /// <summary>Old and new storage limit in bytes; <c>0</c> is none.</summary>
    public static string StorageLimit(long beforeBytes, long afterBytes)
        => AuditDetailJson.Write(w =>
        {
            w.WriteStartObject(AuditDetailKeys.Before);
            w.WriteNumber(AuditDetailKeys.StorageLimitBytes, beforeBytes);
            w.WriteEndObject();
            w.WriteStartObject(AuditDetailKeys.After);
            w.WriteNumber(AuditDetailKeys.StorageLimitBytes, afterBytes);
            w.WriteEndObject();
        });

    /// <summary>A shown page of the file library: the filters as ids and numbers, how many rows, how many from 1-1.</summary>
    public static string FileList(LibraryListFilter filter, int count, int fromDirect)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Sort, (byte)filter.Sort);
            if (filter.Place != LibraryPlace.Any)
            {
                w.WriteNumber(AuditDetailKeys.PlaceKind, (byte)filter.Place);
            }

            if (filter.Kind != LibraryFileKind.Any)
            {
                w.WriteNumber(AuditDetailKeys.MediaKind, (byte)filter.Kind);
            }

            if (filter.SenderId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.SenderId, filter.SenderId);
            }

            if (filter.RoomId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.RoomId, filter.RoomId);
            }

            // A customer conversation stands under the key of a room, as on the rows of one file.
            if (filter.ConversationId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.RoomId, filter.ConversationId);
            }

            if (filter.SenderContactId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.ContactId, filter.SenderContactId);
            }

            if (filter.FromUtc is { } from)
            {
                w.WriteNumber(AuditDetailKeys.FromUnixMs, from.ToUnixTimeMilliseconds());
            }

            if (filter.ToUtc is { } to)
            {
                w.WriteNumber(AuditDetailKeys.ToUnixMs, to.ToUnixTimeMilliseconds());
            }

            if (filter.MinSizeBytes > 0)
            {
                w.WriteNumber(AuditDetailKeys.MinSizeBytes, filter.MinSizeBytes);
            }

            w.WriteNumber(AuditDetailKeys.Count, count);
            w.WriteNumber(AuditDetailKeys.FromDirect, fromDirect);
        });

    /// <summary>The files of one sender whose links for tiles were given: object ids and their number.</summary>
    public static string FileLinks(IReadOnlyList<Guid> objectIds)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Count, objectIds.Count);
            AuditDetailJson.WriteIds(w, AuditDetailKeys.ObjectIds, objectIds);
        });

    /// <summary>Files whose links were refused: closed ones, staff records and exports.</summary>
    public static string FileRefused(IReadOnlyList<Guid> objectIds)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.RefusedCount, objectIds.Count);
            AuditDetailJson.WriteIds(w, AuditDetailKeys.ObjectIds, objectIds);
        });

    /// <summary>One file that was opened or downloaded. An empty id is left out.</summary>
    public static string LibraryFile(Guid objectId, Guid messageId, Guid placeId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ObjectId, objectId);
            if (messageId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.MessageId, messageId);
            }

            if (placeId != Guid.Empty)
            {
                w.WriteString(AuditDetailKeys.RoomId, placeId);
            }
        });

    /// <summary>One file that was deleted from a message: ids and its size, never its name.</summary>
    public static string FileDeleted(Guid objectId, Guid messageId, Guid roomId, long sizeBytes)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ObjectId, objectId);
            w.WriteString(AuditDetailKeys.MessageId, messageId);
            w.WriteString(AuditDetailKeys.RoomId, roomId);
            w.WriteNumber(AuditDetailKeys.SizeBytes, sizeBytes);
        });

    /// <summary>The hour's limit of files was reached.</summary>
    public static string FileLimitReached(int limit)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.FileLimit, limit));
}
