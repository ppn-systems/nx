// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Registry;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SandboxGuardTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("")]
    public void SandboxAdapters_NonDevelopmentEnvironment_ThrowsInvalidOperationException(string environmentName)
    {
        _ = Assert.Throws<InvalidOperationException>(() => new SandboxOidcVerifier(environmentName));
        _ = Assert.Throws<InvalidOperationException>(() => new InMemoryTenantRegistry(environmentName));
    }

    [Fact]
    public void SandboxAdapters_DevelopmentEnvironment_Succeeds()
    {
        SandboxOidcVerifier verifier = new("Development");
        InMemoryTenantRegistry registry = new("Development");

        Assert.NotNull(verifier);
        Assert.NotNull(registry);
    }
}
