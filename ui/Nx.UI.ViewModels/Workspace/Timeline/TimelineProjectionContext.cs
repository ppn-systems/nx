// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Localization;

using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>What one projection pass reads besides the room and its messages.</summary>
internal sealed class TimelineProjectionContext
{
    public required DateTimeOffset NowUtc { get; init; }

    /// <summary>Whether the server can be asked now.</summary>
    public required bool IsOnline { get; init; }

    /// <summary>Whether the composer writes an internal note of a customer conversation, which can quote nothing.</summary>
    public required bool IsComposingNote { get; init; }

    /// <summary>Whether the member administers the organization.</summary>
    public required bool IsOrganizationAdmin { get; init; }

    /// <summary>Whether the server reads the results of platform polls.</summary>
    public bool CanReadChannelPolls { get; init; }

    /// <summary>The signed-in member.</summary>
    public Guid MemberId { get; init; }

    /// <summary>Whether the server sends votes, ends and creates of platform polls.</summary>
    public bool CanActOnChannelPolls { get; init; }

    /// <summary>Whether the server answers received friend requests; <see langword="null"/> until it said.</summary>
    public bool? CanAnswerFriendInvites { get; init; }

    /// <summary>What the member pressed on the card of a message, or <see langword="null"/>.</summary>
    public required Func<Guid, FriendInviteActState?> FriendInviteAct { get; init; }

    /// <summary>Sends an answer to the card of a row.</summary>
    public required Action<FriendInviteEntryViewModel, ChannelFriendInviteAnswer> AnswerFriendInvite { get; init; }

    /// <summary>The name of a colleague a platform poll names.</summary>
    public Func<Guid, string?>? ChannelPollMemberName { get; init; }

    public required LocalizationService Loc { get; init; }

    public required TimelineLabels Labels { get; init; }

    public required IMessageRowActions Actions { get; init; }

    public required bool AutoPreloadMedia { get; init; }

    /// <summary>The message a jump went to, or empty.</summary>
    public Guid HighlightedMessageId { get; init; }

    public required IReadOnlySet<Guid> ManuallyLoadedAttachments { get; init; }

    public required IReadOnlySet<Guid> AdminSenderIds { get; init; }

    public required IReadOnlyDictionary<Guid, string> MentionDirectory { get; init; }

    public required IReadOnlySet<Guid> StarredMessageIds { get; init; }

    public required RecallAuthority RecallAuthority { get; init; }

    public required byte[]? RoomAvatarBytes { get; init; }

    /// <summary>The picture object of every member of the open room who has one.</summary>
    public required IReadOnlyDictionary<Guid, Guid> MemberPictureIds { get; init; }

    /// <summary>The bytes of a picture object, or <see langword="null"/> after asking for one not held yet.</summary>
    public required Func<Guid, byte[]?> PictureOf { get; init; }

    public required Action? OpenInviteMembers { get; init; }

    public required Func<Guid, string?> SavedPathOf { get; init; }

    public required Func<Guid, string?> SeenByLabelOf { get; init; }

    public required Func<Guid, bool> IsCachedLocally { get; init; }

    public required Func<Guid, Task<byte[]?>> DownloadObjectBytes { get; init; }

    public required IVideoPlaybackService? VideoPlayback { get; init; }

    /// <summary>What is known about the held history of the room; <see langword="null"/> when nothing is.</summary>
    public State.RoomCoverage? Coverage { get; init; }

    /// <summary>Loads what is missing at a gap.</summary>
    public Action<HistoryGapEntryViewModel>? LoadGap { get; init; }
}
