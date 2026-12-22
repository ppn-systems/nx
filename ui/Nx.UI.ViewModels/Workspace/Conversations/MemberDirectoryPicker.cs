// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// Consolidates organization colleague directory loading and diacritic-insensitive filtering
/// across New Direct Chat, Create Group, and Add Members modals.
/// </summary>
internal static class MemberDirectoryPicker
{
    public static async Task<List<ConversationMemberItem>> LoadColleaguesAsync(
        IWorkspaceSession session,
        Guid selfMemberId,
        CancellationToken ct)
    {
        IReadOnlyList<ConversationMemberItem> directory = await session
            .LoadOrganizationDirectoryAsync(ct)
            .ConfigureAwait(true);

        List<ConversationMemberItem> colleagues = new(directory.Count);
        for (int i = 0; i < directory.Count; i++)
        {
            ConversationMemberItem member = directory[i];
            if (member.MemberId != selfMemberId)
            {
                colleagues.Add(member);
            }
        }

        return colleagues;
    }

    public static List<DirectoryMemberItemViewModel> FilterColleagues(
        IReadOnlyList<ConversationMemberItem> all,
        string query,
        Func<Guid, Task> onStartDirectChat,
        Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)>? getRelationship = null,
        Core.Localization.LocalizationService? localization = null,
        Func<Guid, Task>? onAddFriend = null,
        Func<Guid, Task>? onAcceptRequest = null,
        Func<Guid, Task>? onCancelRequest = null)
    {
        FoldedQuery foldedQuery = FoldedQuery.Create(query);
        List<DirectoryMemberItemViewModel> filtered = [];
        for (int i = 0; i < all.Count; i++)
        {
            ConversationMemberItem member = all[i];
            if (!foldedQuery.Matches(member.DisplayName)
                && !foldedQuery.Matches(member.RoleLabel))
            {
                continue;
            }

            (ContactRelationshipKind rel, Guid? reqId) = getRelationship is not null
                ? getRelationship(member.MemberId)
                : (ContactRelationshipKind.None, null);

            filtered.Add(new DirectoryMemberItemViewModel(
                member.MemberId,
                member.DisplayName,
                member.RoleLabel,
                member.AvatarColorIndex,
                member.IsOnline,
                onStartDirectChat,
                rel,
                reqId,
                localization,
                onAddFriend,
                onAcceptRequest,
                onCancelRequest));
        }

        return filtered;
    }

    public static async Task<List<AddMemberCandidateViewModel>> LoadCandidatesAsync(
        IWorkspaceSession session,
        Guid selfMemberId,
        HashSet<Guid>? alreadyJoinedIds,
        Guid? preselectedPeerId,
        string joinedLabel,
        Action onSelectionChanged,
        CancellationToken ct)
    {
        IReadOnlyList<ConversationMemberItem> directory = await session
            .LoadOrganizationDirectoryAsync(ct)
            .ConfigureAwait(true);

        List<AddMemberCandidateViewModel> candidates = new(directory.Count);
        for (int i = 0; i < directory.Count; i++)
        {
            ConversationMemberItem member = directory[i];
            if (member.MemberId == selfMemberId)
            {
                continue;
            }

            bool isJoined = alreadyJoinedIds is not null && alreadyJoinedIds.Contains(member.MemberId);
            candidates.Add(new AddMemberCandidateViewModel(
                member.MemberId,
                member.DisplayName,
                member.RoleLabel,
                isJoined,
                joinedLabel,
                onSelectionChanged)
            {
                IsSelected = preselectedPeerId is { } peerId && peerId == member.MemberId,
            });
        }

        return candidates;
    }

    public static List<AddMemberCandidateViewModel> FilterCandidates(
        IReadOnlyList<AddMemberCandidateViewModel> all,
        string query)
    {
        FoldedQuery foldedQuery = FoldedQuery.Create(query);
        List<AddMemberCandidateViewModel> filtered = [];
        for (int i = 0; i < all.Count; i++)
        {
            AddMemberCandidateViewModel candidate = all[i];
            if (!foldedQuery.Matches(candidate.DisplayName)
                && !foldedQuery.Matches(candidate.RoleLabel))
            {
                continue;
            }

            filtered.Add(candidate);
        }

        return filtered;
    }

    public static int CountSelected(IReadOnlyList<AddMemberCandidateViewModel> all)
    {
        int count = 0;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].IsSelected && all[i].CanSelect)
            {
                count++;
            }
        }

        return count;
    }
}
