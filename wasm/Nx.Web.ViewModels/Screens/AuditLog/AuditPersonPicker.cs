// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>Search over the member directory by name, ignoring case and Vietnamese accents.</summary>
public sealed class AuditPersonPicker
{
    /// <summary>The most matches offered at once.</summary>
    public const int MaxMatches = 8;

    private IReadOnlyList<OrganizationMemberSnapshot> _members = [];
    private string[] _foldedNames = [];

    /// <summary>Gets the search text.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>Gets the first matches; empty while the search text is blank.</summary>
    public List<OrganizationMemberSnapshot> Matches { get; private set; } = [];

    /// <summary>Gets how many further members match and are not offered.</summary>
    public int MoreCount { get; private set; }

    /// <summary>Gets a value indicating whether a search text matches nobody.</summary>
    public bool NothingFound => this.Query.Trim().Length > 0 && this.Matches.Count == 0;

    /// <summary>Sets the members searched.</summary>
    public void SetMembers(IReadOnlyList<OrganizationMemberSnapshot> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        _members = members;
        _foldedNames = new string[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            _foldedNames[i] = VietnameseText.Fold(members[i].DisplayName);
        }

        this.Search(this.Query);
    }

    /// <summary>Sets the search text and refreshes the matches.</summary>
    public void Search(string? text)
    {
        this.Query = text ?? string.Empty;
        string folded = VietnameseText.FoldQuery(this.Query);
        List<OrganizationMemberSnapshot> matches = [];
        int more = 0;
        for (int i = 0; folded.Length > 0 && i < _members.Count; i++)
        {
            if (!VietnameseText.ContainsPrefolded(_foldedNames[i], folded))
            {
                continue;
            }

            if (matches.Count < MaxMatches)
            {
                matches.Add(_members[i]);
            }
            else
            {
                more++;
            }
        }

        this.Matches = matches;
        this.MoreCount = more;
    }
}
