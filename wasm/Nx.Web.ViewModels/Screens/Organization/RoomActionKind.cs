// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>The changes room administration offers.</summary>
public enum RoomActionKind
{
    /// <summary>Make a member of the room one of its owners.</summary>
    AppointOwner = 0,

    /// <summary>Make an owner a plain member.</summary>
    RemoveOwner = 1,

    /// <summary>Add a person to the room.</summary>
    AddMember = 2,

    /// <summary>Remove a member from the room.</summary>
    RemoveMember = 3,

    /// <summary>Close the room to new messages.</summary>
    Close = 4,

    /// <summary>Open a closed room again.</summary>
    Reopen = 5,
}
