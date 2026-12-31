// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.Core.Rooms;

/// <summary>
/// Per-room composer draft preserved when switching conversations.
/// </summary>
public sealed record RoomDraftState(
    string Text,
    QuoteReplyPreview? QuoteReply,
    ComposerMode Mode);
