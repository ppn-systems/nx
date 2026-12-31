// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>The strings of the card of a platform poll, resolved once per language.</summary>
public sealed record ChannelPollLabels(
    CultureInfo Culture,
    string TitleFormat,
    string NotRead,
    string Refresh,
    string UpdatedAtFormat,
    string Outdated,
    string CountFormat,
    string OwnChoice,
    string HiddenFormat,
    string Cut,
    string Ended,
    string FailedFormat,
    string TooSoon,
    string ShowMore,
    string Send,
    string TakeBack,
    string VoteAsFormat,
    string PendingFormat,
    string VotedByFormat,
    string CreatedByFormat,
    string Changed,
    string Busy,
    string Limit,
    string RefusedFormat,
    string UnknownFormat,
    string NotSentFormat,
    string End,
    string TooManyOptions,
    string Marked)
{
    internal static ChannelPollLabels Create(LocalizationService loc)
        => new(
            loc.ActiveCulture,
            loc.Get("ChannelPollTitle"),
            loc.Get("ChannelPollNotRead"),
            loc.Get("ChannelPollRefresh"),
            loc.Get("ChannelPollUpdatedAt"),
            loc.Get("ChannelPollOutdated"),
            loc.Get("ChannelPollCount"),
            loc.Get("ChannelPollOwnChoice"),
            loc.Get("ChannelPollHidden"),
            loc.Get("ChannelPollCut"),
            loc.Get("ChannelPollEnded"),
            loc.Get("ChannelPollFailed"),
            loc.Get("ChannelPollTooSoon"),
            loc.Get("ChannelPollShowMore"),
            loc.Get("ChannelPollSend"),
            loc.Get("ChannelPollTakeBack"),
            loc.Get("ChannelPollVoteAs"),
            loc.Get("ChannelPollPending"),
            loc.Get("ChannelPollVotedBy"),
            loc.Get("ChannelPollCreatedBy"),
            loc.Get("ChannelPollChangedNotice"),
            loc.Get("ChannelPollBusy"),
            loc.Get("ChannelPollLimit"),
            loc.Get("ChannelPollRefused"),
            loc.Get("ChannelPollUnknown"),
            loc.Get("ChannelPollNotSent"),
            loc.Get("ChannelPollEnd"),
            loc.Get("ChannelPollTooManyOptions"),
            loc.Get("ChannelPollMarked"));
}
