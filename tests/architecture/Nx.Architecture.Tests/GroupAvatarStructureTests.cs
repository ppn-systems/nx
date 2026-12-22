// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the Zalo group avatar (prompt 346): one identity-key helper, no extra provider call, shared re-host pipeline.</summary>
public sealed partial class GroupAvatarStructureTests
{
    private const string GroupKeyHelper = "server/Nx.Domain/Omnichannel/GroupIdentityKey.cs";

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static string[] SourceFiles(string folder)
        => [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

    [Fact]
    public void GroupIdentityPrefix_LivesOnlyInTheDomainHelper()
    {
        string helper = Path.GetFullPath(Path.Combine(RepositoryLayout.Root, GroupKeyHelper));
        string[] offenders = [.. SourceFiles("server").Concat(SourceFiles("satellites"))
            .Where(f => !string.Equals(Path.GetFullPath(f), helper, StringComparison.Ordinal))
            .Where(static f => File.ReadAllText(f).Contains("\"group:\"", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(RepositoryLayout.Root, f))];

        Assert.Empty(offenders);
        Assert.Contains("GroupIdentityKey.For(", Read("server/Nx.Host/Omnichannel/InboundMessageMapper.cs"), StringComparison.Ordinal);
        Assert.Contains("GroupIdentityKey.For(", Read("satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void GroupAvatar_UsesTheCachedDirectory_NeverItsOwnProviderCall()
    {
        Assert.DoesNotContain("GetAllGroupsAsync", Read("satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("GetAllGroupsAsync", Read("satellites/Nx.Connector.Zalo/Inbound/ZaloInboundMapper.cs"), StringComparison.Ordinal);

        string factory = Read("satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs");
        Assert.Equal(1, InterfaceDeclaration().Count(factory));
    }

    [Fact]
    public void GroupAvatar_ReusesTheContactAvatarPipeline()
    {
        string refresher = Read("satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs");
        Assert.Contains("RehostAvatarAsync", refresher, StringComparison.Ordinal);
        Assert.Contains("SetContactAvatarAsync", refresher, StringComparison.Ordinal);
        Assert.Equal(1, RehostDeclaration().Count(Read("satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs")));

        Assert.DoesNotContain("avatar_url", string.Concat(SourceFiles("satellites/Nx.Connector.Zalo").Select(File.ReadAllText)), StringComparison.Ordinal);
        Assert.DoesNotContain("AvatarUrl", Read("server/Nx.Infrastructure/Omnichannel/InboundEventPayload.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("AvatarUrl", string.Concat(SourceFiles("contracts").Select(File.ReadAllText)), StringComparison.Ordinal);
    }

    [Fact]
    public void ZaloGroupMeta_CarriesAvatarUrl_AsARequiredPositionalMember()
    {
        Match declaration = MetaDeclaration().Match(Read("satellites/Nx.Connector.Zalo/Inbound/ZaloGroupDirectory.cs"));

        Assert.True(declaration.Success);
        Assert.Contains("string? AvatarUrl", declaration.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("=", declaration.Groups[1].Value, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"GetAllGroupsAsync\(ZaloSession session, CancellationToken ct\);")]
    private static partial Regex InterfaceDeclaration();

    [GeneratedRegex(@"Task<RehostedMedia\?> RehostAvatarAsync\(")]
    private static partial Regex RehostDeclaration();

    [GeneratedRegex(@"record ZaloGroupMeta\(([^)]*)\)")]
    private static partial Regex MetaDeclaration();
}
