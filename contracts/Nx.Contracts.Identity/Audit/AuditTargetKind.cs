// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Audit;

/// <summary>Kind of object an audit entry's <c>TargetId</c> refers to.</summary>
public enum AuditTargetKind : byte
{
    /// <summary>No target.</summary>
    None = 0,

    /// <summary>Organization member.</summary>
    Member = 1,

    /// <summary>Device session.</summary>
    DeviceSession = 2,

    /// <summary>RBAC role.</summary>
    Role = 3,

    /// <summary>Omnichannel channel account.</summary>
    ChannelAccount = 4,

    /// <summary>Chat message.</summary>
    Message = 5,

    /// <summary>Chat room.</summary>
    Room = 6,

    /// <summary>Organization unit.</summary>
    OrganizationUnit = 7,

    /// <summary>Data-subject request (export or erasure).</summary>
    DataSubjectRequest = 8,

    /// <summary>Omnichannel customer contact.</summary>
    OmniContact = 9,

    /// <summary>Omnichannel conversation tag.</summary>
    Tag = 10,

    /// <summary>Omnichannel quick reply.</summary>
    QuickReply = 11,

    /// <summary>Omnichannel egress proxy.</summary>
    EgressProxy = 12,

    /// <summary>Organization announcement.</summary>
    Announcement = 13,

    /// <summary>Staff record.</summary>
    StaffRecord = 14,
}
