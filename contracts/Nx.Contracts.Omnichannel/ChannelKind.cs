// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Kind of external messaging channel.
/// </summary>
public enum ChannelKind : byte
{
    /// <summary>Zalo personal account.</summary>
    ZaloPersonal = 1,

    /// <summary>Facebook Page Messenger.</summary>
    FacebookPage = 2,
}
