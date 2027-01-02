// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>What the session knows of the organization's channel accounts. Nothing here calls the server.</summary>
public interface IChannelAccountWorkspaceSession
{
    /// <summary>
    /// True when the signed-in member is the appointed manager of the channel account. Answers from the session's
    /// state without a network call; false for an empty or unknown id.
    /// </summary>
    bool IsChannelAccountManager(Guid channelAccountId);

    /// <summary>
    /// True only when the server has answered which channel accounts there are and none of them is connected. False
    /// while that is not known, also for a member who may not read the accounts. <see cref="ChannelAccountNoticesChanged"/>
    /// is raised when it may have changed.
    /// </summary>
    bool HasNoChannelAccount { get; }

    /// <summary>Raised when the channel accounts that need a manager's attention changed.</summary>
    event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;

    /// <summary>
    /// Gets the channel accounts that need to be signed in again. Always empty for members without channel
    /// account management. Answers from the session's state without a network call.
    /// </summary>
    Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default);

    /// <summary>
    /// The display name of a channel account, or <see langword="null"/> when the session does not know it. Answers from the
    /// session's state without a network call.
    /// </summary>
    string? FindChannelAccountName(Guid channelAccountId);
}
