// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>The strings of a poll card, resolved once per language.</summary>
public sealed record PollLabels(
    CultureInfo Culture,
    string VoterCountFormat,
    string OptionResultFormat,
    string SelectedOptionFormat,
    string Anonymous,
    string Multiple,
    string EndsAtFormat,
    string Closed,
    string ShowVoters,
    string MoreVoters,
    string Close)
{
    internal static PollLabels Create(LocalizationService loc)
        => new(
            loc.ActiveCulture,
            loc.Get("PollVoterCountFormat"),
            loc.Get("PollOptionResultFormat"),
            loc.Get("PollOptionSelectedFormat"),
            loc.Get("PollAnonymousBadge"),
            loc.Get("PollMultipleBadge"),
            loc.Get("PollEndsAtFormat"),
            loc.Get("PollClosedBadge"),
            loc.Get("PollShowVotersButton"),
            loc.Get("PollMoreVotersButton"),
            loc.Get("PollCloseButton"));
}
