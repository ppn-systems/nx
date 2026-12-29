// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.DataSubjects;

/// <summary>Kind of a data-subject request.</summary>
public enum DataSubjectRequestKind : byte
{
    /// <summary>Export of one member's personal data as a zip of JSON files.</summary>
    Export = 1,

    /// <summary>Irreversible erasure of one member's personal data (authored messages stay anonymised).</summary>
    MemberErasure = 2,

    /// <summary>Irreversible erasure of one customer contact's personal data.</summary>
    ContactErasure = 3,

    /// <summary>Export of every group message authored by one Zalo group sender, as a zip of JSON files.</summary>
    GroupSenderExport = 4,

    /// <summary>Irreversible anonymisation of one group sender: provider id replaced by a pseudonymous token, display name removed, message bodies kept.</summary>
    GroupSenderErasure = 5,

    /// <summary>Export of one customer contact's personal data, as a zip of JSON files.</summary>
    ContactExport = 6,
}
