// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity;

/// <summary>
/// Builds audit <c>detail_json</c> documents. Accepts only role slugs, permission node strings and integers;
/// deliberately has no overload for profile text, passwords, tokens or message content.
/// </summary>
internal static class AuditDetail
{
    public static string RoleUpserted(
        string slug,
        short priority,
        IReadOnlyList<string> permissions,
        IReadOnlyList<string> inherits)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("slug", slug);
            w.WriteNumber("priority", priority);
            WriteStrings(w, "permissions", permissions);
            WriteStrings(w, "inherits", inherits);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Owner added by the operator's explicit setting: a fixed marker, no values.</summary>
    public static string OwnerAddedByOperator() => """{"via":"operatorAddOwner"}""";

    /// <summary>How many customers an export holds and which kinds of filter were set; never a name, number or search text.</summary>
    public static string CustomerListExported(int count, IReadOnlyList<string> filterKinds)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("count", count);
            WriteStrings(w, "filters", filterKinds);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>A poll act: its kind, the ids it is about and, when it was refused, the code. Never a question, option or choice.</summary>
    public static string ChannelPollAction(byte kind, Guid conversationId, Guid requestId, Guid? messageId, string? refusal = null)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("pollAct", kind == 1 ? "vote" : kind == 2 ? "end" : "create");
            w.WriteString("conversationId", conversationId);
            w.WriteString("requestId", requestId);
            if (messageId is { } message)
            {
                w.WriteString("messageId", message);
            }

