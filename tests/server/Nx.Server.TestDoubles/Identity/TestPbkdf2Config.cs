// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Codec.Options;
using Nalix.Environment.Configuration;

namespace Nx.Server.TestDoubles.Identity;

/// <summary>
/// Configures fast PBKDF2 iteration counts for unit and integration tests.
/// </summary>
public static class TestPbkdf2Config
{
    /// <summary>Sets PBKDF2 iterations to 1,000 for fast test execution.</summary>
    public static void EnsureFastIterations()
    {
        SecurityOptions security = ConfigurationManager.Instance.Get<SecurityOptions>();
        security.Pbkdf2Iterations = 1_000;
        ConfigurationManager.Instance.MarkManuallyConfigured<SecurityOptions>();
    }
}
