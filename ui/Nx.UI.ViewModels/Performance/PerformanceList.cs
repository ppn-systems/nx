// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Performance;

/// <summary>The lists whose frames are measured on their own: the whole set of names a measurement takes.</summary>
public enum PerformanceList
{
    /// <summary>The conversation list.</summary>
    Chats = 0,

    /// <summary>The messages of the open conversation.</summary>
    Messages = 1,

    /// <summary>The contacts section.</summary>
    Contacts = 2,

    /// <summary>The customers section.</summary>
    Customers = 3,
}
