// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps every <c>MutationResult</c> request in <c>SocketSession</c> behind the single <c>SendMutationAsync</c> helper
/// so timeout, retry and disposal handling live in one place.
/// </summary>
public sealed class SocketSessionRequestPlumbingStructureTests
{
    private const string HelperFile = "SocketSession.cs";

    private static string SessionFolder
        => Path.Combine(RepositoryLayout.Root, "client", "Nx.Socket", "Session");

    private static string[] SourceFiles => Directory.GetFiles(SessionFolder, "SocketSession*.cs");

    [Fact]
    public void SocketSessionPartials_DoNotHandInlineMutationRequests()
    {
        List<string> violations = [];
        foreach (string file in SourceFiles.Where(f => !string.Equals(Path.GetFileName(f), HelperFile, StringComparison.Ordinal)))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("RequestAsync<MutationResult>", StringComparison.Ordinal)
                    || lines[i].Contains("using MutationResult", StringComparison.Ordinal))
                {
                    violations.Add(Path.GetFileName(file) + ":" + (i + 1) + ": hand-inlined MutationResult request; use SendMutationAsync.");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void SocketSession_SingleMutationHelperOwnsTheMutationResultRequest()
    {
        string text = File.ReadAllText(Path.Combine(SessionFolder, HelperFile));

        Assert.Equal(1, CountOccurrences(text, "RequestAsync<MutationResult>"));
        Assert.Contains("SendMutationAsync<", text, StringComparison.Ordinal);
        Assert.Contains("int timeoutMs = DefaultRequestTimeoutMs", text, StringComparison.Ordinal);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
