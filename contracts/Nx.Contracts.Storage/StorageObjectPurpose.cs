// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>
/// Purpose category for an object stored in S3-compatible private storage.
/// </summary>
public enum StorageObjectPurpose : byte
{
    /// <summary>Circular avatar image for a user profile.</summary>
    UserAvatar = 1,

    /// <summary>Cover banner image for a user profile.</summary>
    UserCover = 2,

    /// <summary>Avatar image for a group or channel.</summary>
    RoomAvatar = 3,

    /// <summary>Image, video, or file attachment shared inside a room.</summary>
    ChatAttachment = 4,

    /// <summary>Provider media (inbound attachment or contact avatar) re-hosted by a satellite; never uploaded by a client.</summary>
    OmniMedia = 5,

    /// <summary>Generated member data export zip; never uploaded or downloaded through the generic storage opcodes.</summary>
    DataExport = 6,

    /// <summary>Logo of the organization; uploaded by a member who may change organization settings.</summary>
    OrganizationLogo = 7,

    /// <summary>A paper of a staff record; reached only through the audited staff-file requests.</summary>
    StaffRecordFile = 8,
}
