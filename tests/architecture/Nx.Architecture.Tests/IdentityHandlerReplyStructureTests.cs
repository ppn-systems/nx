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
/// Keeps the identity (except sign-in), storage and push handlers on <c>PacketReplies.ExecuteAuthenticated*Async</c> so the
/// "authenticated or Unauthorized" rule lives in one place.
/// </summary>
public sealed partial class IdentityHandlerReplyStructureTests
{
    [GeneratedRegex(@"private static ValueTask Send\w*(Error|Reply|Failure|Result)\w*Async", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateSendHelper();

    // Matches PacketReplies.ReplyAsync< / sender.ReplyAsync< but not ExecuteAuthenticatedReplyAsync<, which is the sanctioned helper.
    [GeneratedRegex(@"(?<![A-Za-z])ReplyAsync<", RegexOptions.CultureInvariant)]
    private static partial Regex HandBuiltReply();

    private static string HandlersRoot
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers");

    private static string[] SourceFiles
        => [
            .. Directory.GetFiles(Path.Combine(HandlersRoot, "Identity"), "*.cs")
                .Where(f => !string.Equals(Path.GetFileName(f), "IdentityHandlers.cs", StringComparison.Ordinal)),
            .. Directory.GetFiles(Path.Combine(HandlersRoot, "Push"), "*.cs"),
            .. Directory.GetFiles(Path.Combine(HandlersRoot, "Storage"), "*.cs"),
        ];

    [Fact]
    public void IdentityStoragePushHandlers_DoNotCallTryBuildRequestContextDirectly()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => File.ReadAllText(f).Contains("TryBuildRequestContext", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f) + ": calls TryBuildRequestContext directly; use PacketReplies helpers.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void IdentityStoragePushHandlers_DoNotHandBuildReplies()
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
    public void IdentityStoragePushHandlers_HaveNoPrivateSendReplyHelpers()
    {
        List<string> violations = [.. SourceFiles
            .Where(f => PrivateSendHelper().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetFileName(f) + ": declares a private Send*Async reply helper.")];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void IdentityHandlers_OnlyRoomBinderBuildsRequestContext()
    {
        string source = File.ReadAllText(Path.Combine(HandlersRoot, "Identity", "IdentityHandlers.cs"));

        int count = 0;
        int index = 0;
        while ((index = source.IndexOf("TryBuildRequestContext", index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += "TryBuildRequestContext".Length;
        }

        Assert.Equal(1, count);
    }
}
