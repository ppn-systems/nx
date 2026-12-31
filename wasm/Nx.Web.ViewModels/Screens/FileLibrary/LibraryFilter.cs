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

    /// <summary>Only files of this member.</summary>
    public Guid SenderId { get; init; }

    /// <summary>Only files of this room.</summary>
    public Guid RoomId { get; init; }

    /// <summary>Whether the first day is after the last.</summary>
    public bool HasBadDates => this.From > this.To;

    /// <summary>Whether something narrows the list or changes its order.</summary>
    public bool IsAny => this != new LibraryFilter();

    /// <summary>How many parts of the filter are in use.</summary>
    public int Count
        => (this.Kind != LibraryFileKind.Any ? 1 : 0) + (this.Place != LibraryPlace.Any ? 1 : 0)
            + (this.Sort != LibrarySort.Newest ? 1 : 0) + (this.From is not null ? 1 : 0) + (this.To is not null ? 1 : 0)
            + (this.MinMegabytes > 0 ? 1 : 0) + (this.SenderId != Guid.Empty ? 1 : 0) + (this.RoomId != Guid.Empty ? 1 : 0);

    /// <summary>Reads the filter from the page's address; what it does not know is left out.</summary>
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
                "sender" => filter with { SenderId = Guid.TryParse(value, out Guid sender) ? sender : Guid.Empty },
                "room" => filter with { RoomId = Guid.TryParse(value, out Guid room) ? room : Guid.Empty },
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
            FromUnixMs = this.From is { } from ? StartOf(from, zone) : 0,
            ToUnixMs = this.To is { } to && to < DateOnly.MaxValue ? StartOf(to.AddDays(1), zone) : 0,
            MinSizeBytes = this.MinMegabytes * 1024L * 1024L,
            After = after,
        };
    }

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
