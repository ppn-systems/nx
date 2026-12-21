// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Socket.Abstractions;

/// <summary>
/// Composite encrypted WebSocket client session abstraction combining connection lifecycle,
/// identity, chat, room management, labels, and storage capabilities.
/// </summary>
public interface ISocketSession :
    ISocketConnection,
    IIdentitySocketClient,
    IChatSocketClient,
    IOmnichannelSocketClient,
    IChannelFriendSocketClient,
    IGroupParticipantSocketClient,
    IRoomManagementSocketClient,
    IConversationLabelSocketClient,
    IContactSocketClient,
    IChatMessageActionSocketClient,
    IChatReactionSocketClient,
    IStorageSocketClient,
    IOverseeSocketClient,
    IOrganizationUnitSocketClient,
    IOrganizationSettingsSocketClient
{
}
