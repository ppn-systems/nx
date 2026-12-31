// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>The strings of a poll card, resolved once per language.</summary>
public sealed record PollLabels(
    CultureInfo Culture,
    string VoterCountFormat,
    string OptionCountFormat,
    string PercentFormat,
    string SelectedOptionFormat,
    string Anonymous,
    string OneChoice,
    string Multiple,
    string EndsAtFormat,
    string Closed,
    string NobodyVoted,
    string NobodyVotedYet,
    string TopSuffix,
    string TiedSuffix,
    string Sending,
    string UnpickHint,
    string End,
    string Close)
{
    internal static PollLabels Create(LocalizationService loc)
        => new(
            loc.ActiveCulture,
            loc.Get("PollVoterCountFormat"),
            loc.Get("PollOptionCountFormat"),
            loc.Get("PollPercentFormat"),
            loc.Get("PollOptionSelectedFormat"),
            loc.Get("PollAnonymousBadge"),
            loc.Get("PollSingleBadge"),
            loc.Get("PollMultipleBadge"),
            loc.Get("PollEndsAtFormat"),
            loc.Get("PollClosedBadge"),
            loc.Get("PollNobodyVoted"),
            loc.Get("PollNobodyVotedYet"),
            loc.Get("PollTopSuffix"),
            loc.Get("PollTiedSuffix"),
            loc.Get("PollSendingSuffix"),
            loc.Get("PollUnpickHint"),
            loc.Get("PollEndButton"),
            loc.Get("PollCloseButton"));
}
