// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>
/// What the file library page shows. It stands in the address as ids and fixed keywords, never a name.
/// </summary>
public sealed record LibraryFilter
{
    private static readonly (LibraryFileKind Value, string Word)[] s_kinds =
        [(LibraryFileKind.Picture, "picture"), (LibraryFileKind.Video, "video"), (LibraryFileKind.Audio, "audio"), (LibraryFileKind.Document, "document")];

    private static readonly (LibraryPlace Value, string Word)[] s_places =
    [
        (LibraryPlace.Channel, "channels"), (LibraryPlace.Direct, "direct"), (LibraryPlace.Customer, "customers"),
        (LibraryPlace.Profile, "profiles"), (LibraryPlace.StaffRecord, "staff"), (LibraryPlace.DataExport, "exports"),
        (LibraryPlace.Unused, "unused"),
    ];

    // A member and a room narrow the list together; a customer conversation or a contact stands alone.
    private readonly Guid _sender;
    private readonly Guid _room;
    private readonly Guid _conversation;
    private readonly Guid _contact;

    /// <summary>The kind of file, or any.</summary>
    public LibraryFileKind Kind { get; init; }

    /// <summary>The kind of place, or any.</summary>
    public LibraryPlace Place { get; init; }

    /// <summary>The order.</summary>
    public LibrarySort Sort { get; init; } = LibrarySort.Newest;

    /// <summary>The first day, or null.</summary>
    public DateOnly? From { get; init; }

    /// <summary>The last day, or null.</summary>
    public DateOnly? To { get; init; }

    /// <summary>At least this many MB; 0 for any size.</summary>
    public int MinMegabytes { get; init; }

    /// <summary>Only files of this member, in the chosen room if there is one. It drops the conversation and the contact.</summary>
    public Guid SenderId
    {
        get => _sender;
        init
        {
            _sender = value;
            if (value != Guid.Empty)
            {
                _conversation = _contact = Guid.Empty;
            }
        }
    }

    /// <summary>Only files of this room, of the chosen member if there is one. It drops the conversation and the contact.</summary>
    public Guid RoomId
    {
        get => _room;
        init
        {
            _room = value;
            if (value != Guid.Empty)
            {
                _conversation = _contact = Guid.Empty;
            }
        }
    }

    /// <summary>Only files of this customer conversation. It drops the member, the room and the contact.</summary>
    public Guid ConversationId
    {
        get => _conversation;
        init
        {
            _conversation = value;
            if (value != Guid.Empty)
            {
                _sender = _room = _contact = Guid.Empty;
            }
        }
    }

    /// <summary>Only what this contact sent in direct conversations. It drops the member, the room and the conversation.</summary>
    public Guid ContactId
    {
        get => _contact;
        init
        {
            _contact = value;
            if (value != Guid.Empty)
            {
                _sender = _room = _conversation = Guid.Empty;
            }
        }
    }

    /// <summary>Whether the first day is after the last.</summary>
    public bool HasBadDates => this.From > this.To;

    /// <summary>Whether something narrows the list or changes its order.</summary>
    public bool IsAny => this != new LibraryFilter();

    /// <summary>How many parts of the filter are in use.</summary>
    public int Count
        => (this.Kind != LibraryFileKind.Any ? 1 : 0) + (this.Place != LibraryPlace.Any ? 1 : 0)
            + (this.Sort != LibrarySort.Newest ? 1 : 0) + (this.From is not null ? 1 : 0) + (this.To is not null ? 1 : 0)
            + (this.MinMegabytes > 0 ? 1 : 0) + (this.SenderId != Guid.Empty ? 1 : 0) + (this.RoomId != Guid.Empty ? 1 : 0)
            + (this.ConversationId != Guid.Empty ? 1 : 0) + (this.ContactId != Guid.Empty ? 1 : 0);

    /// <summary>
    /// This filter narrowed to a row of the figures' senders, or null for a row that names nobody. A contact narrows to what
    /// they sent; the members of a customer group, who are not told apart, to the group's conversation.
    /// </summary>
    public LibraryFilter? For(LibrarySenderSnapshot sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return sender.Id == Guid.Empty ? null
            : sender.IsGroupMember ? this with { ConversationId = sender.Id }
            : sender.IsCustomer ? this with { ContactId = sender.Id }
            : this with { SenderId = sender.Id };
    }

