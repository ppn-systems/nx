// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What is written under the name of a member, in the language of now. A row stores no such text.</summary>
internal static class MemberSecondLine
{
    /// <summary>The e-mail of a directory entry, otherwise the word for the member's role in the room.</summary>
    public static string Of(ConversationMemberItem member, LocalizationService loc)
        => member.Email.Length > 0 ? member.Email : RoleWord(member.Role, loc);

    /// <summary>The word for a role in a room.</summary>
    public static string RoleWord(RoomMemberRole role, LocalizationService loc)
        => role switch
        {
            RoomMemberRole.Owner => loc.RoleOwnerLabel,
            RoomMemberRole.Moderator => loc.RoleModeratorLabel,
            RoomMemberRole.Member or _ => loc.RoleMemberLabel,
        };
}
