// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>External messaging channel provider.</summary>
public enum ChannelKind : short
{
    /// <summary>Zalo personal account (Zalo.Net).</summary>
    ZaloPersonal = 1,

    /// <summary>Facebook Page Messenger.</summary>
    FacebookPage = 2,
}
