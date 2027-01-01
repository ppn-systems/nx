// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>
/// The table of all customers as it stands in the address: the view, the filters and the order, so that Back and a
/// reload keep them. Ids, words and days only. The search text is never part of it: it can be a name or a number.
/// </summary>
public sealed record CustomerBookQuery
{
    private const string DayFormat = "yyyy-MM-dd";
    private const string ViewPair = "view=all";

    // The list was once a view of its own: an address that still names it opens the table.
    private const string OldListPair = "view=list";

    private static readonly (CustomerBookOrder Order, string Word)[] s_orders =
    [
        (CustomerBookOrder.Name, "name"),
        (CustomerBookOrder.TimesBought, "times"),
        (CustomerBookOrder.LastPurchase, "purchase"),
        (CustomerBookOrder.Added, "added"),
    ];

    /// <summary>Gets the step of the open deal asked for, or empty.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the tags, any of which is asked for.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the member in charge asked for, or empty.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets whether only customers nobody is in charge of are asked for.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets whether a phone number is asked for.</summary>
    public InboxPhoneFilter Phone { get; init; }

    /// <summary>Gets the channel accounts, any of which is asked for.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets whether a purchase is asked for.</summary>
    public CustomerBoughtFilter Bought { get; init; }

    /// <summary>Gets the first day of adding, or null.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Gets the last day of adding, or null.</summary>
    public DateOnly? To { get; init; }

    /// <summary>Gets the order.</summary>
    public CustomerBookOrder Order { get; init; }

    /// <summary>Gets whether the smallest comes first.</summary>
    public bool Ascending { get; init; }

    /// <summary>Gets how many filters are set.</summary>
    public int FilterCount
        => new[]
        {
            this.StageId != Guid.Empty,
            this.TagIds.Count > 0,
            this.AssigneeMemberId != Guid.Empty || this.Unassigned,
            this.Phone != InboxPhoneFilter.Any,
            this.ChannelAccountIds.Count > 0,
            this.Bought != CustomerBoughtFilter.Any,
            this.From is not null || this.To is not null,
        }.Count(static set => set);

    /// <summary>Returns the same order with no filter.</summary>
    public CustomerBookQuery WithoutFilters() => new() { Order = this.Order, Ascending = this.Ascending };

    /// <summary>
    /// Returns the order a click on a column head gives: the other direction when it is the order already, else names
    /// from A and numbers and days from the largest. The last message is newest first only.
    /// </summary>
    public CustomerBookQuery OrderedBy(CustomerBookOrder order)
        => this with
        {
            Order = order,
            Ascending = order != CustomerBookOrder.LastMessage
                && (this.Order == order ? !this.Ascending : order == CustomerBookOrder.Name),
        };

    /// <summary>Returns whether the address asks for the table of all customers.</summary>
    public static bool IsBook(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return Pairs(address).Any(static p => p is ViewPair or OldListPair);
    }

    /// <summary>Reads an address; what it does not know is left out.</summary>
    public static CustomerBookQuery Parse(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        CustomerBookQuery read = new();
        foreach (string pair in Pairs(address))
        {
            string[] parts = pair.Split('=', 2);
            string value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            read = parts[0] switch
            {
                "step" when Guid.TryParse(value, out Guid step) => read with { StageId = step },
                "tags" => read with { TagIds = Ids(value, ListCustomerBook.MaxTagIds) },
                "person" when value == "none" => read with { Unassigned = true, AssigneeMemberId = Guid.Empty },
                "person" when Guid.TryParse(value, out Guid person) => read with { AssigneeMemberId = person, Unassigned = false },
                "phone" => read with { Phone = value == "yes" ? InboxPhoneFilter.WithPhone : value == "no" ? InboxPhoneFilter.WithoutPhone : InboxPhoneFilter.Any },
                "channel" => read with { ChannelAccountIds = Ids(value, ListCustomerBook.MaxChannelAccountIds) },
                "bought" => read with { Bought = value == "yes" ? CustomerBoughtFilter.Bought : value == "no" ? CustomerBoughtFilter.NotBought : CustomerBoughtFilter.Any },
                "from" => read with { From = Day(value) },
                "to" => read with { To = Day(value) },
                "order" => read with { Order = s_orders.FirstOrDefault(o => o.Word == value).Order },
                "dir" => read with { Ascending = value == "asc" },
                _ => read,
            };
        }

        return read.Order == CustomerBookOrder.LastMessage ? read with { Ascending = false } : read;
    }

