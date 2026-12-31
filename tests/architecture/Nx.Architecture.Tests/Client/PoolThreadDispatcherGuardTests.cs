// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// Client code that goes to the thread pool takes the UI dispatcher first. Read on a pool thread,
/// <c>Dispatcher.UIThread</c> can make a dispatcher that thread then owns; in the headless tests the next one cannot start.
/// </summary>
public sealed partial class PoolThreadDispatcherGuardTests
{
    [Fact]
    public void AUiFileThatUsesThePool_NeverCallsThroughTheStaticDispatcher()
    {
        string[] offenders = [.. Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "ui"), "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path) is { } text && PoolUse().IsMatch(text) && StaticCall().IsMatch(text))
            .Select(RepositoryLayout.Relative)];

        Assert.True(
            offenders.Length == 0,
            "Take the dispatcher into a local on the UI thread, before the first await, and post to that: "
            + string.Join(", ", offenders));
    }

    [GeneratedRegex(@"ConfigureAwait\(false\)|Task\.Run\b", RegexOptions.CultureInvariant)]
    private static partial Regex PoolUse();

    // A call on the static getter; "Dispatcher ui = Dispatcher.UIThread;" before the first await is the remedy.
    [GeneratedRegex(@"\bDispatcher\.UIThread\s*\.", RegexOptions.CultureInvariant)]
    private static partial Regex StaticCall();
}
