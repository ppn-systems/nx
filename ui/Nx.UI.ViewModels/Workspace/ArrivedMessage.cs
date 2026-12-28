// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>A message that may be announced to the member, in the words the room list uses.</summary>
/// <param name="RoomId">The room.</param>
/// <param name="MessageId">The message.</param>
/// <param name="RoomSeq">Its place in the room.</param>
/// <param name="RoomTitle">The room title.</param>
/// <param name="SenderName">The sender; the room title in a conversation of two.</param>
/// <param name="Preview">Its text cut short, or a label for its attachment; empty when it must not leave the app.</param>
public sealed record ArrivedMessage(Guid RoomId, Guid MessageId, long RoomSeq, string RoomTitle, string SenderName, string Preview);
