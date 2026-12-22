// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Models;

/// <summary>
/// Per-room composer draft preserved when switching conversations.
/// </summary>
public sealed record RoomDraftState(
    string Text,
    QuoteReplyPreview? QuoteReply,
    ComposerMode Mode);
