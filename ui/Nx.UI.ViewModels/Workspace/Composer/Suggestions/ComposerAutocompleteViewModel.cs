// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// What the composer suggests while the member types (<c>@</c> mentions, <c>/</c> quick replies and the participants
/// of a customer group), and which of the picked mentions a message carries.
/// </summary>
public sealed partial class ComposerAutocompleteViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly Func<string> _text;
    private readonly Action<string> _setText;
    private readonly Action<string, int> _acceptChannelMention;
    private readonly Action<string> _insertQuickReply;
    private readonly Func<string, string> _previewQuickReply;
    private readonly ComposerMentionTracker _mentions = new();
    private readonly ComposerMentionDraft _channelMentions = new();

    internal ComposerAutocompleteViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        LocalizationService loc,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        Func<string> text,
        Action<string> setText,
        Action<string, int> acceptChannelMention,
        Func<bool> allowsChannelMention,
        Action<string> insertQuickReply,
        Func<string, string> previewQuickReply)
    {
        _insertQuickReply = insertQuickReply;
        _previewQuickReply = previewQuickReply;
        _session = session;
        _cache = cache;
        _loc = loc;
        _room = room;
        _preferences = preferences;
        _text = text;
        _setText = setText;
        _acceptChannelMention = acceptChannelMention;
        this.ChannelMentionPicker = new ChannelMentionPickerViewModel(session.GroupParticipantClient, loc, () => cache.FindRoom(room.ActiveRoomId), allowsChannelMention);
    }

    /// <summary>Gets the @mention participant picker for omnichannel group conversations.</summary>
    public ChannelMentionPickerViewModel ChannelMentionPicker { get; }

    /// <summary>Autocomplete suggestions for <c>@</c> mentions or <c>/</c> quick replies.</summary>
    public ObservableRangeList<ComposerSuggestionItemViewModel> Suggestions { get; } = [];

    /// <summary>True while the composer autocomplete popup is open.</summary>
    [ObservableProperty]
    public partial bool HasSuggestions { get; set; }

    /// <summary>Localized refusal notice while the composer text resolves to more distinct mentions than one message may carry; empty otherwise.</summary>
    public string MentionLimitText => this.LimitTextFor(_text());

    private bool AllowsMentionAll => _room.IsGroupOrChannel && !_room.IsOmnichannelRoom;

    /// <summary>Accepts the highlighted mention candidate into the composer. Returns <see langword="false"/> when nothing was accepted.</summary>
    public bool TryAcceptChannelMention()
        => this.TryAcceptChannelMentionAt(this.ChannelMentionPicker.SelectedIndex);

    /// <summary>Accepts the mention candidate at <paramref name="index"/> into the composer (a click).</summary>
    public bool TryAcceptChannelMentionAt(int index)
    {
        if (!this.ChannelMentionPicker.TryAcceptAt(index, _text(), _channelMentions, out string newText, out int newCaret))
        {
            return false;
        }

        _acceptChannelMention(newText, newCaret);
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => this.ChannelMentionPicker.Dispose();

    internal void OnTextChanged(string text, int caretIndex)
    {
        _channelMentions.OnTextChanged(text);
        this.ChannelMentionPicker.Update(text, caretIndex, _channelMentions);
        this.Update(text);
        this.OnPropertyChanged(nameof(this.MentionLimitText));
    }

    internal void OnCaretMoved(int caretIndex)
        => this.ChannelMentionPicker.Update(_text(), caretIndex, _channelMentions);

    internal void Update(string? text)
    {
        List<ComposerSuggestionItemViewModel> matches = ComposerAutocompleteEngine.BuildSuggestions(
            text,
            _room.IsOmnichannelRoom,
            _preferences.Current.EnableQuickReplySuggestions,
            _preferences.Current.EnableMentionSuggestions && !_room.IsOmnichannelRoom,
            _cache.QuickReplies,
            _cache.ActiveMembers,
            _session.Account.MemberId,
            this.AllowsMentionAll,
            _loc.Get("ComposerMentionAllHint"),
            _previewQuickReply);

        if (matches.Count == 0)
        {
            this.CloseSuggestions();
            return;
        }

        this.Suggestions.ReplaceAll(matches);
        this.HasSuggestions = true;
    }

    // An open list follows who is in the room now; a closed one reads it at the next keystroke.
    internal void RefreshMembers()
    {
        if (this.HasSuggestions)
        {
            this.Update(_text());
        }

        this.OnPropertyChanged(nameof(this.MentionLimitText));
    }

    internal void Pick(Guid memberId, string token) => _mentions.Pick(memberId, token);

    internal ComposerMentionTracker.MentionResolution ResolveMentions(string body)
        => _mentions.Resolve(body, _cache.ActiveMembers, _session.Account.MemberId, allowAll: this.AllowsMentionAll);

    internal IReadOnlyList<ChannelMentionWire> ResolveChannelMentions(string body) => _channelMentions.Resolve(body);

    internal string LimitTextFor(string text)
        => _mentions.LimitText(text, _cache.ActiveMembers, _session.Account.MemberId, this.AllowsMentionAll, _loc);

    // Forgets the picks and closes both popups: the text they belong to was sent or replaced.
    internal void Clear()
    {
        this.CloseSuggestions();
        _mentions.Clear();
        _channelMentions.Clear();
        this.ChannelMentionPicker.Close();
    }

    // As Clear, for a draft put into the composer: what it already holds is not a mention.
    internal void Reset(string text)
    {
        this.CloseSuggestions();
        _mentions.Clear();
        _channelMentions.Reset(text);
        this.ChannelMentionPicker.Close();
    }

    // The picks stay: unlike Clear, this only takes the list away.
    internal void CloseSuggestions()
    {
        this.HasSuggestions = false;
        this.Suggestions.Clear();
    }

    /// <summary>Applies a selected <c>@</c> mention or <c>/</c> quick-reply suggestion into the composer.</summary>
    [RelayCommand]
    private void ApplySuggestion(ComposerSuggestionItemViewModel? suggestion)
    {
        if (suggestion is null)
        {
            return;
        }

        if (suggestion.Kind == ComposerSuggestionKind.QuickReply)
        {
            _insertQuickReply(suggestion.ReplacementText);
        }
        else
        {
            string current = _text();
            int atIndex = current.LastIndexOf('@');
            string prefix = atIndex >= 0 ? current[..atIndex] : current;
            _setText(prefix + suggestion.ReplacementText + " ");
            if (suggestion.TargetMemberId is { } memberId)
            {
                _mentions.Pick(memberId, suggestion.ReplacementText);
            }
        }

        this.CloseSuggestions();
    }
}
