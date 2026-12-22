// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the Zalo outbound mention send (prompt 338): one mapper, one Zalo.Net call site, no mention data in logs.</summary>
public sealed class ZaloMentionSendStructureTests
{
    private const string Factory = "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs";
    private const string Map = "satellites/Nx.Connector.Zalo/Outbound/ZaloMentionMap.cs";
    private const string Sender = "satellites/Nx.Connector.Zalo/Outbound/ZaloMessageSender.cs";

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static string[] SatelliteSources()
        => [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(RepositoryLayout.Root, f).Replace('\\', '/'))];

    [Fact]
    public void OnlyZaloMentionMapNamesZaloMention()
    {
        string[] naming = [.. SatelliteSources().Where(f => Regex.IsMatch(Read(f), @"\bZaloMention\b", RegexOptions.None, TimeSpan.FromSeconds(2))).Order(StringComparer.Ordinal)];

        Assert.Equal(new[] { Map, Factory }.Order(StringComparer.Ordinal), naming);
    }

    [Fact]
    public void OnlyTheSessionApiCallsTheMentionCapableZaloNetSend()
    {
        string[] callers = [.. SatelliteSources().Where(f => Read(f).Contains("MessageApis.SendTextAsync", StringComparison.Ordinal))];

        Assert.Equal([Factory], callers);
    }

    [Fact]
    public void MentionSenderNeverLogsMentionData()
    {
        foreach (string file in new[] { Sender, Map })
        {
            foreach (string line in Read(file).Split('\n').Where(l => Regex.IsMatch(l, @"\b_?[lL]ogger\.", RegexOptions.None, TimeSpan.FromSeconds(2))))
            {
                Assert.False(Regex.IsMatch(line, "mention|Offset|ProviderUserId", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)), file + ": " + line.Trim());
            }
        }

        string logging = Read("satellites/Nx.Connector.Zalo/Internal/Logging.cs");
        Assert.DoesNotMatch(new Regex("mention|Offset|ProviderUserId", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)), logging);
    }
}
