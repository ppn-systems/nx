// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>Which characters the provider's own id of an account (for example a Page id) may hold.</summary>
public enum ExternalAccountIdFormat
{
    /// <summary>Any printable characters.</summary>
    Any = 0,

    /// <summary>ASCII digits only.</summary>
    Digits = 1,
}
