// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Deployment topology mode registered for an organization in EYC.
/// </summary>
public enum EycDeploymentMode
{
    /// <summary>Shared multi-tenant SaaS cluster (one organization per node).</summary>
    Saas = 1,

    /// <summary>Customer-hosted single-node Docker Compose deployment.</summary>
    SelfHost = 2,
}
