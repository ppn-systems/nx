// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Identity;

/// <summary>
/// Supported external OpenID Connect identity providers.
/// </summary>
public enum OidcProvider : byte
{
    /// <summary>Google Workspace / Google Identity OpenID Connect.</summary>
    Google = 1,

    /// <summary>Microsoft Entra ID (work/school multi-tenant v2.0).</summary>
    MicrosoftEntra = 2,
}
