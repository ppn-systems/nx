// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>What one line of the menu of a message does; the members stand in the order of the menu.</summary>
public enum MessageMenuActionKind
{
    /// <summary>Copies the text.</summary>
    Copy,

    /// <summary>Pins or unpins.</summary>
    Pin,

    /// <summary>Opens the edit dialog.</summary>
    Edit,

    /// <summary>Stars or unstars.</summary>
    Star,

    /// <summary>Opens the message details.</summary>
    Details,

    /// <summary>Takes the message back for everybody.</summary>
    Recall,

    /// <summary>Removes the message for the member.</summary>
    Delete,
}

/// <summary>
/// One line of the menu of a message, behind the reactions, reply and share.
/// </summary>
/// <param name="Kind">What it does.</param>
/// <param name="Label">The words a person reads.</param>
/// <param name="Command">What runs; set on every line that is listed, typed as the commands of a row are.</param>
/// <param name="IsDanger">True when it takes something away.</param>
public sealed record MessageMenuAction(MessageMenuActionKind Kind, string Label, IRelayCommand? Command, bool IsDanger = false);
