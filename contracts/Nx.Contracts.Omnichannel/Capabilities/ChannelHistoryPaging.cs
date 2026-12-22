// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>Which conversation kinds of a platform the provider can page older history for on demand.</summary>
[Flags]
public enum ChannelHistoryPaging : byte
{
    /// <summary>No provider paging.</summary>
    None = 0,

    /// <summary>The provider pages history of one-to-one threads.</summary>
    Direct = 1,

    /// <summary>The provider pages history of group conversations.</summary>
    Group = 2,
}