            if (refusal is not null)
            {
                w.WriteString("pollLimit", refusal);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>The names of the changed fields of a staff record, never their values.</summary>
    public static string StaffFieldsChanged(IReadOnlyList<string> fields)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            WriteStrings(w, "fields", fields);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>The kind of staff-record row and what happened to it.</summary>
    public static string StaffRowChanged(string row, string change)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("row", row);
            w.WriteString("change", change);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>A reminder of a staff record: its kind, and until when it is hidden (<c>yyyymmdd</c>, <c>0</c> for shown).</summary>
    public static string StaffReminderChanged(string reminder, int hiddenUntil)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("reminder", reminder);
            w.WriteString("change", hiddenUntil == 0 ? "shown" : "hidden");
            if (hiddenUntil != 0)
            {
                w.WriteNumber("hiddenUntil", hiddenUntil);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Which protected value was opened, never the value.</summary>
    public static string StaffValueRevealed(string field)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("value", field);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>
    /// The leaving date of a deleted record (<c>yyyymmdd</c>, <c>0</c> for none), the term applied and how many files of
    /// each kind went with it.
    /// </summary>
    public static string StaffRecordDeleted(int leavingDate, int termMonths, IReadOnlyList<StaffFileKind> files)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("leavingDate", leavingDate);
            w.WriteNumber("termMonths", termMonths);
            foreach (IGrouping<StaffFileKind, StaffFileKind> kind in files.GroupBy(k => k).OrderBy(g => g.Key))
            {
                w.WriteNumber("files" + kind.Key, kind.Count());
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>A file of a staff record that was added, opened, downloaded or deleted: its id and kind, never its name.</summary>
    public static string StaffFile(Guid fileId, StaffFileKind kind)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("fileId", fileId);
            w.WriteNumber("fileKind", (byte)kind);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>A changed file: the names of the changed fields, and the kind before and after.</summary>
    public static string StaffFileChanged(Guid fileId, IReadOnlyList<string> fields, StaffFileKind before, StaffFileKind after)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("fileId", fileId);
            WriteStrings(w, "fields", fields);
            w.WriteStartObject("before");
            w.WriteNumber("fileKind", (byte)before);
            w.WriteEndObject();
            w.WriteStartObject("after");
            w.WriteNumber("fileKind", (byte)after);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Old and new retention term of staff records in months; <c>0</c> is not set.</summary>
    public static string StaffRetentionChanged(int beforeMonths, int afterMonths)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("before", beforeMonths);
            w.WriteNumber("after", afterMonths);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>How many customers a file added.</summary>
    public static string CustomersImported(int count)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("count", count);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Old and new storage limit in bytes; <c>0</c> is none.</summary>
    public static string StorageLimit(long beforeBytes, long afterBytes)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteStartObject("before");
            w.WriteNumber("storageLimitBytes", beforeBytes);
            w.WriteEndObject();
            w.WriteStartObject("after");
            w.WriteNumber("storageLimitBytes", afterBytes);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>A shown page of the file library: the filters as ids and numbers, how many rows, how many from 1-1.</summary>
    public static string FileList(LibraryListFilter filter, int count, int fromDirect)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("sort", (byte)filter.Sort);
            if (filter.Place != LibraryPlace.Any)
            {
                w.WriteNumber("placeKind", (byte)filter.Place);
            }

            if (filter.Kind != LibraryFileKind.Any)
            {
                w.WriteNumber("mediaKind", (byte)filter.Kind);
            }

            if (filter.SenderId != Guid.Empty)
            {
                w.WriteString("senderId", filter.SenderId);
            }

            if (filter.RoomId != Guid.Empty)
            {
                w.WriteString("roomId", filter.RoomId);
            }

            // A customer conversation stands under the key of a room, as on the rows of one file.
            if (filter.ConversationId != Guid.Empty)
            {
                w.WriteString("roomId", filter.ConversationId);
            }

            if (filter.SenderContactId != Guid.Empty)
            {
                w.WriteString("contactId", filter.SenderContactId);
            }

            if (filter.FromUtc is { } from)
            {
                w.WriteNumber("fromUnixMs", from.ToUnixTimeMilliseconds());
            }

            if (filter.ToUtc is { } to)
            {
                w.WriteNumber("toUnixMs", to.ToUnixTimeMilliseconds());
            }

            if (filter.MinSizeBytes > 0)
            {
                w.WriteNumber("minSizeBytes", filter.MinSizeBytes);
            }

            w.WriteNumber("count", count);
            w.WriteNumber("fromDirect", fromDirect);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>The files of one sender whose links for tiles were given: object ids and their number.</summary>
    public static string FileLinks(IReadOnlyList<Guid> objectIds)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("count", objectIds.Count);
            w.WriteStartArray("objectIds");
            for (int i = 0; i < objectIds.Count; i++)
            {
                w.WriteStringValue(objectIds[i]);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Files whose links were refused: closed ones, staff records and exports.</summary>
    public static string FileRefused(IReadOnlyList<Guid> objectIds)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("refusedCount", objectIds.Count);
            w.WriteStartArray("objectIds");
            for (int i = 0; i < objectIds.Count; i++)
            {
                w.WriteStringValue(objectIds[i]);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>One file that was opened or downloaded. An empty id is left out.</summary>
    public static string LibraryFile(Guid objectId, Guid messageId, Guid placeId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("objectId", objectId);
            if (messageId != Guid.Empty)
            {
                w.WriteString("messageId", messageId);
            }

            if (placeId != Guid.Empty)
            {
                w.WriteString("roomId", placeId);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>One file that was deleted from a message: ids and its size, never its name.</summary>
    public static string FileDeleted(Guid objectId, Guid messageId, Guid roomId, long sizeBytes)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("objectId", objectId);
            w.WriteString("messageId", messageId);
            w.WriteString("roomId", roomId);
            w.WriteNumber("sizeBytes", sizeBytes);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>The hour's limit of files was reached.</summary>
    public static string FileLimitReached(int limit)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("fileLimit", limit);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    public static string RoleDeleted(string slug)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("slug", slug);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    public static string MemberRoles(IReadOnlyList<string> roleSlugs)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            WriteStrings(w, "roles", roleSlugs);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Lists the names (never the values) of the member fields an administrator changed.</summary>
    public static string MemberFields(IReadOnlyList<string> fieldNames)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            WriteStrings(w, "fields", fieldNames);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Data-subject request detail: the request kind as an integer only.</summary>
    public static string DataSubjectKind(int kind)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("kind", kind);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Erasure-request detail: the request kind and the request identifier only.</summary>
    public static string DataSubjectErasureRequest(int kind, System.Guid requestId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("kind", kind);
            w.WriteString("requestId", requestId);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Data-subject completion detail: the request identifier only.</summary>
    public static string DataSubjectRequestId(System.Guid requestId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("requestId", requestId);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Friend lookup, request or withdrawal detail: the channel account and request identifiers only.</summary>
    public static string FriendRequest(System.Guid channelAccountId, System.Guid requestId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("channelAccountId", channelAccountId);
            w.WriteString("requestId", requestId);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>
    /// Accepted warning before a sign-in of a channel account: the platform and the version of the text as integers, and
    /// the identifier of the account when it is a known one.
    /// </summary>
    public static string ChannelAccountWarning(ChannelKind kind, int warningVersion, System.Guid? channelAccountId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("channelKind", (int)kind);
            w.WriteNumber("warningVersion", warningVersion);
            if (channelAccountId is { } account)
            {
                w.WriteString("channelAccountId", account);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Answer to a received friend request: ids only.</summary>
    public static string FriendInvite(System.Guid channelAccountId, System.Guid conversationId, System.Guid messageId, System.Guid? requestId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("channelAccountId", channelAccountId);
            w.WriteString("conversationId", conversationId);
            w.WriteString("messageId", messageId);
            if (requestId is { } request)
            {
                w.WriteString("requestId", request);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Refused friend attempt detail: the channel account identifier and the refusal code only.</summary>
    public static string FriendAttemptRefused(System.Guid channelAccountId, int refusal)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteString("channelAccountId", channelAccountId);
            w.WriteNumber("refusal", refusal);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Availability change detail: the new receive status as an integer only.</summary>
    public static string AvailabilityState(int state)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("state", state);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Why the server ended a session by itself, as an integer only.</summary>
    public static string SessionEnded(int reason)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("reason", reason);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>The changed sign-in rules only, each with its old and new number.</summary>
    public static string SignInRules(SignInRules before, SignInRules after)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            WriteChanged(w, "before", before, after);
            WriteChanged(w, "after", after, before);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static void WriteChanged(Utf8JsonWriter w, string name, SignInRules values, SignInRules other)
    {
        w.WriteStartObject(name);
        WriteIfChanged(w, "minPasswordLength", values.MinPasswordLength, other.MinPasswordLength);
        WriteIfChanged(w, "sessionIdleDays", values.SessionIdleDays, other.SessionIdleDays);
        WriteIfChanged(w, "sessionMaxDays", values.SessionMaxDays, other.SessionMaxDays);
        WriteIfChanged(w, "maxDevices", values.MaxDevices, other.MaxDevices);
        w.WriteEndObject();
    }

    private static void WriteIfChanged(Utf8JsonWriter w, string name, int value, int other)
    {
        if (value != other)
        {
            w.WriteNumber(name, value);
        }
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        for (int i = 0; i < values.Count; i++)
        {
            w.WriteStringValue(values[i]);
        }

        w.WriteEndArray();
    }
}
