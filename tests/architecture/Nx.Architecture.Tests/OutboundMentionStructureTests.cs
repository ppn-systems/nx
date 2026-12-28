// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps platform mention types inside their connector.</summary>
public sealed partial class OutboundMentionStructureTests
{
    [GeneratedRegex(@"ZaloMention|MentionAllUid|mentionInfo", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PlatformMentionToken();

    [Fact]
    public void NoPlatformMentionTypeIsNamedInServerContractsClientOrUi()
    {
        List<string> offenders = [];
        foreach (string top in new[] { "contracts", "server", "socket", "ui", "app", "installer", "wasm" })
        {
            string directory = Path.Combine(RepositoryLayout.Root, top);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }

                if (PlatformMentionToken().IsMatch(File.ReadAllText(file)))
                {
                    offenders.Add(Path.GetRelativePath(RepositoryLayout.Root, file));
                }
            }
        }

        Assert.True(offenders.Count == 0, "Platform mention types named outside the connector: " + string.Join(", ", offenders));
    }
}
