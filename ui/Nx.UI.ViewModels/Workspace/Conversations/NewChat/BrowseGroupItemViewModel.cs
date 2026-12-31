// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>One row of the list of public groups.</summary>
/// <param name="channel">The group.</param>
/// <param name="memberCountText">Its member count in words.</param>
/// <param name="actionText">The text of the row's button: open or join.</param>
public sealed class BrowseGroupItemViewModel(PublicChannelItem channel, string memberCountText, string actionText)
{
    /// <summary>Group identifier.</summary>
    public Guid RoomId { get; } = channel.RoomId;

    /// <summary>Group name.</summary>
    public string Name { get; } = channel.Name;

    /// <summary>Group description; may be empty.</summary>
    public string Topic { get; } = channel.Topic;

    /// <summary>True when <see cref="Topic"/> has something to show.</summary>
    public bool HasTopic => this.Topic.Length > 0;

    /// <summary>Member count in words.</summary>
    public string MemberCountText { get; } = memberCountText;

    /// <summary>The text of the row's button.</summary>
    public string ActionText { get; } = actionText;

    /// <summary>What a screen reader says for the button, so that the rows are told apart.</summary>
    public string ActionName => $"{this.ActionText}: {this.Name}";

    /// <summary>True when the signed-in member is in the group: the row opens it instead of joining.</summary>
    public bool IsJoined { get; } = channel.IsJoined;
}
