// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Storage;

/// <summary>Facts the service gathers before asking <see cref="AttachmentForwardPolicy"/> for a decision.</summary>
/// <param name="OrganizationId">Organization of the caller.</param>
/// <param name="StorageObject">The object referenced by the send command, or <see langword="null"/> when it was not found.</param>
/// <param name="DestinationRoomId">Room the message is sent to.</param>
/// <param name="SourceRoomFound">Whether the room the object belongs to exists in the caller organization.</param>
/// <param name="CallerIsActiveSourceMember">Whether the caller is an active member of the source room.</param>
/// <param name="SourceSharingBlocked">Whether the source room blocks sharing.</param>
/// <param name="ObjectReferencedByMessage">Whether a message already references the object (a same-room resend of it is then a forward too).</param>
public readonly record struct AttachmentForwardFacts(
    OrganizationId OrganizationId,
    StorageObjectRecord? StorageObject,
    RoomId DestinationRoomId,
    bool SourceRoomFound,
    bool CallerIsActiveSourceMember,
    bool SourceSharingBlocked,
    bool ObjectReferencedByMessage);
