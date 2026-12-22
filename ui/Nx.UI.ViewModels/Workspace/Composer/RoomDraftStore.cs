// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Per-room composer draft store preserving unsent text, quote-reply targets, and composer mode.
/// </summary>
internal sealed class RoomDraftStore
{
    private readonly Dictionary<Guid, RoomDraftState> _drafts = [];

    public IReadOnlyCollection<Guid> RoomIds => _drafts.Keys;

    public void ClearAll() => _drafts.Clear();

    public void Load(IReadOnlyDictionary<Guid, RoomDraftState> drafts)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        foreach (KeyValuePair<Guid, RoomDraftState> pair in drafts)
        {
            // An in-memory draft typed since startup wins over the persisted one.
            _ = _drafts.TryAdd(pair.Key, pair.Value);
        }
    }

    public void Remove(Guid roomId) => _ = _drafts.Remove(roomId);

    public string GetSnippet(Guid roomId)
        => _drafts.TryGetValue(roomId, out RoomDraftState? draft) && !string.IsNullOrWhiteSpace(draft.Text)
            ? draft.Text.Trim()
            : string.Empty;

    public bool TryGet(Guid roomId, out RoomDraftState? draft)
        => _drafts.TryGetValue(roomId, out draft);

    public void Save(Guid roomId, string text, QuoteReplyPreview? quoteReply, ComposerMode mode)
    {
        if (roomId == Guid.Empty)
        {
            return;
        }

        bool hasText = !string.IsNullOrWhiteSpace(text);
        if (!hasText && quoteReply is null && mode == ComposerMode.PublicReply)
        {
            _ = _drafts.Remove(roomId);
            return;
        }

        _drafts[roomId] = new RoomDraftState(text, quoteReply, mode);
    }
}
