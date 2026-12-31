// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>A message that may be announced to the member, in the words the room list uses.</summary>
/// <param name="RoomId">The room.</param>
/// <param name="MessageId">The message.</param>
/// <param name="RoomSeq">Its place in the room.</param>
/// <param name="RoomTitle">The room title.</param>
/// <param name="SenderName">The sender.</param>
/// <param name="IsDirect">Whether it is a conversation of two, whose title is the name the member knows the sender by.</param>
/// <param name="Preview">Its text cut short, or a label for its attachment; empty when it must not leave the app.</param>
/// <param name="IsFriendInvite">Whether it is a received friend request, which is not called a new message.</param>
public sealed record ArrivedMessage(Guid RoomId, Guid MessageId, long RoomSeq, string RoomTitle, string SenderName, bool IsDirect, string Preview, bool IsFriendInvite = false);