    /// <summary>
    /// This filter narrowed to a row of the figures' places, or null for a row the list cannot be narrowed to: only a
    /// channel and a customer conversation can.
    /// </summary>
    public LibraryFilter? For(LibraryPlaceSnapshot place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.PlaceId == Guid.Empty ? null
            : place.Place == LibraryPlace.Channel ? this with { RoomId = place.PlaceId }
            : place.Place == LibraryPlace.Customer ? this with { ConversationId = place.PlaceId }
            : null;
    }

    /// <summary>
    /// Reads the filter from the page's address; what it does not know is left out. Of ids that exclude each other, the one
    /// that stands later in the address wins.
    /// </summary>
    public static LibraryFilter FromAddress(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        LibraryFilter filter = new();
        int question = address.IndexOf('?', StringComparison.Ordinal);
        if (question < 0)
        {
            return filter;
        }

        foreach (string part in address[(question + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                continue;
            }

            string value = Uri.UnescapeDataString(part[(equals + 1)..]);
            filter = part[..equals] switch
            {
                "kind" => filter with { Kind = Of(s_kinds, value) },
                "where" => filter with { Place = Of(s_places, value) },
                "sort" => filter with { Sort = value == "biggest" ? LibrarySort.Biggest : LibrarySort.Newest },
                "from" => filter with { From = Day(value) },
                "to" => filter with { To = Day(value) },
                "min" => filter with { MinMegabytes = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0 },
                "sender" => filter with { SenderId = Id(value) },
                "room" => filter with { RoomId = Id(value) },
                "conversation" => filter with { ConversationId = Id(value) },
                "contact" => filter with { ContactId = Id(value) },
                _ => filter,
            };
        }

        return filter;
    }

    /// <summary>The address of the page with this filter, relative to the portal's root.</summary>
    public string ToAddress()
    {
        List<string> parts = [];
        if (this.Kind != LibraryFileKind.Any)
        {
            parts.Add("kind=" + Word(s_kinds, this.Kind));
        }

        if (this.Place != LibraryPlace.Any)
        {
            parts.Add("where=" + Word(s_places, this.Place));
        }

        if (this.Sort == LibrarySort.Biggest)
        {
            parts.Add("sort=biggest");
        }

        if (this.From is { } from)
        {
            parts.Add("from=" + Iso(from));
        }

        if (this.To is { } to)
        {
            parts.Add("to=" + Iso(to));
        }

        if (this.MinMegabytes > 0)
        {
            parts.Add("min=" + this.MinMegabytes.ToString(CultureInfo.InvariantCulture));
        }

        if (this.SenderId != Guid.Empty)
        {
            parts.Add("sender=" + this.SenderId.ToString("D"));
        }

        if (this.RoomId != Guid.Empty)
        {
            parts.Add("room=" + this.RoomId.ToString("D"));
        }

        if (this.ConversationId != Guid.Empty)
        {
            parts.Add("conversation=" + this.ConversationId.ToString("D"));
        }

        if (this.ContactId != Guid.Empty)
        {
            parts.Add("contact=" + this.ContactId.ToString("D"));
        }

        return parts.Count == 0 ? "files" : "files?" + string.Join('&', parts);
    }

    /// <summary>The request for a page: the days are whole days of <paramref name="zone"/>.</summary>
    public LibraryQuery ToQuery(TimeZoneInfo zone, LibraryFileSnapshot? after)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return new LibraryQuery
        {
            Sort = this.Sort,
            Place = this.Place,
            Kind = this.Kind,
            SenderMemberId = this.SenderId,
            RoomId = this.RoomId,
            ConversationId = this.ConversationId,
            SenderContactId = this.ContactId,
            FromUnixMs = this.From is { } from ? StartOf(from, zone) : 0,
            ToUnixMs = this.To is { } to && to < DateOnly.MaxValue ? StartOf(to.AddDays(1), zone) : 0,
            MinSizeBytes = this.MinMegabytes * 1024L * 1024L,
            After = after,
        };
    }

    private static Guid Id(string text) => Guid.TryParse(text, out Guid id) ? id : Guid.Empty;

    private static long StartOf(DateOnly day, TimeZoneInfo zone)
    {
        DateTime local = day.ToDateTime(TimeOnly.MinValue);
        // A day that starts in the gap of a clock change starts an hour later.
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUnixTimeMilliseconds();
    }

    private static DateOnly? Day(string text)
        => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day)
            && day.Year is >= 2000 and < 9999 ? day : null;

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static T Of<T>((T Value, string Word)[] table, string word)
        => Array.Find(table, row => row.Word == word).Value;

    private static string Word<T>((T Value, string Word)[] table, T value)
        => Array.Find(table, row => EqualityComparer<T>.Default.Equals(row.Value, value)).Word;
}
