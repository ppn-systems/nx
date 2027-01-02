// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Which part of a numbered list is shown: page, size, order and direction. It reads them from the address and writes
/// them back, as <c>page</c>, <c>size</c>, <c>sort</c> and <c>dir</c>, defaults left out. Only numbers and the fixed
/// words of the orders ever go there. The size lives as long as the page does.
/// </summary>
public sealed class PageState
{
    /// <summary>Rows of one page until another size is chosen.</summary>
    public const int DefaultSize = 50;

    /// <summary>The server opens no page that starts behind this many rows.</summary>
    public const int MaxRows = 10_000;

    private const string Ascending = "asc";
    private const string DescendingWord = "desc";

    private static readonly int[] s_sizes = [20, DefaultSize, 100];

    private readonly string[] _orders;
    private readonly string _defaultOrder;
    private readonly bool _defaultDescending;

    // A page past the end has been corrected once and no rows have arrived since.
    private bool _corrected;

    /// <summary>Initializes page 1 of the default size.</summary>
    /// <param name="defaultOrder">The order of a list nobody has ordered.</param>
    /// <param name="defaultDescending">The direction of that order.</param>
    /// <param name="orders">
    /// Every word <c>sort</c> may say. A list without one leaves <c>sort</c> and <c>dir</c> of the address alone.
    /// </param>
    public PageState(string defaultOrder = "", bool defaultDescending = false, params string[] orders)
    {
        ArgumentNullException.ThrowIfNull(defaultOrder);
        ArgumentNullException.ThrowIfNull(orders);
        _orders = orders;
        _defaultOrder = defaultOrder;
        _defaultDescending = defaultDescending;
        this.Order = defaultOrder;
        this.Descending = defaultDescending;
    }

    /// <summary>Gets the sizes a reader can choose.</summary>
    public static IReadOnlyList<int> Sizes => s_sizes;

    /// <summary>Gets the page shown, from 1.</summary>
    public int Page { get; private set; } = 1;

    /// <summary>Gets the rows of one page.</summary>
    public int Size { get; private set; } = DefaultSize;

    /// <summary>Gets the word of the order.</summary>
    public string Order { get; private set; }

    /// <summary>Gets a value indicating whether the order runs from the last to the first.</summary>
    public bool Descending { get; private set; }

    /// <summary>Gets how many rows stand before the page shown.</summary>
    public int Skip => (this.Page - 1) * this.Size;

    /// <summary>How many pages <paramref name="total"/> rows make, never beyond <see cref="MaxRows"/>.</summary>
    public static int Pages(int total, int size)
        => Math.Max(1, (int)Math.Ceiling(Math.Clamp(total, 0, MaxRows) / (double)size));

    /// <summary>Shows <paramref name="page"/>, or the nearest one that can be asked for.</summary>
    public void Turn(int page)
    {
        this.Page = this.Within(page);
        _corrected = false;
    }

    /// <summary>Changes the size and keeps the first row shown on the page. A size nobody can choose is ignored.</summary>
    public void Resize(int size)
    {
        if (!s_sizes.Contains(size))
        {
            return;
        }

        int first = this.Skip;
        this.Size = size;
        this.Turn((first / size) + 1);
    }

    /// <summary>Orders the list and goes back to page 1.</summary>
    public void OrderBy(string order, bool descending)
    {
        this.Order = _orders.Contains(order, StringComparer.Ordinal) ? order : _defaultOrder;
        this.Descending = descending;
        this.Turn(1);
    }

    /// <summary>Goes back to page 1: another filter or search asks another question.</summary>
    public void Restart() => this.Turn(1);

    /// <summary>
    /// For a list the browser holds whole: brings a page past the end of <paramref name="total"/> rows back to the last
    /// one with rows, and returns the page shown.
    /// </summary>
    public int Fit(int total)
    {
        this.Page = Math.Min(this.Page, Pages(total, this.Size));
        return this.Page;
    }

