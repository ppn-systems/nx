// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards: both processes zero the Page-token working key when they shut down.</summary>
public sealed class PageTokenProtectorLifetimeTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void HostProgram_DisposesPageTokenProtector_AfterRuntimeBlock()
    {
        string program = Read("server/Nx.Host/Composition/PostgresHost.cs");
        int create = program.IndexOf("CreatePageTokenProtector(", StringComparison.Ordinal);
        int scope = program.IndexOf("using IDisposable? pageTokenProtectorScope = pageTokenProtector as IDisposable;", StringComparison.Ordinal);
        int runtime = program.IndexOf("await using (runtime.ConfigureAwait(false))", scope + 1, StringComparison.Ordinal);

        Assert.True(create >= 0);
        Assert.True(scope > create);
        Assert.True(runtime > scope);
    }

    [Fact]
    public void ConnectorProgram_DisposesPageTokenProtector()
    {
        string program = Read("satellites/Nx.Connector.Messenger/Program.cs");
        int scope = program.IndexOf("using ChaChaPageTokenProtector? pageTokensScope = pageTokens;", StringComparison.Ordinal);
        int run = program.IndexOf("supervisor.RunAsync", StringComparison.Ordinal);

        Assert.Contains("PageTokenKeyAbsent()", program, StringComparison.Ordinal);
        Assert.True(scope >= 0);
        Assert.True(run > scope);
    }
}
