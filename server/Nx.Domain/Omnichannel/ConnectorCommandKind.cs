// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Command kind sent from Nx.Host to a connector process.</summary>
public enum ConnectorCommandKind : short
{
    /// <summary>Start a QR-code login.</summary>
    StartQrLogin = 1,

    /// <summary>Cancel a pending QR-code login.</summary>
    CancelQrLogin = 2,

    /// <summary>Disconnect a channel account.</summary>
    DisconnectAccount = 3,

    /// <summary>Reconnect a channel account.</summary>
    ReconnectAccount = 4,

    /// <summary>Send a typing indicator to a customer thread (ephemeral, never retried).</summary>
    Typing = 10,

    /// <summary>Mark a customer thread seen up to a provider message (ephemeral, never retried).</summary>
    Seen = 11,
}
