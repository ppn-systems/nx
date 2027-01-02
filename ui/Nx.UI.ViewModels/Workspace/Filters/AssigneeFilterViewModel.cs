// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;

namespace Nx.UI.ViewModels.Workspace.Filters;

/// <summary>
/// The filter of who is in charge: anyone, me, nobody and, for a member who may assign, another member found by a
/// search. The list that holds it asks its question again when told that a choice was made.
/// </summary>
public sealed partial class AssigneeFilterViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly AssigneeFilterKeys _keys;
    private readonly Func<bool> _mayChoose;
    private readonly Action<bool> _chosen;
    private readonly FilterChoiceViewModel[] _fixed;
    private readonly FilterChoiceViewModel _member;
    private Assignee _assignee;
    private Guid _memberId;
    private string _memberName = string.Empty;
    private string? _nobodyText;

    // The argument of chosen says whether the filter is another one than before.
    internal AssigneeFilterViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        AssigneeFilterKeys keys,
        Func<bool> mayChoose,
        Action<bool> chosen)
    {
        _session = session;
        _keys = keys;
        _mayChoose = mayChoose;
        _chosen = chosen;
        this.L = localization;
        _fixed =
        [
            new(() => this.Choose(Assignee.Anyone)),
            new(() => this.Choose(Assignee.Me)),
            new(() => this.Choose(Assignee.Nobody)),
        ];
        _member = new(this.OpenPicker);
        this.Search = new MemberSearch(session.MemberDirectory, localization, time, this.ShowMembers);
        this.Show();
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Anyone, me, nobody and, for who may assign, a member, whose text is the chosen one's name.</summary>
    public ObservableRangeList<FilterChoiceViewModel> Choices { get; } = [];

    /// <summary>The members to choose from.</summary>
    public ObservableRangeList<FilterChoiceViewModel> Members { get; } = [];

    /// <summary>The member search.</summary>
    public MemberSearch Search { get; }

    /// <summary>True while the member picker is open.</summary>
    [ObservableProperty]
    public partial bool IsPickingMember { get; private set; }

    /// <summary>Text of the member search.</summary>
    [ObservableProperty]
    public partial string MemberQuery { get; set; } = string.Empty;

    /// <summary>True when the member may filter by another member.</summary>
    public bool CanChooseMember => _mayChoose();

    /// <summary>Title of the filter.</summary>
    public string Title => this.L.Get(_keys.Title);

    /// <summary>Hint inside the search box.</summary>
    public string SearchHint => this.L.Get(_keys.SearchHint);

    /// <summary>Name of the search box for a screen reader.</summary>
    public string SearchName => this.L.Get(_keys.SearchName);

    /// <summary>The words for "nobody" where they say more than the key does, such as a count; null otherwise.</summary>
    internal string? NobodyText
    {
        set => _nobodyText = value;
    }

    /// <summary>True when the filter narrows the list.</summary>
    internal bool IsSet => _assignee != Assignee.Anyone;

    /// <summary>True when another member is the one chosen.</summary>
    internal bool IsMember => _assignee == Assignee.Member;

    /// <summary>True when the list is of those nobody is in charge of.</summary>
    internal bool Unassigned => _assignee == Assignee.Nobody;

    /// <summary>The member asked for; empty for anyone and for nobody.</summary>
    internal Guid AssigneeMemberId => _assignee switch
    {
        Assignee.Me => _session.Account.MemberId,
        Assignee.Member => _memberId,
        Assignee.Anyone or Assignee.Nobody => Guid.Empty,
        _ => Guid.Empty,
    };

    /// <summary>Back to anyone, with the picker closed. Nobody is told.</summary>
    internal void Reset()
    {
        _assignee = Assignee.Anyone;
        _memberId = Guid.Empty;
        _memberName = string.Empty;
        this.StopPicking();
        this.Show();
    }

    /// <summary>
    /// The granted rights may have changed: without the right to assign, the picker closes and a chosen member goes.
    /// </summary>
    /// <returns>True when the filter is another one now.</returns>
    internal bool ApplyRights()
    {
        bool dropped = false;
        if (!this.CanChooseMember)
        {
            this.StopPicking();
            if (_assignee == Assignee.Member)
            {
                _assignee = Assignee.Anyone;
                _memberId = Guid.Empty;
                _memberName = string.Empty;
                dropped = true;
            }
        }

        this.Show();
        this.OnPropertyChanged(nameof(this.CanChooseMember));
        return dropped;
    }

    /// <summary>Closes the member picker and forgets what was typed and found there.</summary>
    internal void StopPicking()
    {
        this.IsPickingMember = false;
        this.Search.Close();
        this.Members.Clear();
        this.MemberQuery = string.Empty;
    }

    /// <summary>Writes the words and the chosen one.</summary>
    internal void Show()
    {
        Show(_fixed[(int)Assignee.Anyone], this.L.Get(_keys.Anyone), _assignee == Assignee.Anyone);
        Show(_fixed[(int)Assignee.Me], this.L.Get(_keys.Me), _assignee == Assignee.Me);
        Show(_fixed[(int)Assignee.Nobody], _nobodyText ?? this.L.Get(_keys.Nobody), _assignee == Assignee.Nobody);
        Show(_member, _assignee == Assignee.Member ? _memberName : this.L.Get(_keys.Member), _assignee == Assignee.Member);

        // The same choices stay the same objects, so that the focus of a keyboard stays on the one pressed.
        int wanted = this.CanChooseMember ? _fixed.Length + 1 : _fixed.Length;
        if (this.Choices.Count != wanted)
        {
            List<FilterChoiceViewModel> choices = [.. _fixed];
            if (this.CanChooseMember)
            {
                choices.Add(_member);
            }

            this.Choices.ReplaceAll(choices);
        }

        this.OnPropertyChanged(nameof(this.Title));
        this.OnPropertyChanged(nameof(this.SearchHint));
        this.OnPropertyChanged(nameof(this.SearchName));

        static void Show(FilterChoiceViewModel choice, string text, bool selected)
        {
            choice.Text = text;
            choice.IsSelected = selected;
        }
    }

    partial void OnMemberQueryChanged(string value)
    {
        if (this.IsPickingMember)
        {
            this.Search.SetQuery(value);
        }
    }

    private void Choose(Assignee assignee)
    {
        this.StopPicking();
        bool differs = _assignee != assignee;
        _assignee = assignee;
        this.Show();
        _chosen(differs);
    }

    private void ChooseMember(Guid memberId, string name)
    {
        this.StopPicking();
        if (!this.CanChooseMember)
        {
            return;
        }

        bool differs = _assignee != Assignee.Member || _memberId != memberId;
        _assignee = Assignee.Member;
        _memberId = memberId;
        _memberName = name;
        this.Show();
        _chosen(differs);
    }

    private void OpenPicker()
    {
        if (!this.CanChooseMember)
        {
            return;
        }

        this.MemberQuery = string.Empty;
        this.IsPickingMember = true;
        _ = this.Search.OpenAsync();
    }

    private void ShowMembers()
    {
        if (!this.IsPickingMember)
        {
            return;
        }

        List<FilterChoiceViewModel> choices = [];
        foreach (ConversationMemberItem member in this.Search.Results)
        {
            if (member.MemberId == _session.Account.MemberId)
            {
                continue;
            }

            (Guid id, string name) = (member.MemberId, member.DisplayName);
            choices.Add(new FilterChoiceViewModel(() => this.ChooseMember(id, name))
            {
                Text = name,
                IsSelected = _assignee == Assignee.Member && _memberId == id,
            });
        }

        this.Members.ReplaceAll(choices);
    }

    private enum Assignee
    {
        Anyone,
        Me,
        Nobody,
        Member,
    }
}
