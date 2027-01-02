// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Storage.Abstractions;

namespace Nx.Socket.Connection.Abstractions;

/// <summary>The encrypted connection plus one client per feature, created once per session.</summary>
public interface ISocketSession : ISocketConnection, IRateLimitSignal
{
    /// <summary>Room messages: send, sync, history, search, edit, recall, reactions, pins, typing and read receipts.</summary>
    IChatMessageSocketClient Messages { get; }

    /// <summary>Polls of internal rooms.</summary>
    IPollSocketClient Polls { get; }

    /// <summary>Rooms: creation, membership, management, board and the room list.</summary>
    IRoomSocketClient Rooms { get; }

    /// <summary>Friends, friend requests and room invitations.</summary>
    IContactSocketClient Contacts { get; }

    /// <summary>Personal conversation labels.</summary>
    IConversationLabelSocketClient Labels { get; }

    /// <summary>Read-only audited oversee.</summary>
    IOverseeSocketClient Oversee { get; }

    /// <summary>Administration of the organization's channels.</summary>
    IRoomAdministrationSocketClient RoomAdministration { get; }

    /// <summary>Sign-in, device sessions and the caller password.</summary>
    IDeviceSessionSocketClient DeviceSessions { get; }

    /// <summary>Member directory, profiles and member administration.</summary>
    IMemberSocketClient Members { get; }

    /// <summary>Organization roles, role grants and permission pushes.</summary>
    IRoleSocketClient Roles { get; }

    /// <summary>Audit log, privacy notice and data-subject requests.</summary>
    IComplianceSocketClient Compliance { get; }

    /// <summary>Organization units.</summary>
    IOrganizationUnitSocketClient Units { get; }

    /// <summary>Organization chat settings.</summary>
    IOrganizationSettingsSocketClient Settings { get; }

    /// <summary>Staff records.</summary>
    IStaffRecordSocketClient StaffRecords { get; }

    /// <summary>Announcements to everybody in the organization.</summary>
    IAnnouncementSocketClient Announcements { get; }

    /// <summary>Channel accounts and their linking.</summary>
    IChannelAccountSocketClient ChannelAccounts { get; }

    /// <summary>Password login, account/workspace platform operations, live signals, and outbound typing.</summary>
    IChannelOperationSocketClient ChannelOperations { get; }

    /// <summary>Omnichannel conversations: list, assignment, markers and read state.</summary>
    IConversationSocketClient Conversations { get; }

    /// <summary>Omnichannel conversation messages and notes.</summary>
    IChannelMessageSocketClient ChannelMessages { get; }

    /// <summary>Customer contacts.</summary>
    IChannelContactSocketClient ChannelContacts { get; }

    /// <summary>Channel friend requests and find-by-phone.</summary>
    IChannelFriendSocketClient ChannelFriends { get; }

    /// <summary>Channel group participants.</summary>
    IGroupParticipantSocketClient GroupParticipants { get; }

    /// <summary>Conversation tags.</summary>
    ITagSocketClient Tags { get; }

    /// <summary>Deals of customers and their steps.</summary>
    IDealSocketClient Deals { get; }

    /// <summary>Follow-ups.</summary>
    IFollowUpSocketClient FollowUps { get; }

    /// <summary>Gets the client of the list of customers in care.</summary>
    ICustomerSocketClient Customers { get; }

    /// <summary>Gets the client of the book of all customers.</summary>
    ICustomerBookSocketClient CustomerBook { get; }

    /// <summary>Quick replies.</summary>
    IQuickReplySocketClient QuickReplies { get; }

    /// <summary>Conversation routing and agent availability.</summary>
    IRoutingSocketClient Routing { get; }

    /// <summary>Customer-care figures.</summary>
    ICareReportSocketClient CareReports { get; }

    /// <summary>Object upload and download tickets.</summary>
    IStorageSocketClient Storage { get; }

    /// <summary>The file library.</summary>
    IFileLibrarySocketClient Library { get; }

    /// <summary>Push device registration.</summary>
    IPushDeviceSocketClient PushDevices { get; }
}
