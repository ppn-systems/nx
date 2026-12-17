// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Codec.Options;
using Nalix.Environment.Configuration;

namespace Nx.Application.Tests;

internal static class TestPbkdf2Config
{
    public static void EnsureFastIterations()
    {
        SecurityOptions security = ConfigurationManager.Instance.Get<SecurityOptions>();
        security.Pbkdf2Iterations = 1_000;
        ConfigurationManager.Instance.MarkManuallyConfigured<SecurityOptions>();
    }
}
