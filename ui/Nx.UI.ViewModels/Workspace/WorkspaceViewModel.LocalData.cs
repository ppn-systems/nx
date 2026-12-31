// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What the member wrote and did not send, for a workspace that closes and is opened again.</summary>
public sealed partial class WorkspaceViewModel
{
    /// <summary>The drafts and unsent messages held now, whether or not the device could store them.</summary>
    internal (IReadOnlyDictionary<Guid, RoomDraftState> Drafts, IReadOnlyList<KeptMessage> Messages) CopyUnsent()
    {
        Dictionary<Guid, RoomDraftState> drafts = [];
        foreach (Guid roomId in _draftStore.RoomIds)
        {
            if (_draftStore.TryGet(roomId, out RoomDraftState? draft) && draft is not null)
            {
                drafts[roomId] = draft;
            }
        }

        return (drafts, [.. _cache.KeptEntries]);
    }
}
