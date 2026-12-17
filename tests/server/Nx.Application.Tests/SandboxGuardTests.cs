// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Infrastructure.Eyc;
using Nx.Infrastructure.Oidc;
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
        _ = Assert.Throws<InvalidOperationException>(() => new InMemoryEycRegistry(environmentName));
    }

    [Fact]
    public void SandboxAdapters_DevelopmentEnvironment_Succeeds()
    {
        SandboxOidcVerifier verifier = new("Development");
        InMemoryEycRegistry eyc = new("Development");

        Assert.NotNull(verifier);
        Assert.NotNull(eyc);
    }
}
