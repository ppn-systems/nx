// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Supported external OpenID Connect identity providers.
/// </summary>
public enum IdentityProviderKind : short
{
    /// <summary>Google Workspace / Google Identity.</summary>
    Google = 1,

    /// <summary>Microsoft Entra ID (v2.0).</summary>
    MicrosoftEntra = 2,
}
