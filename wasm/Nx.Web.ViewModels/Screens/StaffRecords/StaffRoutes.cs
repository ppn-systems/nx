// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>The addresses of the page of a person, relative to the base of the portal: ids and fixed keywords only.</summary>
public static class StaffRoutes
{
    /// <summary>The tab of the personal section, the first one.</summary>
    public const string PersonalTab = "";

    /// <summary>The tab of the work section.</summary>
    public const string WorkTab = "work";

    /// <summary>The tab of contracts and annexes.</summary>
    public const string ContractsTab = "contracts";

    /// <summary>The tab of pay and insurance.</summary>
    public const string PayTab = "pay";

    /// <summary>The tab of training, discipline, accidents, the figures of each year and leaving.</summary>
    public const string HistoryTab = "history";

    /// <summary>The tab of the files.</summary>
    public const string FilesTab = "files";

    /// <summary>The tab of the account and its devices.</summary>
    public const string SignInTab = "sign-in";

    private const string Records = "members/records/";

    /// <summary>
    /// Returns what of <paramref name="relative"/> is the place in the list the reader came from: each <c>list-</c> pair
    /// without its prefix, fixed words and ids only. It goes back with <paramref name="filters"/>.
    /// </summary>
    public static string ListAddress(string relative, string filters)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(filters);
        List<string> pairs = filters.Length > 1 ? [.. filters[1..].Split('&')] : [];
        foreach ((string key, string value) in Places(relative))
        {
            _ = pairs.RemoveAll(p => p.StartsWith(key + "=", StringComparison.Ordinal));
            pairs.Add(key + "=" + value);
        }

        return pairs.Count == 0 ? string.Empty : "?" + string.Join('&', pairs);
    }

    /// <summary>Returns <paramref name="filters"/> with the <c>list-</c> pairs of <paramref name="relative"/>, for the tabs of a person.</summary>
    public static string KeepPlace(string relative, string filters)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(filters);
        string places = string.Join('&', Places(relative).Select(static p => "list-" + p.Key + "=" + p.Value));
        return places.Length == 0 ? filters : filters.Length == 0 ? "?" + places : filters + "&" + places;
    }

    private static IEnumerable<(string Key, string Value)> Places(string relative)
    {
        int start = relative.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            yield break;
        }

        foreach (string pair in relative[(start + 1)..].Split('#')[0].Split('&'))
        {
            string[] parts = pair.Split('=');
            if (parts.Length == 2 && parts[0].StartsWith("list-", StringComparison.Ordinal) && IsWord(parts[0][5..]) && IsWord(parts[1]))
            {
                yield return (parts[0][5..], parts[1]);
            }
        }
    }

    private static bool IsWord(string text)
        => text.Length is > 0 and <= 40 && text.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>Returns the address of one record.</summary>
    public static string Record(Guid recordId, string tab = PersonalTab, string query = "")
        => Build(Records + recordId, tab, query);

    /// <summary>Returns the address of a person who has an account and no record.</summary>
    public static string Account(Guid accountId, string tab = PersonalTab, string query = "")
        => Build("members/" + accountId, tab, query);

    /// <summary>Returns the address of the person named by either id; the record is the one that counts.</summary>
    public static string Person(Guid recordId, Guid accountId, string tab = PersonalTab, string query = "")
        => recordId == Guid.Empty ? Account(accountId, tab, query) : Record(recordId, tab, query);

    /// <summary>Returns whether <paramref name="relative"/> is the page of a record.</summary>
    public static bool IsRecord(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return relative.StartsWith(Records, StringComparison.Ordinal);
    }

    private static string Build(string page, string tab, string query)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(query);
        return page + (tab.Length == 0 ? string.Empty : "/" + tab) + query;
    }
}
