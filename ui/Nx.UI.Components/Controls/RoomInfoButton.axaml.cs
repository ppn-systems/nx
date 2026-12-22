// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Nx.UI.Components.Controls;

/// <summary>A button of the room header: edit the customer, view the peer's profile or edit the room.</summary>
public sealed partial class RoomInfoButton : Button
{
    /// <summary>Initializes a new <see cref="RoomInfoButton"/>.</summary>
    public RoomInfoButton() => this.InitializeComponent();

    /// <summary>
    /// Picks the action from: customer room, group or channel, may edit, room title, then the texts to edit the
    /// customer, view the profile and edit the room. A group the member may not edit is named by its title.
    /// </summary>
    public static IMultiValueConverter ActionName { get; } =
        new FuncMultiValueConverter<object?, object?>(static values => values.ToArray() switch
        {
            [true, _, _, _, var editCustomer, _, _] => editCustomer,
            [false, false, _, _, _, var viewProfile, _] => viewProfile,
            [false, true, true, _, _, _, var editRoom] => editRoom,
            [false, true, false, var title, _, _, _] => title,
            _ => null,
        });

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);
}