    /// <summary>Returns the address of the customers page with this table.</summary>
    public string ToAddress()
    {
        List<string> pairs = [ViewPair];
        if (this.StageId != Guid.Empty)
        {
            pairs.Add("step=" + this.StageId.ToString("D"));
        }

        if (this.TagIds.Count > 0)
        {
            pairs.Add("tags=" + Join(this.TagIds));
        }

        if (this.Unassigned || this.AssigneeMemberId != Guid.Empty)
        {
            pairs.Add("person=" + (this.Unassigned ? "none" : this.AssigneeMemberId.ToString("D")));
        }

        if (this.Phone != InboxPhoneFilter.Any)
        {
            pairs.Add(this.Phone == InboxPhoneFilter.WithPhone ? "phone=yes" : "phone=no");
        }

        if (this.ChannelAccountIds.Count > 0)
        {
            pairs.Add("channel=" + Join(this.ChannelAccountIds));
        }

        if (this.Bought != CustomerBoughtFilter.Any)
        {
            pairs.Add(this.Bought == CustomerBoughtFilter.Bought ? "bought=yes" : "bought=no");
        }

        if (this.From is { } from)
        {
            pairs.Add("from=" + Text(from));
        }

        if (this.To is { } to)
        {
            pairs.Add("to=" + Text(to));
        }

        string word = s_orders.FirstOrDefault(o => o.Order == this.Order).Word;
        if (word is not null && this.Order != CustomerBookOrder.LastMessage)
        {
            pairs.Add("order=" + word);
            if (this.Ascending)
            {
                pairs.Add("dir=asc");
            }
        }

        return "customers?" + string.Join('&', pairs);
    }

    /// <summary>Returns what the server is asked, with the days taken in the local zone of <paramref name="time"/>.</summary>
    public CustomerBookFilter ToFilter(string text, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(time);
        return new CustomerBookFilter(
            text.Trim(),
            this.StageId,
            this.TagIds,
            this.AssigneeMemberId,
            this.Unassigned,
            this.Phone,
            this.ChannelAccountIds,
            this.Bought,
            this.From is { } from ? StartOfDay(from, time.LocalTimeZone) : 0,
            this.To is { } to && to < DateOnly.MaxValue ? StartOfDay(to.AddDays(1), time.LocalTimeZone) : 0,
            this.Order,
            this.Ascending);
    }

    /// <summary>The value of a date input, or empty.</summary>
    public static string Text(DateOnly? day) => day?.ToString(DayFormat, CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Reads the value of a date input, or null.</summary>
    public static DateOnly? Day(string? text)
        => DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) && day.Year >= 1970
            ? day
            : null;

    private static string[] Pairs(string address)
    {
        int start = address.IndexOf('?', StringComparison.Ordinal);
        return start < 0 ? [] : address[(start + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries);
    }

    // No more ids than the wire takes: the server refuses the whole request otherwise.
    private static Guid[] Ids(string value, int most)
        => [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(static v => Guid.TryParse(v, out Guid id) ? id : Guid.Empty)
            .Where(static id => id != Guid.Empty)
            .Distinct()
            .Take(most)];

    private static string Join(IReadOnlyList<Guid> ids) => string.Join(',', ids.Select(static id => id.ToString("D")));

    // A midnight the zone skips is read an hour later.
    private static long StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        DateTime wall = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime utc = TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(wall) ? wall.AddHours(1) : wall, zone);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    }
}
