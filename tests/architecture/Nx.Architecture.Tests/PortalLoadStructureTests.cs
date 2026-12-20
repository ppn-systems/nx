// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the portal's latest-wins list-load skeleton in one place: screens run loads through
/// <c>LoadSequence.RunAsync</c> instead of taking tickets and mapping transport failures by hand.
/// </summary>
public sealed class PortalLoadStructureTests
{
    private const string DeclaresLoadSequence = "LoadSequence _loads = new()";
    private const string TransportCatch = "catch (Exception ex) when (ScreenErrors.IsTransport(ex))";

    private static string Screens => Path.Combine(RepositoryLayout.Root, "wasm", "Nx.Web.ViewModels", "Screens");

    private static IEnumerable<(string Name, string Text)> ScreenFiles() =>
        Directory.EnumerateFiles(Screens, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(static p => (Path.GetFileName(p), File.ReadAllText(p)));

    [Fact]
    public void LoadSequenceCalls_AreOnlyInsideTheHelper()
    {
        foreach ((string name, string text) in ScreenFiles())
        {
            if (name == "LoadSequence.cs")
            {
                Assert.Contains("RunAsync", text, StringComparison.Ordinal);
                continue;
            }

            Assert.False(text.Contains(".Begin()", StringComparison.Ordinal), $"{name} must run loads through LoadSequence.RunAsync.");
        }
    }

    [Fact]
    public void ScreensWithALoadSequence_RunLoadsThroughTheHelper()
    {
        foreach ((string name, string text) in ScreenFiles().Where(static f => f.Text.Contains(DeclaresLoadSequence, StringComparison.Ordinal)))
        {
            Assert.Contains("_loads.RunAsync(", text, StringComparison.Ordinal);
            Assert.False(
                text.Contains(TransportCatch, StringComparison.Ordinal) && text.Contains("_loads.IsCurrent", StringComparison.Ordinal)
                    && HasCatchGuardedByIsCurrent(text),
                $"{name} must not hand-write the transport catch/finally skeleton.");
        }
    }

    [Fact]
    public void SessionsScreen_UsesTheLoadSequence()
    {
        string text = File.ReadAllText(Path.Combine(Screens, "SessionsScreen.cs"));

        Assert.Contains(DeclaresLoadSequence, text, StringComparison.Ordinal);
        Assert.Contains("_loads.RunAsync(", text, StringComparison.Ordinal);
    }

    private static bool HasCatchGuardedByIsCurrent(string text)
    {
        int at = 0;
        while ((at = text.IndexOf(TransportCatch, at, StringComparison.Ordinal)) >= 0)
        {
            int end = Math.Min(text.Length, at + TransportCatch.Length + 120);
            if (text.AsSpan(at, end - at).Contains("_loads.IsCurrent", StringComparison.Ordinal))
            {
                return true;
            }

            at += TransportCatch.Length;
        }

        return false;
    }
}
