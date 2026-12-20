// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Omnichannel;

namespace Nx.Satellites.Runtime.Ports;

/// <summary>Base adapter identity of a channel connector. Capabilities are separate interfaces implemented by the same object.</summary>
public interface IChannelConnector
{
    /// <summary>The channel this connector serves.</summary>
    ChannelKind Kind { get; }
}
