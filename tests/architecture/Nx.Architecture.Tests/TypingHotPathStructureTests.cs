// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the receipts setting is read only through the shared cache, which is created once and wired into messaging.</summary>
public sealed class TypingHotPathStructureTests
{
    private static string ServerSource(params string[] segments)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, "server", .. segments]));

    [Fact]
    public void ChatReceiptsSetting_IsReadDirectlyOnlyByTheCacheTheSettingsServiceAndTheTwoFallbacks()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        string[] allowed =
        [
            Path.Combine("Chat", "ChatReceiptsSettingCache.cs"),
            Path.Combine("Chat", "RoomPresenceService.cs"),
            Path.Combine("Chat", "RoomMessagingService.cs"),
            Path.Combine("Identity", "OrganizationSettingsService.cs"),
        ];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string[] parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj"))
            {
                continue;
            }

            string relative = Path.GetRelativePath(root, file);
            if (allowed.Contains(relative, StringComparer.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("GetOrganizationAsync(", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ChatComposition_PassesTheReceiptsCacheToMessaging()
    {
        string source = ServerSource("Nx.Host", "Composition", "ChatComposition.cs");
        string line = Assert.Single(
            source.Split('\n'),
            static l => l.TrimStart().StartsWith("RoomMessagingService messaging = new(", StringComparison.Ordinal));
        Assert.Contains("receiptsCache", line, StringComparison.Ordinal);
    }

    [Fact]
    public void ReceiptsCache_IsCreatedOnlyInPostgresHost()
    {
        // IDE0090 requires the target-typed form for a typed local, so both spellings count as a creation.
        const string needle = "new ChatReceiptsSettingCache(";
        const string targetTyped = "ChatReceiptsSettingCache receiptsCache = new(";
        string host = ServerSource("Nx.Host", "Composition", "PostgresHost.cs");
        Assert.Equal(1, Count(host, needle) + Count(host, targetTyped));

        string serverRoot = Path.Combine(RepositoryLayout.Root, "server");
        string hostPath = Path.Combine(serverRoot, "Nx.Host", "Composition", "PostgresHost.cs");
        foreach (string file in Directory.EnumerateFiles(serverRoot, "*.cs", SearchOption.AllDirectories))
        {
            string[] parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj") || string.Equals(file, hostPath, StringComparison.Ordinal))
            {
                continue;
            }

            string source = File.ReadAllText(file);
            Assert.DoesNotContain(needle, source, StringComparison.Ordinal);
            Assert.DoesNotContain(targetTyped, source, StringComparison.Ordinal);
        }
    }

    private static int Count(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
