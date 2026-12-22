// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the Zalo thread-type members behind one mapper so group support has one place to change.</summary>
public sealed partial class ZaloThreadTypeGuardTests
{
    private const string Mapper = "satellites/Nx.Connector.Zalo/Internal/ZaloThreadTypes.cs";

    [Fact]
    public void ZaloThreadTypeMembers_AreNamedOnlyInTheMapper()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(files);

        string[] offenders = [.. files
            .Select(ChannelKindUsageScanner.Relative)
            .Where(static r => !string.Equals(r, Mapper, StringComparison.Ordinal))
            .Where(static r => Names(File.ReadAllText(Path.Combine(RepositoryLayout.Root, r))))];

        Assert.True(offenders.Length == 0, "Files naming ZaloThreadType.User or .Group outside the mapper: " + string.Join(", ", offenders));
        Assert.True(Names(File.ReadAllText(Path.Combine(RepositoryLayout.Root, Mapper))), Mapper + " no longer names ZaloThreadType members; the guard is vacuous.");
        string mapperText = File.ReadAllText(Path.Combine(RepositoryLayout.Root, Mapper));
        Assert.Contains("ZaloThreadType.User", mapperText, StringComparison.Ordinal);
        Assert.Contains("ZaloThreadType.Group", mapperText, StringComparison.Ordinal);
    }

    [Fact]
    public void Detector_FlagsKnownBadStrings()
    {
        Assert.True(Names("Foo(session, id, ZaloThreadType.User, text)"));
        Assert.True(Names("x ? ZaloThreadType.Group : ZaloThreadType.User"));
        Assert.False(Names("ZaloThreadTypes.Direct"));
        Assert.True(Names("ZaloThreadType.Group"));
        Assert.False(Names("ZaloThreadTypes.Direct"));
        Assert.False(Names("ZaloThreadTypes.IsGroup(x)"));
    }

    [Fact]
    public void ThreadType_ComesFromTheMapper()
    {
        string factory = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Runtime", "ZaloClientFactory.cs"));
        string threadHandler = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Commands", "ZaloThreadCommandHandler.cs"));
        string mapper = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Inbound", "ZaloInboundMapper.cs"));

        Assert.DoesNotContain("ZaloThreadTypes.Direct", factory, StringComparison.Ordinal);
        Assert.Contains("ZaloThreadTypes.ForKind(", threadHandler, StringComparison.Ordinal);
        Assert.Contains("ZaloThreadTypes.ForConversation(", mapper, StringComparison.Ordinal);
    }

    private static bool Names(string text) => ThreadTypeMember().IsMatch(text);

    [GeneratedRegex(@"\bZaloThreadType\.(User|Group)\b")]
    private static partial Regex ThreadTypeMember();
}
