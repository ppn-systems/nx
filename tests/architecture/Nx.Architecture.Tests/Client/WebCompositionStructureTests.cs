// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>The portal switches culture at run time, so its build must ship all globalization data.</summary>
public sealed class WebCompositionStructureTests
{
    [Fact]
    public void PortalProject_LoadsAllGlobalizationData()
    {
        string project = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "wasm/Nx.Web/Nx.Web.csproj"));
        Assert.Contains("<BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>", project, StringComparison.Ordinal);
        Assert.Contains("<InvariantGlobalization>false</InvariantGlobalization>", project, StringComparison.Ordinal);
    }
}
