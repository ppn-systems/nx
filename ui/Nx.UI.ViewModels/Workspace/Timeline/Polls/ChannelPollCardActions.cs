// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>What the card of a platform poll offers beside reading it.</summary>
/// <param name="State">What the member marked and asked for.</param>
/// <param name="CanVote">Whether the member may vote as the organization's account.</param>
/// <param name="CanEnd">Whether the member may end the poll.</param>
/// <param name="VotedText">Who last voted from Nx, or empty.</param>
/// <param name="CreatedText">Who created it from Nx, or empty.</param>
/// <param name="Vote">Sends the whole choice.</param>
/// <param name="End">Asks before the poll is ended.</param>
/// <param name="AddOption">Adds a new option to the poll.</param>
/// <param name="Share">Shares the poll to the group.</param>
public sealed record ChannelPollCardActions(
    ChannelPollActState State,
    bool CanVote,
    bool CanEnd,
    string VotedText,
    string CreatedText,
    Func<IReadOnlyList<int>, Task> Vote,
    Action End,
    Func<string, Task>? AddOption = null,
    Func<Task>? Share = null);
