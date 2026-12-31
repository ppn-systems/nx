// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Contacts.Abstractions;

/// <summary>
/// Optional capability: the sender of an internal message and the peer of a direct chat are ids, and the session looks
/// their names up.
/// </summary>
public interface IMemberNameWorkspaceSession
{
    /// <summary>Raised, on any thread, when names were learnt or changed after messages may already be on screen.</summary>
    event Action? MemberNamesChanged;

    /// <summary>
    /// Returns <paramref name="message"/> under the sender's current name; the same instance when there is nothing to
    /// change. Never calls the server.
    /// </summary>
    ChatMessageItem WithMemberName(ChatMessageItem message);

    /// <summary>
    /// <paramref name="room"/>, with the current name of the sender before its preview and, for a direct chat, the
    /// current name of the other person as its title. An unknown name is asked for.
    /// </summary>
    /// <param name="room">The room.</param>
    ConversationRoomItem WithMemberName(ConversationRoomItem room);

    /// <summary><paramref name="member"/>, under the erased label when the member was erased.</summary>
    /// <param name="member">The member of a room.</param>
    ConversationMemberItem WithMemberName(ConversationMemberItem member);
}
