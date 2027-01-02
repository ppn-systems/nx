// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Polls of a Zalo group are read, voted, ended, extended and shared only when an agent asks.</summary>
public sealed partial class ZaloPollStructureTests
{
    private static readonly string[] s_allowedSeamPrefix = ["Api/"];
    private static readonly string[] s_allowedHandlers =
    [
        "Commands/ZaloPollActionCommandHandler.cs",
        "Commands/ZaloPollReadCommandHandler.cs",
        "Commands/Tools/ZaloConversationToolsCommandHandler.cs",
    ];

    [Fact]
    public void OnlyThePollHandlers_CallThePollMembersOfTheSession()
    {
        string connector = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        string[] callers =
        [
            .. RepositoryLayout.SourceFiles(connector)
                .Where(static path => PollCall().IsMatch(File.ReadAllText(path)))
                .Select(path => Path.GetRelativePath(connector, path).Replace('\\', '/'))
                .Where(static path => !s_allowedSeamPrefix.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];

        Assert.All(callers, static caller => Assert.Contains(caller, s_allowedHandlers));
    }

    [GeneratedRegex(@"\.(GetPollDetailAsync|VotePollAsync|LockPollAsync|CreatePollAsync|AddPollOptionsAsync|SharePollAsync)\s*\(")]
    private static partial Regex PollCall();
}
