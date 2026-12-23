// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The unsent input of each room: keeps the composer's text, quote and mode when a room is left, puts them back when it is
/// opened, and drops them when they are sent or no longer wanted.
/// </summary>
internal sealed class ComposerDrafts
{
    private readonly MessageComposerViewModel _composer;
    private readonly IWorkspaceSession _session;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _store;
    private readonly Action _listInvalidated;
    private Guid _shownRoom;

    public ComposerDrafts(
        MessageComposerViewModel composer,
        IWorkspaceSession session,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        RoomDraftStore store,
        Action listInvalidated)
    {
        _composer = composer;
        _session = session;
        _room = room;
        _preferences = preferences;
        _store = store;
        _listInvalidated = listInvalidated;
    }

    /// <summary>Keeps what the composer holds as the draft of the open room.</summary>
    public void SaveActive()
    {
        if (_room.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (!_preferences.Current.AutoRestoreDrafts)
        {
            _store.Remove(_room.ActiveRoomId);
            return;
        }

        _store.Save(_room.ActiveRoomId, _composer.ComposerText, _composer.ActiveQuoteReply, _composer.ActiveComposerMode);
        RoomDraftState? persisted = _store.TryGet(_room.ActiveRoomId, out RoomDraftState? current) ? current : null;
        _ = _session.SaveDraftAsync(_room.ActiveRoomId, persisted, CancellationToken.None);
        _listInvalidated();
    }

    /// <summary>Puts the draft and the waiting attachments of a room into the composer, or empties it.</summary>
    public void Restore(Guid roomId)
    {
        _composer.Attachments.ShowRoom(roomId);
        _composer.Autocomplete.ChannelMentionPicker.SetConversation(roomId);
        if (_preferences.Current.AutoRestoreDrafts && _store.TryGet(roomId, out RoomDraftState? draft) && draft is not null)
        {
            _composer.ComposerText = draft.Text;
            _composer.ActiveQuoteReply = draft.QuoteReply;
            _composer.ActiveComposerMode = draft.Mode;
        }
        else
        {
            _composer.ComposerText = string.Empty;
            _composer.ActiveQuoteReply = null;
            _composer.ActiveComposerMode = ComposerMode.PublicReply;
        }

        _composer.RefreshQuoteAuthor();
        _composer.ComposerPreeditText = string.Empty;
        _composer.ComposerSelection = null;
        _composer.Autocomplete.Reset(_composer.ComposerText);

        // A caret or selection belongs to the text it was made in; the same conversation again keeps it, and with it
        // a word an input method is composing.
        if (_shownRoom != roomId)
        {
            _shownRoom = roomId;
            _composer.NotifyConversationRestored();
        }
    }

    /// <summary>
    /// Keeps a reply that was not stored as the draft of a room that is not open. False when the room would not show it or
    /// already has a draft.
    /// </summary>
    public bool TryKeep(Guid roomId, string text, QuoteReplyPreview? quote)
    {
        if (!_preferences.Current.AutoRestoreDrafts || _store.TryGet(roomId, out _))
        {
            return false;
        }

        _store.Save(roomId, text, quote, ComposerMode.PublicReply);
        if (_store.TryGet(roomId, out RoomDraftState? draft))
        {
            _ = _session.SaveDraftAsync(roomId, draft, CancellationToken.None);
        }

        _listInvalidated();
        return true;
    }

    /// <summary>Puts <paramref name="neutral"/> over the text a draft quotes from a message that ended, also on this device.</summary>
    public void BlankQuote(Guid roomId, IReadOnlySet<Guid> ended, string neutral)
    {
        if (!_store.TryGet(roomId, out RoomDraftState? draft)
            || draft?.QuoteReply is not { } quote
            || !ended.Contains(quote.TargetMessageId)
            || quote.Snippet == neutral)
        {
            return;
        }

        _store.Save(roomId, draft.Text, quote with { Snippet = neutral }, draft.Mode);
        if (_store.TryGet(roomId, out RoomDraftState? blanked))
        {
            _ = _session.SaveDraftAsync(roomId, blanked, CancellationToken.None);
        }
    }

    /// <summary>Drops the draft of one room, also from this device.</summary>
    public void Discard(Guid roomId)
    {
        _store.Remove(roomId);
        _ = _session.SaveDraftAsync(roomId, null, CancellationToken.None);
    }

    /// <summary>Drops every draft, also from this device.</summary>
    public void DiscardAll()
    {
        foreach (Guid roomId in _store.RoomIds.ToArray())
        {
            _ = _session.SaveDraftAsync(roomId, null, CancellationToken.None);
        }

        _store.ClearAll();
    }

    /// <summary>
    /// Drops everything kept for a room the member left or deleted. A room that is only missing from a reloaded
    /// list may come back, so that alone never calls this.
    /// </summary>
    public void Forget(Guid roomId)
    {
        _store.Forget(roomId);
        _ = _session.SaveDraftAsync(roomId, null, CancellationToken.None);
        if (_composer.Attachments.IsShowingRoom(roomId))
        {
            _composer.ComposerText = string.Empty;
            _composer.ActiveQuoteReply = null;
            _composer.ActiveComposerMode = ComposerMode.PublicReply;
            _composer.Attachments.ForgetShownRoom();
        }
    }

    /// <summary>How often the room was forgotten, so that work started before that is dropped.</summary>
    public int ForgetCount(Guid roomId) => _store.ForgetCount(roomId);
}
