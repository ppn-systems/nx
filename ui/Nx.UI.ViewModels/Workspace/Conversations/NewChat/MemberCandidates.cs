// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>
/// The rows of a multi-select colleague list across searches: a row is made once per member and kept, so a tick
/// survives a search that no longer shows it.
/// </summary>
internal sealed class MemberCandidates
{
    private readonly Dictionary<Guid, AddMemberCandidateViewModel> _rows = [];
    private readonly HashSet<Guid> _joined = [];
    private readonly LocalizationService _loc;
    private readonly Action _selectionChanged;
    private string _joinedLabel = string.Empty;

    public MemberCandidates(LocalizationService localization, Action selectionChanged)
    {
        _loc = localization;
        _selectionChanged = selectionChanged;
    }

    /// <summary>Forgets every row and tick.</summary>
    public void Reset(IEnumerable<Guid> joinedIds, string joinedLabel)
    {
        _rows.Clear();
        _joined.Clear();
        _joined.UnionWith(joinedIds);
        _joinedLabel = joinedLabel;
    }

    /// <summary>Ticks a member who may not be on any page read yet, under the given name.</summary>
    public void Select(Guid memberId, string displayName)
    {
        if (!_rows.TryGetValue(memberId, out AddMemberCandidateViewModel? row))
        {
            row = this.Create(memberId, displayName, string.Empty);
            _rows[memberId] = row;
        }

        row.IsSelected = true;
    }

    /// <summary>Takes a member out of the list together with their tick.</summary>
    public void Remove(Guid memberId) => _ = _rows.Remove(memberId);

    /// <summary>Gives a row that no page has shown yet the member's name.</summary>
    public void Rename(Guid memberId, string displayName)
    {
        // A row from a page carries the email as its second line and already has its name.
        if (_rows.TryGetValue(memberId, out AddMemberCandidateViewModel? row) && row.SecondLine.Length == 0)
        {
            _ = this.Replace(row, displayName, string.Empty);
        }
    }

    /// <summary>Ticked members the current results do not show, then the results.</summary>
    public List<AddMemberCandidateViewModel> Show(IReadOnlyList<ConversationMemberItem> results)
    {
        List<AddMemberCandidateViewModel> found = new(results.Count);
        HashSet<Guid> foundIds = [];
        for (int i = 0; i < results.Count; i++)
        {
            ConversationMemberItem member = results[i];
            string secondLine = MemberSecondLine.Of(member, _loc);
            if (!_rows.TryGetValue(member.MemberId, out AddMemberCandidateViewModel? row))
            {
                row = this.Create(member.MemberId, member.DisplayName, secondLine);
                _rows[member.MemberId] = row;
            }
            else if (row.DisplayName != member.DisplayName || row.SecondLine != secondLine)
            {
                row = this.Replace(row, member.DisplayName, secondLine);
            }

            _ = foundIds.Add(member.MemberId);
            found.Add(row);
        }

        List<AddMemberCandidateViewModel> shown = [];
        foreach (AddMemberCandidateViewModel row in _rows.Values)
        {
            if (row.IsSelected && !foundIds.Contains(row.MemberId))
            {
                shown.Add(row);
            }
        }

        shown.AddRange(found);
        return shown;
    }

    /// <summary>The ticked members who are not in the room yet, in the order they were first listed.</summary>
    public List<Guid> SelectedIds()
    {
        List<Guid> ids = [];
        foreach (AddMemberCandidateViewModel row in _rows.Values)
        {
            if (row.IsSelected && row.CanSelect)
            {
                ids.Add(row.MemberId);
            }
        }

        return ids;
    }

    private AddMemberCandidateViewModel Create(Guid memberId, string displayName, string secondLine)
        => new(memberId, displayName, secondLine, _joined.Contains(memberId), _joinedLabel, _selectionChanged);

    private AddMemberCandidateViewModel Replace(AddMemberCandidateViewModel old, string displayName, string secondLine)
    {
        AddMemberCandidateViewModel row = this.Create(old.MemberId, displayName, secondLine);
        _rows[old.MemberId] = row;
        row.IsSelected = old.IsSelected;
        return row;
    }
}
