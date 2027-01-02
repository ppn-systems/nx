// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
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
      ILocalCacheWorkspaceSession,
      ISessionConnectionWorkspaceSession,
      IConnectionCheckWorkspaceSession,
      IRateLimitWorkspaceSession,
      ILocalDataWorkspaceSession,
      IPushRegistrationWorkspaceSession,
      IRoomHistoryWorkspaceSession,
      IRoomMembersWorkspaceSession,
      IMemberNameWorkspaceSession,
      ICustomerAccessWorkspaceSession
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

    /// <summary>The colleagues of the organization, found and named.</summary>
    IMemberDirectoryWorkspaceSession MemberDirectory { get; }

    /// <summary>Extended channel workspace operations, live signals, and outbound typing.</summary>
    IChannelToolsWorkspaceSession ChannelTools { get; }

    /// <summary>Creating, finding and opening internal rooms.</summary>
    IRoomDirectoryWorkspaceSession RoomDirectory { get; }

    /// <summary>Reactions to messages.</summary>
    IReactionWorkspaceSession Reactions { get; }

    /// <summary>The recall of a message sent to a customer.</summary>
    IChannelMessageRecallWorkspaceSession ChannelRecall { get; }

    /// <summary>Edit, recall, pin and removal from the member's own view.</summary>
    IChatMessageActionWorkspaceSession MessageActions { get; }

    /// <summary>The customer conversations: their changes, assignees and unread marker.</summary>
    ICustomerConversationWorkspaceSession CustomerConversations { get; }

    /// <summary>The customer contacts behind the conversations.</summary>
    ICustomerContactWorkspaceSession CustomerContacts { get; }

    /// <summary>The channel accounts of customer conversations.</summary>
    IChannelAccountWorkspaceSession ChannelAccounts { get; }

    /// <summary>The export of one customer's personal data.</summary>
    ICustomerExportSource CustomerExport { get; }

    /// <summary>The announcements of the organization.</summary>
    IAnnouncementWorkspaceSession Announcements { get; }

    /// <summary>The organization's own name and logo.</summary>
    IOrganizationProfileWorkspaceSession OrganizationProfile { get; }

    /// <summary>Where the member is signed in.</summary>
    IDeviceSessionWorkspaceSession DeviceSessions { get; }

    /// <summary>The read-only oversee mode.</summary>
    IOverseeWorkspaceSession Oversee { get; }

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
}
