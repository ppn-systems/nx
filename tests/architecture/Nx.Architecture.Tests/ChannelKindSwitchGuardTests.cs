// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps platform differences in the capability table: Domain and Application never branch on <see cref="ChannelKind"/>.</summary>
public sealed class ChannelKindSwitchGuardTests
{
    // Provider-specific services allowed to compare kinds, each with the reason.
    private static readonly string[] s_allowList =
    [
        // The Facebook Page onboarding service is provider-specific by design.
        "server/Nx.Application/Omnichannel/Accounts/FacebookPageAccountService.cs",
    ];

    [Fact]
    public void DomainAndApplication_DoNotBranchOnChannelKind_OutsideTheAllowList()
    {
        string[] offenders = [.. ScanFiles("server/Nx.Domain", "server/Nx.Application")
            .Where(static f => !s_allowList.Contains(Relative(f), StringComparer.Ordinal))
            .Where(static f => HasBranch(File.ReadAllText(f)))
            .Select(Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyTheCapabilityTable_NamesKindsAsLookupKeys_InContracts()
    {
        string[] offenders = [.. ScanFiles("contracts/Nx.Contracts.Omnichannel")
            .Where(static f => File.ReadAllText(f).Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                || File.ReadAllText(f).Contains("ChannelKind.FacebookPage", StringComparison.Ordinal))
            .Select(Relative)
            .Where(static r => !r.EndsWith("Capabilities/ChannelCapabilitiesTable.cs", StringComparison.Ordinal)
                && !r.EndsWith("Accounts/ChannelKind.cs", StringComparison.Ordinal))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void CapabilityPolicies_AreFreeOfAsyncAndIo()
    {
        string[] files =
        [
            Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "OutboundRecallPolicy.cs"),
            Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "OutboundContentPolicy.cs"),
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "contracts", "Nx.Contracts.Omnichannel", "Capabilities"), "*.cs"),
        ];

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string forbidden in new[] { "Task", "async ", "await ", "System.IO", "ILogger", "TimeProvider" })
            {
                Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void AddingAPlatform_NeedsOnlyATableRow()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            // Equality is by kind alone, so a missing row is detected by the empty Unsupported shape instead.
            ChannelCapabilities row = ChannelCapabilitiesTable.For(kind);
            bool isEmpty = row.Recall is null && row.MaxTextChars is null && row.Attachments.Count == 0 && row.Linking == AccountLinking.None;
            Assert.False(isEmpty, $"{kind} has no capability table row.");
        }
    }

    [Fact]
    public void HostAndHandlers_DoNotBranchOnChannelKind()
    {
        string[] offenders = [.. ScanFiles("server/Nx.Host", "server/Nx.Handlers")
            .Where(static f => HasBranch(File.ReadAllText(f)))
            .Select(Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void HostNamesPlatformKinds_OnlyInThePerPlatformHandlerClasses()
    {
        string[] actual = [.. ScanFiles("server/Nx.Host")
            .Where(static f => File.ReadAllText(f).Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                || File.ReadAllText(f).Contains("ChannelKind.FacebookPage", StringComparison.Ordinal))
            .Select(Relative)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "server/Nx.Host/Omnichannel/MessengerInboundHandler.cs",
                "server/Nx.Host/Omnichannel/ZaloInboundHandler.cs",
            ],
            actual);
    }

    [Fact]
    public void InboundEventProcessorAndRelay_NamePlatformsNowhere()
    {
        foreach (string name in new[] { "InboundEventProcessor.cs", "OmnichannelEventRelay.cs" })
        {
            string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Host", "Omnichannel", name));
            foreach (string word in new[] { "ZaloInboundHandler", "MessengerInboundHandler", "ChannelKind.ZaloPersonal", "ChannelKind.FacebookPage" })
            {
                Assert.DoesNotContain(word, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ConnectorCommandKind_KeepsNumbers_AndHasNoPlatformNames()
    {
        Assert.Equal(1, (short)ConnectorCommandKind.BeginLogin);
        Assert.Equal(2, (short)ConnectorCommandKind.CancelLogin);
        Assert.Equal(3, (short)ConnectorCommandKind.DisconnectAccount);
        Assert.Equal(4, (short)ConnectorCommandKind.ReconnectAccount);
        Assert.Equal(11, (short)ConnectorCommandKind.Seen);
        Assert.Equal(12, (short)ConnectorCommandKind.Recall);
        foreach (string name in Enum.GetNames<ConnectorCommandKind>())
        {
            foreach (string platform in new[] { "Qr", "Zalo", "Facebook", "Messenger" })
            {
                Assert.DoesNotContain(platform, name, StringComparison.Ordinal);
            }
        }
    }

    // A use of a ChannelKind member is a branch when a comparison, pattern, case label or switch arm touches it. Plain
    // assignments and property defaults are not branches.
    private static bool HasBranch(string text)
    {
        const string Marker = "ChannelKind.";
        int index = text.IndexOf(Marker, StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = index + Marker.Length;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            {
                end++;
            }

            string before = text[..index].TrimEnd();
            string after = text[end..].TrimStart();
            bool isBranch = before.EndsWith("==", StringComparison.Ordinal)
                || before.EndsWith("!=", StringComparison.Ordinal)
                || before.EndsWith(" is", StringComparison.Ordinal)
                || before.EndsWith(" not", StringComparison.Ordinal)
                || before.EndsWith("case", StringComparison.Ordinal)
                || after.StartsWith("==", StringComparison.Ordinal)
                || after.StartsWith("!=", StringComparison.Ordinal)
                || after.StartsWith("=>", StringComparison.Ordinal);
            if (isBranch)
            {
                return true;
            }

            index = text.IndexOf(Marker, end, StringComparison.Ordinal);
        }

        return false;
    }

    private static string Relative(string path) => Path.GetRelativePath(RepositoryLayout.Root, path).Replace('\\', '/');

    private static string[] ScanFiles(params string[] roots)
        => [.. roots
            .SelectMany(r => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, r), "*.cs", SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];
}
