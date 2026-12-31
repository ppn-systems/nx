// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>
/// The filters of the customers page as they stand in its address, so that Back and a reload keep them. Ids and words
/// only: nothing of a customer is ever in an address.
/// </summary>
public sealed record CrmQuery(
    CustomerListFilter Filter = CustomerListFilter.All, Guid StageId = default, bool Mine = false, Guid PipelineId = default)
{
    private static readonly (CustomerListFilter Filter, string Word)[] s_words =
    [
        (CustomerListFilter.Overdue, "overdue"),
        (CustomerListFilter.Today, "today"),
        (CustomerListFilter.WithoutFollowUp, "none"),
    ];

    /// <summary>Reads the filters of an address; what it does not know is left out.</summary>
    public static CrmQuery Parse(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        CrmQuery query = new();
        int start = address.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return query;
        }

        foreach (string pair in address[(start + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            string value = parts.Length == 2 ? parts[1] : string.Empty;
            if (parts[0] == "filter")
            {
                int word = Array.FindIndex(s_words, w => w.Word == value);
                query = query with { Filter = word < 0 ? CustomerListFilter.All : s_words[word].Filter };
            }
            else if (parts[0] == "pipeline" && Guid.TryParse(value, out Guid pipeline))
            {
                query = query with { PipelineId = pipeline };
            }
            else if (parts[0] == "step" && Guid.TryParse(value, out Guid stage))
            {
                query = query with { StageId = stage };
            }
            else if (parts[0] == "mine")
            {
                query = query with { Mine = value == "1" };
            }
        }

        return query;
    }

    /// <summary>Returns the address of the customers page with these filters.</summary>
    public string ToAddress()
    {
        List<string> pairs = [];
        int word = Array.FindIndex(s_words, w => w.Filter == this.Filter);
        if (word >= 0)
        {
            pairs.Add("filter=" + s_words[word].Word);
        }

        if (this.PipelineId != Guid.Empty)
        {
            pairs.Add("pipeline=" + this.PipelineId.ToString("D"));
        }

        if (this.StageId != Guid.Empty)
        {
            pairs.Add("step=" + this.StageId.ToString("D"));
        }

        if (this.Mine)
        {
            pairs.Add("mine=1");
        }

        return pairs.Count == 0 ? "customers" : "customers?" + string.Join('&', pairs);
    }
}
