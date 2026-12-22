// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Storage;

namespace Nx.Domain.Storage;

/// <summary>
/// Pure rule deciding whether a stored chat attachment of one room may be forwarded into another room.
/// </summary>
/// <remarks>
/// Precondition: destination membership, archive state and post permission were already checked by the caller.
/// A forward clones the storage object row into the destination room (new id, same object key); the clone has its own
/// lifecycle, so recalling or purging the source row never touches the forwarded copy. Only the blob is shared, which is why
/// the retention purge deletes a blob only when no other non-pending-delete row references the same object key.
/// A same-room send of an object already referenced by a message is a forward as well, so each message owns its row.
/// Precedence is the order of <see cref="AttachmentForwardDecision"/>: the first failing rule wins.
/// </remarks>
public static class AttachmentForwardPolicy
{
    /// <summary>Evaluates <paramref name="facts"/>.</summary>
    public static AttachmentForwardDecision Evaluate(AttachmentForwardFacts facts)
    {
        StorageObjectRecord? obj = facts.StorageObject;
        if (obj is not null && obj.OrganizationId == facts.OrganizationId && obj.RoomId == facts.DestinationRoomId
            && !facts.ObjectReferencedByMessage)
        {
            return AttachmentForwardDecision.NotAForward;
        }

        if (obj is null
            || obj.OrganizationId != facts.OrganizationId
            || obj.Status != StorageObjectStatus.Committed
            || obj.RoomId is null)
        {
            return AttachmentForwardDecision.ObjectUnavailable;
        }

        if (obj.Purpose != StorageObjectPurpose.ChatAttachment)
        {
            return AttachmentForwardDecision.WrongPurpose;
        }

        if (!facts.SourceRoomFound)
        {
            return AttachmentForwardDecision.SourceRoomUnavailable;
        }

        if (!facts.CallerIsActiveSourceMember)
        {
            return AttachmentForwardDecision.SourceNotMember;
        }

        return facts.SourceSharingBlocked
            ? AttachmentForwardDecision.SourceSharingBlocked
            : AttachmentForwardDecision.Allowed;
    }
}
