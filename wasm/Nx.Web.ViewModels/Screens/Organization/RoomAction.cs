// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>A change to a room that waits for the administrator's confirmation.</summary>
/// <param name="Kind">What would change.</param>
/// <param name="MemberId">The member it is about; empty when it is about the room.</param>
/// <param name="Name">The member's name, or the room's name when it is about the room.</param>
public sealed record RoomAction(RoomActionKind Kind, Guid MemberId, string Name)
{
    /// <summary>Gets the localization key of the question asked; <c>{0}</c> is <see cref="Name"/>.</summary>
    public string QuestionKey => "Rooms_Confirm_" + this.Kind;

    /// <summary>
    /// Gets a value indicating whether the change also cuts off older messages for whoever joins the room later: an add
    /// or an appointment in a private channel, which the confirmation has to say.
    /// </summary>
    public bool HidesHistoryFromLaterMembers { get; init; }

    /// <summary>Gets the localization key of the confirm button and of the message shown after the change.</summary>
    public string ConfirmKey => "Rooms_Do_" + this.Kind;

    /// <summary>Gets the localization key of the message shown after the change.</summary>
    public string DoneKey => "Toast_Room" + this.Kind;

    /// <summary>Gets a value indicating whether the change takes something away from somebody.</summary>
    public bool IsDestructive => this.Kind is RoomActionKind.RemoveMember or RoomActionKind.RemoveOwner or RoomActionKind.Close;
}
