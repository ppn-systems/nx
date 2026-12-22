// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that identity services never await push invalidation inside a loop.</summary>
public sealed partial class MemberSessionPushInvalidationStructureTests
{
    private static readonly string s_identityDirectory = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Identity");

    [GeneratedRegex(@"\b(for|foreach|while)\s*\(")]
    private static partial Regex LoopHeader();

    [GeneratedRegex(@"//[^\r\n]*")]
    private static partial Regex LineComment();

    [Fact]
    public void IdentityServices_NeverAwaitPushInvalidationInsideALoop()
    {
        foreach (string path in Directory.GetFiles(s_identityDirectory, "*.cs", SearchOption.AllDirectories))
        {
            // MemberAccountService keeps its documented single-session loop (it must preserve the caller's current
            // session) until a batched registry method exists.
            if (Path.GetFileName(path) == "MemberAccountService.cs")
            {
                continue;
            }

            Assert.True(CountInvalidationsInsideLoops(File.ReadAllText(path)) == 0, path + " awaits push invalidation inside a loop.");
        }
    }

    [Fact]
    public void LoopScanner_FlagsAnInvalidationInsideALoop()
    {
        const string inLoop = "void M() { for (int i = 0; i < n; i++) { await _pushDevices.InvalidateDevicesForSessionAsync(o, s[i], ct); } }";
        const string beforeLoop = "void M() { await _pushDevices.InvalidateDevicesForMemberAsync(o, m, ct); for (int i = 0; i < n; i++) { await d.DisconnectAsync(i); } }";

        Assert.Equal(1, CountInvalidationsInsideLoops(inLoop));
        Assert.Equal(0, CountInvalidationsInsideLoops(beforeLoop));
    }

    private static int CountInvalidationsInsideLoops(string source)
    {
        string stripped = LineComment().Replace(source, string.Empty);
        int hits = 0;
        foreach (Match loop in LoopHeader().Matches(stripped))
        {
            int open = stripped.IndexOf('{', loop.Index + loop.Length);
            if (open < 0)
            {
                continue;
            }

            int depth = 0;
            int end = open;
            for (; end < stripped.Length; end++)
            {
                if (stripped[end] == '{')
                {
                    depth++;
                }
                else if (stripped[end] == '}' && --depth == 0)
                {
                    break;
                }
            }

            string body = stripped[open..end];
            if (body.Contains("InvalidateDevicesFor", StringComparison.Ordinal))
            {
                hits++;
            }
        }

        return hits;
    }
}
