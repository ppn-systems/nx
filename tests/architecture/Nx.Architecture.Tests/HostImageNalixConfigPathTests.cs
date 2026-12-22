// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that every compose service running the host image gives Nalix bootstrap a writable config directory.</summary>
public sealed partial class HostImageNalixConfigPathTests
{
    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();

    [GeneratedRegex(@"^  [A-Za-z0-9_-]+:\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ServiceStartLine();

    [GeneratedRegex(@"^\s+NALIX_CONFIG_PATH:\s*(\S+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ConfigPathLine();

    [Fact]
    public void EveryServiceRunningTheHostImage_SetsAWritableNalixConfigPath()
    {
        string compose = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "deploy/docker-compose.yml"))
            .Replace("\r", string.Empty, StringComparison.Ordinal);
        int servicesStart = compose.IndexOf("\nservices:\n", StringComparison.Ordinal);
        Assert.True(servicesStart >= 0, "services section not found");

        MatchCollection starts = ServiceStartLine().Matches(compose[servicesStart..]);
        List<string> hostServices = [];
        foreach (Match start in starts)
        {
            int begin = servicesStart + start.Index;
            Match next = NextServiceLine().Match(compose, begin + start.Length);
            string block = next.Success ? compose[begin..next.Index] : compose[begin..];
            if (!block.Contains("image: ghcr.io/ppn-systems/nx-host:", StringComparison.Ordinal))
            {
                continue;
            }

            string name = start.Value.Trim().TrimEnd(':');
            hostServices.Add(name);
            Match path = ConfigPathLine().Match(block);
            Assert.True(path.Success, name + " runs the host image but sets no NALIX_CONFIG_PATH");
            Assert.StartsWith("/tmp/", path.Groups[1].Value, StringComparison.Ordinal);
        }

        Assert.True(hostServices.Count >= 2, "expected at least migrate-init and host to run the host image");
    }
}
