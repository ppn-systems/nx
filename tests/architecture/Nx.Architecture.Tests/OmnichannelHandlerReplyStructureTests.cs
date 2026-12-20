// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the reply-bearing omnichannel handlers on <c>PacketReplies.ExecuteAuthenticatedReplyAsync</c> so the
/// "authenticated or Unauthorized" rule lives in one place.
/// </summary>
public sealed class OmnichannelHandlerReplyStructureTests
{
    private static readonly string[] s_replyHandlerFiles =
    [
        "OmnichannelFriendRequestHandlers.cs",
        "OmnichannelHandlers.cs",
        "OmnichannelInboxHandlers.cs",
        "OmnichannelQuickReplyHandlers.cs",
        "OmnichannelRoutingHandlers.cs",
        "OmnichannelTagHandlers.cs",
    ];

    private static string HandlersFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Omnichannel");

    private static string[] SourceFiles => Directory.GetFiles(HandlersFolder, "*.cs");

    [Fact]
    public void OmnichannelHandlers_DoNotCallTryBuildRequestContextDirectly()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => File.ReadAllText(f).Contains("TryBuildRequestContext", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f) + ": calls TryBuildRequestContext directly; use PacketReplies helpers.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void OmnichannelHandlers_DoNotHandBuildUnauthorizedReplies()
    {
        List<string> violations = [];
        foreach (string file in SourceFiles)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("PacketReplies.ReplyAsync<", StringComparison.Ordinal)
                    || lines[i].Contains(" ReplyAsync<", StringComparison.Ordinal))
                {
                    violations.Add(Path.GetFileName(file) + ":" + (i + 1) + ": direct ReplyAsync call; use ExecuteAuthenticatedReplyAsync.");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void PacketReplies_ExposesTheAuthenticatedReplyHelper()
    {
        string helper = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Internal", "PacketReplies.cs"));
        Assert.Contains("ExecuteAuthenticatedMutationAsync", helper, StringComparison.Ordinal);
        Assert.Contains("ExecuteAuthenticatedReplyAsync", helper, StringComparison.Ordinal);

        List<string> missing = [.. s_replyHandlerFiles.Where(name =>
            !File.ReadAllText(Path.Combine(HandlersFolder, name)).Contains("ExecuteAuthenticatedReplyAsync", StringComparison.Ordinal))];

        Assert.True(missing.Count == 0, "Not using ExecuteAuthenticatedReplyAsync: " + string.Join(", ", missing));
    }

    [Fact]
    public void OmnichannelHandlers_AppendReplyFillIsShared()
    {
        string source = File.ReadAllText(Path.Combine(HandlersFolder, "OmnichannelHandlers.cs"));
        int count = source.Split("reply.CreatedAtUnixMs =", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, count);
    }
}
