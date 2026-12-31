// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Polls of a Zalo group are read, voted, ended and created only when an agent asks, one at a time.</summary>
public sealed partial class ZaloPollStructureTests
{
    private const string Seam = "Runtime/ZaloClientFactory.cs";

    [Fact]
    public void OnlyThePollHandlers_CallThePollMembersOfTheSession()
    {
        string connector = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        string[] callers =
        [
            .. Directory.EnumerateFiles(connector, "*.cs", SearchOption.AllDirectories)
                .Where(static path => PollCall().IsMatch(File.ReadAllText(path)))
                .Select(path => Path.GetRelativePath(connector, path).Replace('\\', '/'))
                .Where(static path => path != Seam)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["Commands/ZaloPollActionCommandHandler.cs", "Commands/ZaloPollCommandHandler.cs"], callers);
    }

    [Fact]
    public void ConnectorSources_NeverShareAPollOrReadTheBoardOfAGroup()
    {
        string connector = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        Assert.All(Directory.EnumerateFiles(connector, "*.cs", SearchOption.AllDirectories), static path =>
        {
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("SharePollAsync", text, StringComparison.Ordinal);
            Assert.DoesNotContain("GetGroupBoardListAsync", text, StringComparison.Ordinal);
        });
    }

    [GeneratedRegex(@"\.(GetPollDetailAsync|VotePollAsync|LockPollAsync|CreatePollAsync)\s*\(")]
    private static partial Regex PollCall();
}
