// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Storage;

/// <summary>Outcome of <see cref="AttachmentForwardPolicy.Evaluate"/>.</summary>
public enum AttachmentForwardDecision
{
    /// <summary>The attachment may be cloned into the destination room.</summary>
    Allowed = 0,

    /// <summary>The object is already bound to the destination room; the ordinary send path applies.</summary>
    NotAForward = 1,

    /// <summary>The object is missing, in another organization, not committed or not room-bound (answered as not found).</summary>
    ObjectUnavailable = 2,

    /// <summary>The object purpose is not a chat attachment (for example omnichannel media or an avatar).</summary>
    WrongPurpose = 3,

    /// <summary>The source room does not exist (answered as not found).</summary>
    SourceRoomUnavailable = 4,

    /// <summary>The caller is not an active member of the source room (answered as not found).</summary>
    SourceNotMember = 5,

    /// <summary>The source room blocks sharing of its content.</summary>
    SourceSharingBlocked = 6,
}
