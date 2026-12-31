// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Timeline.Abstractions;

/// <summary>A timeline row that stands for one message, so that a jump and the reader's place can find it.</summary>
public interface ITimelineMessageRow
{
    /// <summary>The message.</summary>
    Guid MessageId { get; }

    /// <summary>Whether a jump went to it.</summary>
    bool IsHighlighted { get; set; }
}
