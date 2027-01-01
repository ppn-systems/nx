// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The unsent input of each room: keeps the composer's text, quote and mode when a room is left, puts them back when it is
/// opened, and drops them when they are sent or no longer wanted.
/// </summary>
internal sealed class ComposerDrafts : IDisposable
{
    // How long the text rests before it is stored, against a crash.
    private static readonly TimeSpan s_pause = TimeSpan.FromSeconds(1);

    private readonly MessageComposerViewModel _composer;
    private readonly IWorkspaceSession _session;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _store;
    private readonly Action _listInvalidated;
    private readonly TimeProvider _time;
    private Guid _shownRoom;
    private CancellationTokenSource? _waiting;
    private bool _closed;

    // The store writes in call order, so the last write ends after every earlier one.
    private Task _lastWrite = Task.CompletedTask;

    public ComposerDrafts(
        MessageComposerViewModel composer,
        IWorkspaceSession session,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        RoomDraftStore store,
        Action listInvalidated,
        TimeProvider time)
    {
        _composer = composer;
        _session = session;
        _room = room;
        _preferences = preferences;
        _store = store;
        _listInvalidated = listInvalidated;
        _time = time;
    }

    /// <summary>Keeps what the composer holds as the draft of the open room.</summary>
    public void SaveActive() => _ = this.StoreActiveAsync();

    /// <summary>As <see cref="SaveActive"/>.</summary>
    /// <returns>Ends when every draft written so far is stored.</returns>
    public Task StoreActiveAsync()
    {
        bool isShown = !_closed && _room.ActiveRoomId != Guid.Empty && _preferences.Current.AutoRestoreDrafts;
        Task written = this.StoreAsync();
        if (isShown)
        {
            _listInvalidated();
        }

        return written;
    }

    /// <summary>
    /// Stores the draft of the open room once the text, the quote and the mode have rested. The conversation list is not rebuilt for it.
    /// </summary>
    public void StoreSoon()
    {
        this.CancelWaiting();
        if (_closed || _room.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        _waiting = new CancellationTokenSource();
        _ = this.StoreAfterPauseAsync(_waiting.Token);
    }

    /// <summary>The workspace closes: the draft of the open room is stored, and nothing is written after it.</summary>
    public void Dispose()
    {
        _ = this.StoreAsync();
        _closed = true;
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

        // What was just put back is stored already.
        this.CancelWaiting();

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
        if (_closed || !_preferences.Current.AutoRestoreDrafts || _store.TryGet(roomId, out _))
        {
            return false;
        }

        _store.Save(roomId, text, quote, ComposerMode.PublicReply);
        if (_store.TryGet(roomId, out RoomDraftState? draft))
        {
            this.Write(roomId, draft);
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
            this.Write(roomId, blanked);
        }
    }

    /// <summary>Drops the draft of one room, also from this device.</summary>
    public void Discard(Guid roomId)
    {
        _store.Remove(roomId);
        this.Write(roomId, null);
    }

    /// <summary>Drops every draft, also from this device.</summary>
    public void DiscardAll()
    {
        foreach (Guid roomId in _store.RoomIds.ToArray())
        {
            this.Write(roomId, null);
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
        this.Write(roomId, null);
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

    private Task StoreAsync()
    {
        this.CancelWaiting();
        Guid roomId = _room.ActiveRoomId;
        if (_closed || roomId == Guid.Empty)
        {
            return _lastWrite;
        }

        if (!_preferences.Current.AutoRestoreDrafts)
        {
            _store.Remove(roomId);
            return _lastWrite;
        }

        // With the word an input method is still composing: the app may be lost before it is committed.
        _store.Save(roomId, _composer.ComposerTextWithPreedit, _composer.ActiveQuoteReply, _composer.ActiveComposerMode);
        this.Write(roomId, _store.TryGet(roomId, out RoomDraftState? current) ? current : null);
        return _lastWrite;
    }

    private void Write(Guid roomId, RoomDraftState? draft)
        => _lastWrite = _session.SaveDraftAsync(roomId, draft, CancellationToken.None);

    private void CancelWaiting()
    {
        _waiting?.Cancel();
        _waiting?.Dispose();
        _waiting = null;
    }

    private async Task StoreAfterPauseAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(s_pause, _time, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // Cancelled after the delay ended, before this continued.
        if (!token.IsCancellationRequested)
        {
            _ = this.StoreAsync();
        }
    }
}
