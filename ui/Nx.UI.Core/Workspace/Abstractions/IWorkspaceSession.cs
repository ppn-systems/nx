// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>
/// Isolated per-scope workspace session abstraction backed by a live socket, or in memory by tests.
/// </summary>
public interface IWorkspaceSession
    : IChatWorkspaceSession,
      IOmnichannelWorkspaceSession,
      IAccountWorkspaceSession,
      IOrganizationProfileWorkspaceSession,
      IAnnouncementWorkspaceSession,
      ILocalCacheWorkspaceSession,
      IChatMessageActionWorkspaceSession,
      IChannelMessageRecallWorkspaceSession,
      ISessionConnectionWorkspaceSession,
      IConnectionCheckWorkspaceSession,
      IRateLimitWorkspaceSession,
      ILocalDataWorkspaceSession,
      IPushRegistrationWorkspaceSession,
      IRoomHistoryWorkspaceSession,
      IRoomMembersWorkspaceSession,
      IMemberNameWorkspaceSession,
      ICustomerAccessWorkspaceSession,
      ICustomerExportSource
{
    /// <summary>The colleagues the member is a friend of, the requests and the invitations.</summary>
    IContactWorkspaceSession Contacts { get; }

    /// <summary>The profiles of the member and of the colleagues.</summary>
    IProfileWorkspaceSession Profile { get; }

    /// <summary>The members, the profile and the rules of a group or channel, and the groups shared with a colleague.</summary>
    IRoomManagementWorkspaceSession RoomManagement { get; }

    /// <summary>The notes and reminders on a room's board.</summary>
    IRoomBoardWorkspaceSession RoomBoard { get; }

    /// <summary>The member's own conversation labels.</summary>
    IConversationLabelWorkspaceSession Labels { get; }

    /// <summary>The organization's tags on customer conversations, through the same calls as the labels.</summary>
    IConversationLabelWorkspaceSession Tags { get; }

    /// <summary>The quick replies of customer conversations.</summary>
    IQuickReplyWorkspaceSession QuickReplies { get; }

    /// <summary>The polls of internal rooms.</summary>
    IPollWorkspaceSession Polls { get; }

    /// <summary>The polls of a platform's groups.</summary>
    IChannelPollWorkspaceSession ChannelPolls { get; }

    /// <summary>The friend requests a channel account received.</summary>
    IChannelFriendInviteWorkspaceSession FriendInvites { get; }

    /// <summary>The bytes of stored objects: pictures and files, from this device or the server.</summary>
    IObjectStorageWorkspaceSession Objects { get; }

    /// <summary>Search of messages and the older pages of an internal room's history.</summary>
    IMessageSearchWorkspaceSession Search { get; }

    /// <summary>The notification level, read state, history clearing and leaving of the member's rooms.</summary>
    IRoomPreferenceWorkspaceSession RoomPreferences { get; }

    /// <summary>The messages that carry a file.</summary>
    IAttachmentWorkspaceSession Attachments { get; }

    /// <summary>Updates personal pin, mute, and hide state for a conversation.</summary>
    Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default);

    /// <summary>Takes the overseen rooms and their messages out of memory; answers still out are dropped.</summary>
    void CloseOverseeRooms();

    /// <summary>
    /// Lists non-member channels reviewable in read-only oversee mode (every call is audited server-side).
    /// Implementations without oversee support must answer <see cref="OpStatus.Forbidden"/> themselves.
    /// </summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Reads a page of a non-member channel's history strictly before <paramref name="beforeRoomSeq"/> (<c>0</c> = newest).
    /// Results are memory-only and never reach the local store. Implementations without oversee support must answer <see cref="OpStatus.Forbidden"/> themselves.
    /// </summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadOverseeRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default);
}
