// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>What the page of one member has to show.</summary>
public enum MemberPageState
{
    /// <summary>The member list has not arrived yet.</summary>
    Loading = 0,

    /// <summary>The member list could not be loaded.</summary>
    Failed = 1,

    /// <summary>No member of this organization that the caller can see has this id.</summary>
    NotFound = 2,

    /// <summary>The member's personal data was erased.</summary>
    Erased = 3,

    /// <summary>The member is shown.</summary>
    Ready = 4,
}
