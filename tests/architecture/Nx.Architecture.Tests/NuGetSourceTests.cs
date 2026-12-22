// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that Nalix packages can only be restored from nuget.org.</summary>
public sealed class NuGetSourceTests
{
    [Fact]
    public void NuGetConfig_MapsNalixOnlyToNuGetOrg()
    {
        XDocument config = XDocument.Load(Path.Combine(RepositoryLayout.Root, "nuget.config"));

        string?[] sources =
        [
            .. config.Descendants("packageSourceMapping")
                .Elements("packageSource")
                .Where(static source => source.Elements("package")
                    .Any(static package => ((string?)package.Attribute("pattern"))?.StartsWith("Nalix", StringComparison.OrdinalIgnoreCase) == true))
                .Select(static source => (string?)source.Attribute("key")),
        ];

        Assert.Equal("nuget.org", Assert.Single(sources));
    }
}
