// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Crm.Reports;

/// <summary>The figure the daily chart shows.</summary>
public enum CareMeasure
{
    /// <summary>Messages received from customers.</summary>
    CustomerMessages,

    /// <summary>Replies sent.</summary>
    Replies,

    /// <summary>Conversations that began.</summary>
    NewConversations,

    /// <summary>Waits answered.</summary>
    AnsweredWaits,

    /// <summary>Median wait.</summary>
    MedianWait,
}
