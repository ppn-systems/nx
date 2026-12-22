// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>One entry of the shared-media Sender filter dropdown.</summary>
/// <param name="SenderId">Sender identifier; <see langword="null"/> means all senders.</param>
/// <param name="Label">Localized label or sender display name.</param>
/// <param name="IsMine">True when the option stands for the signed-in user.</param>
/// <param name="Initials">Avatar initials (empty for the all-senders option).</param>
/// <param name="ColorIndex">Avatar palette index.</param>
public sealed record SharedMediaSenderOption(Guid? SenderId, string Label, bool IsMine, string Initials = "", int ColorIndex = 0)
{
    /// <summary>True for a concrete sender (the all-senders row has no avatar).</summary>
    public bool HasAvatar => this.SenderId is not null;
}
