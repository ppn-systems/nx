// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Internal;

/// <summary>The one place that maps a conversation shape to a Zalo thread type.</summary>
internal static class ZaloThreadTypes
{
    /// <summary>Direct thread, used by outbound paths that always address a one-to-one conversation.</summary>
    public static ZaloThreadType Direct => ForConversation(false);

    /// <summary>Thread type for a conversation that is, or is not, a group.</summary>
    public static ZaloThreadType ForConversation(bool isGroup)
        => isGroup ? ZaloThreadType.Group : ZaloThreadType.User;
}
