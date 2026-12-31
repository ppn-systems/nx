// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Per-room composer draft store preserving unsent text, quote-reply targets, composer mode and, in memory only,
/// the attachments waiting to be sent.
/// </summary>
internal sealed class RoomDraftStore
{
    private readonly Dictionary<Guid, RoomDraftState> _drafts = [];

    // Apart from the drafts on purpose: a draft is written to disk, file bytes and names never are.
    private readonly Dictionary<Guid, List<PendingAttachmentItemViewModel>> _attachments = [];

    // How often each room was left or deleted, so that a send or an add started before that is dropped.
    private readonly Dictionary<Guid, int> _forgetCounts = [];

    public IReadOnlyCollection<Guid> RoomIds => _drafts.Keys;

    public void ClearAll()
    {
        _drafts.Clear();
        _attachments.Clear();
    }

    public void Forget(Guid roomId)
    {
        _forgetCounts[roomId] = this.ForgetCount(roomId) + 1;
        _ = _drafts.Remove(roomId);
        _ = _attachments.Remove(roomId);
    }

    public int ForgetCount(Guid roomId) => _forgetCounts.GetValueOrDefault(roomId);

    public void AddAttachment(Guid roomId, PendingAttachmentItemViewModel item)
    {
        if (!_attachments.TryGetValue(roomId, out List<PendingAttachmentItemViewModel>? items))
        {
            items = [];
            _attachments[roomId] = items;
        }

        items.Add(item);
    }

    public IReadOnlyList<PendingAttachmentItemViewModel> TakeAttachments(Guid roomId)
        => _attachments.Remove(roomId, out List<PendingAttachmentItemViewModel>? items) ? items : [];

    /// <summary>The number of files waiting for a room whose tray is not shown.</summary>
    public int AttachmentCount(Guid roomId)
        => _attachments.TryGetValue(roomId, out List<PendingAttachmentItemViewModel>? items) ? items.Count : 0;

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
