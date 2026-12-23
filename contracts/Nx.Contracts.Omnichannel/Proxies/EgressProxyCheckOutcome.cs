// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Proxies;

/// <summary>Result of the last check of an egress proxy.</summary>
public enum EgressProxyCheckOutcome : byte
{
    /// <summary>Not checked since the address or the credentials last changed.</summary>
    None = 0,

    /// <summary>A connection to the provider was opened through the proxy.</summary>
    Works = 1,

    /// <summary>The proxy could not be resolved or reached.</summary>
    Unreachable = 2,

    /// <summary>The proxy refused the credentials, or the stored credentials cannot be read.</summary>
    CredentialsRefused = 3,

    /// <summary>The proxy address is an internal address.</summary>
    AddressNotAllowed = 4,

    /// <summary>The proxy answered, but it could not reach the provider.</summary>
    ProviderUnreachable = 5,
}
