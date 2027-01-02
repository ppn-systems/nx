// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Operations;

/// <summary>Transient realtime provider signal categories relayed from a connector.</summary>
public enum ChannelLiveSignalKind : byte
{
    /// <summary>A participant started typing in a conversation.</summary>
    Typing = 1,

    /// <summary>A message was delivered to the recipient.</summary>
    Delivered = 2,

    /// <summary>A message was seen by the recipient.</summary>
    Seen = 3,

    /// <summary>A VoIP call signaling event arrived.</summary>
    Voip = 4,

    /// <summary>A cloud message sync control event arrived.</summary>
    CloudSync = 5,

    /// <summary>A conversation state sync event arrived from another device.</summary>
    ConversationSync = 6,

    /// <summary>A group metadata or membership change event arrived.</summary>
    GroupChanged = 7,
}
