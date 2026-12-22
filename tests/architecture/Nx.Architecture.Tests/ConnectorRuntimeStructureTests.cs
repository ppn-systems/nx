// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the shared connector runtime provider-neutral and the connectors isolated and on its run loop.</summary>
public sealed class ConnectorRuntimeStructureTests
{
    private const string RuntimeDirectory = "satellites/Nx.Satellites.Runtime";

    [Fact]
    public void RuntimeSources_NameNoProviderOrConnector()
    {
        string root = Path.Combine(RepositoryLayout.Root, RuntimeDirectory.Replace('/', Path.DirectorySeparatorChar));
        string[] files = [.. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(static f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string forbidden in new[] { "Zalo", "Messenger", "Nx.Connector", "ChannelKind.ZaloPersonal", "ChannelKind.FacebookPage", "Nx.Infrastructure", "Nx.Host", "Npgsql" })
            {
                Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{Path.GetFileName(file)}: runtime sources must not contain '{forbidden}'.");
            }
        }
    }

    [Theory]
    [InlineData("satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj")]
    [InlineData("satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj")]
    public void Connectors_ReferenceNoOtherConnectorAndNoHost(string project)
    {
        ArgumentNullException.ThrowIfNull(project);
        string self = Path.GetFileNameWithoutExtension(project);
        XDocument doc = XDocument.Load(Path.Combine(RepositoryLayout.Root, project.Replace('/', Path.DirectorySeparatorChar)));

        foreach (string include in doc.Descendants("ProjectReference").Select(static e => (string?)e.Attribute("Include") ?? string.Empty))
        {
            string name = Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
            Assert.False(name.StartsWith("Nx.Connector.", StringComparison.Ordinal) && !string.Equals(name, self, StringComparison.Ordinal), $"{self} must not reference the connector {name}.");
            foreach (string forbidden in new[] { "Nx.Host", "Nx.Application", "Nx.Handlers", "Nx.Sidecar" })
            {
                Assert.NotEqual(forbidden, name);
            }
        }
    }

    [Fact]
    public void MessengerSupervisor_UsesTheSharedRunLoop()
    {
        string text = ReadRepositoryFile("satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs");

        Assert.Contains("ConnectorRunLoop", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PeriodicSweep.RunAsync", text, StringComparison.Ordinal);
        Assert.DoesNotContain("WaitAsync(s_shutdownBudget", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ZaloSupervisor_UsesTheSharedRunLoop_AndStopsRuntimesAfterIt()
    {
        string text = ReadRepositoryFile("satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs");

        Assert.Contains("ConnectorRunLoop", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "PeriodicSweep.RunAsync", "_listener.RunAsync(", "WaitAsync(s_shutdownBudget" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }

        int run = text.IndexOf("public async Task RunAsync", StringComparison.Ordinal);
        Assert.True(run >= 0, "ZaloConnectorSupervisor.RunAsync not found.");
        string body = text[run..];
        int loop = body.IndexOf("ConnectorRunLoop", StringComparison.Ordinal);
        int stop = body.IndexOf("StopAllAsync(", StringComparison.Ordinal);
        Assert.True(loop >= 0 && stop > loop, "RunAsync must stop every runtime after the shared run loop.");
    }

    private static string ReadRepositoryFile(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}
