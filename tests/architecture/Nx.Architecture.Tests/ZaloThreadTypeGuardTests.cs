// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the Zalo direct-thread type behind one mapper so later group support has one place to change.</summary>
public sealed partial class ZaloThreadTypeGuardTests
{
    private const string Mapper = "satellites/Nx.Connector.Zalo/Internal/ZaloThreadTypes.cs";

    [Fact]
    public void ZaloThreadTypeUser_IsNamedOnlyInTheMapper()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(files);

        string[] offenders = [.. files
            .Select(ChannelKindUsageScanner.Relative)
            .Where(static r => !string.Equals(r, Mapper, StringComparison.Ordinal))
            .Where(static r => Names(File.ReadAllText(Path.Combine(RepositoryLayout.Root, r))))];

        Assert.True(offenders.Length == 0, "Files naming ZaloThreadType.User outside the mapper: " + string.Join(", ", offenders));
        Assert.True(Names(File.ReadAllText(Path.Combine(RepositoryLayout.Root, Mapper))), Mapper + " no longer names ZaloThreadType.User; the guard is vacuous.");
    }

    [Fact]
    public void Detector_FlagsKnownBadStrings()
    {
        Assert.True(Names("Foo(session, id, ZaloThreadType.User, text)"));
        Assert.True(Names("x ? ZaloThreadType.Group : ZaloThreadType.User"));
        Assert.False(Names("ZaloThreadTypes.Direct"));
        Assert.False(Names("ZaloThreadType.Group"));
    }

    [Fact]
    public void ZaloClientFactory_UsesTheMapper()
    {
        string factory = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Runtime", "ZaloClientFactory.cs"));
        string mapper = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Inbound", "ZaloInboundMapper.cs"));

        Assert.Contains("ZaloThreadTypes.Direct", factory, StringComparison.Ordinal);
        Assert.Contains("ZaloThreadTypes.ForConversation(", mapper, StringComparison.Ordinal);
    }

    private static bool Names(string text) => ThreadTypeUser().IsMatch(text);

    [GeneratedRegex(@"\bZaloThreadType\.User\b")]
    private static partial Regex ThreadTypeUser();
}