    /// <summary>
    /// For a list the server pages: after an answer of <paramref name="rows"/> rows of <paramref name="total"/>, moves off
    /// a page that is past the end, first to the last page there is and, if that is empty too, to page 1, then no more.
    /// True when the page changed, so that the caller replaces the address and asks again.
    /// </summary>
    public bool Correct(int rows, int total)
    {
        // A total of 0 is an empty list, not a wrong page.
        if (rows > 0 || total <= 0)
        {
            _corrected = false;
            return false;
        }

        if (this.Page == 1)
        {
            return false;
        }

        int last = Pages(total, this.Size);
        this.Page = !_corrected && last < this.Page ? last : 1;
        _corrected = true;
        return true;
    }

    /// <summary>
    /// Takes page, size and order from <paramref name="address"/>; anything unknown counts as the default, and a page
    /// further than <see cref="MaxRows"/> allow becomes the last one before anybody is asked. While the question holds
    /// free text the address says no page, so the one shown stays.
    /// </summary>
    public void Read(string address, bool freeText = false)
    {
        ArgumentNullException.ThrowIfNull(address);
        Dictionary<string, string> said = [];
        foreach ((string name, string value) in Pairs(address))
        {
            said[name] = value;
        }

        this.Size = said.TryGetValue("size", out string? size) && int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out int rows)
            && s_sizes.Contains(rows) ? rows : DefaultSize;
        if (_orders.Length > 0)
        {
            this.Order = said.TryGetValue("sort", out string? order) && _orders.Contains(order, StringComparer.Ordinal) ? order : _defaultOrder;
            this.Descending = said.GetValueOrDefault("dir") switch
            {
                Ascending => false,
                DescendingWord => true,
                _ => _defaultDescending,
            };
        }

        int page = this.Page;
        if (!freeText)
        {
            // A number too long for an int is still a page far beyond the end.
            page = said.TryGetValue("page", out string? number) && number.Length > 0 && number.All(char.IsAsciiDigit)
                ? int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int asked) ? asked : int.MaxValue
                : 1;
        }

        page = this.Within(page);
        if (page != this.Page)
        {
            this.Page = page;
            _corrected = false;
        }
    }

    /// <summary>
    /// <paramref name="address"/> with this state in it, for the page shown or for <paramref name="page"/>. The rest of the
    /// address stays. While the question holds free text, which never goes into an address, no page is written either:
    /// page 7 of another question would be a wrong link.
    /// </summary>
    public string Write(string address, bool freeText = false, int? page = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        List<string> pairs = [.. Pairs(address)
            .Where(p => p.Name is not ("page" or "size") && (_orders.Length == 0 || p.Name is not ("sort" or "dir")))
            .Select(static p => p.Value.Length > 0 ? p.Name + "=" + p.Value : p.Name)];
        if (_orders.Length > 0)
        {
            if (this.Order != _defaultOrder)
            {
                pairs.Add("sort=" + this.Order);
            }

            if (this.Descending != _defaultDescending)
            {
                pairs.Add("dir=" + (this.Descending ? DescendingWord : Ascending));
            }
        }

        if (this.Size != DefaultSize)
        {
            pairs.Add("size=" + this.Size.ToString(CultureInfo.InvariantCulture));
        }

        int shown = this.Within(page ?? this.Page);
        if (!freeText && shown > 1)
        {
            pairs.Add("page=" + shown.ToString(CultureInfo.InvariantCulture));
        }

        string path = address.Split('?', '#')[0];
        return pairs.Count == 0 ? path : path + "?" + string.Join('&', pairs);
    }

    private int Within(int page) => Math.Clamp(page, 1, MaxRows / this.Size);

    private static IEnumerable<(string Name, string Value)> Pairs(string address)
    {
        int start = address.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            yield break;
        }

        foreach (string pair in address[(start + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            yield return equals < 0 ? (pair, string.Empty) : (pair[..equals], pair[(equals + 1)..]);
        }
    }
}
