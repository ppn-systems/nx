// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Per-room composer draft preserved when switching conversations.
/// </summary>
public sealed record RoomDraftState(
    string Text,
    QuoteReplyPreview? QuoteReply,
    ComposerMode Mode);
