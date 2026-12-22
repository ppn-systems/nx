// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the reply-bearing chat handlers on <c>PacketReplies.ExecuteAuthenticatedReplyAsync</c> so the
/// "authenticated or Unauthorized" rule lives in one place.
/// </summary>
public sealed partial class ChatHandlerReplyStructureTests
{
    private static readonly string[] s_replyHandlerFiles =
    [
        "ChatBoardHandlers.cs",
        "ChatContactHandlers.cs",
        "ChatHandlers.cs",
        "ChatLabelHandlers.cs",
        "ChatModerationHandlers.cs",
        "ChatOverseeHandlers.cs",
        "ChatPreferenceHandlers.cs",
        "ChatPresenceHandlers.cs",
        "ChatRoomHandlers.cs",
    ];

    [GeneratedRegex(@"private static ValueTask Send\w*(Error|Reply|Failure|Result)\w*Async", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateSendHelper();

    // Matches PacketReplies.ReplyAsync< / sender.ReplyAsync< but not ExecuteAuthenticatedReplyAsync<, which is the sanctioned helper.
    [GeneratedRegex(@"(?<![A-Za-z])ReplyAsync<", RegexOptions.CultureInvariant)]
    private static partial Regex HandBuiltReply();

    private static string HandlersFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Chat");

    private static string[] SourceFiles => Directory.GetFiles(HandlersFolder, "*.cs");

    [Fact]
    public void ChatHandlers_DoNotCallTryBuildRequestContextDirectly()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => File.ReadAllText(f).Contains("TryBuildRequestContext", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f) + ": calls TryBuildRequestContext directly; use PacketReplies helpers.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChatHandlers_DoNotHandBuildReplies()
    {
        List<string> violations = [];
        foreach (string file in SourceFiles)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (HandBuiltReply().IsMatch(lines[i])
                    || lines[i].Contains("PacketFactory<", StringComparison.Ordinal))
                {
                    violations.Add(Path.GetFileName(file) + ":" + (i + 1) + ": hand-built reply; use PacketReplies helpers.");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChatHandlers_HaveNoPrivateSendReplyHelpers()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => PrivateSendHelper().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetFileName(f) + ": declares a private Send*Async reply helper.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChatHandlers_DelegateEveryHandlerToPacketReplies()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => File.ReadAllText(f).Contains("async ValueTask Handle", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f) + ": has an async Handle method; delegate to PacketReplies.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChatHandlers_UseTheAuthenticatedReplyHelper()
    {
        List<string> violations = [.. s_replyHandlerFiles
            .Where(name => !File.ReadAllText(Path.Combine(HandlersFolder, name)).Contains("ExecuteAuthenticatedReplyAsync", StringComparison.Ordinal))
            .Select(name => name + ": does not use ExecuteAuthenticatedReplyAsync.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }
}
