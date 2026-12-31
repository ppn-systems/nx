// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Keeps the shared connector runtime provider-neutral.</summary>
public sealed class ConnectorRuntimeStructureTests
{
    private const string RuntimeDirectory = "satellites/Nx.Satellites.Runtime";

    [Fact]
    public void RuntimeSources_NameNoProviderOrConnector()
    {
        string root = Path.Combine(RepositoryLayout.Root, RuntimeDirectory.Replace('/', Path.DirectorySeparatorChar));
        string[] files = RepositoryLayout.SourceFiles(root);

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string forbidden in new[] { "Zalo", "Messenger", "Nx.Connector", "ChannelKind.ZaloPersonal", "ChannelKind.FacebookPage", "Nx.Infrastructure", "Nx.Host", "Npgsql" })
            {
                Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{Path.GetFileName(file)}: runtime sources must not contain '{forbidden}'.");
            }
        }
    }
}
