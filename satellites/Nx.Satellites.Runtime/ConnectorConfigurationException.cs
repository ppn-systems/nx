// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Satellites.Runtime;

/// <summary>Thrown when a required environment variable is missing or malformed; names the variable, never its value.</summary>
public sealed class ConnectorConfigurationException : Exception
{
    /// <summary>Creates the exception with a value-free <paramref name="message"/>.</summary>
    public ConnectorConfigurationException(string message)
        : base(message)
    {
    }
}
