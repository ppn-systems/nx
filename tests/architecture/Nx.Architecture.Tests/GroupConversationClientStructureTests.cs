// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the group outbound rule data-driven, applied at every switch site and free of raw provider ids.</summary>
public sealed partial class GroupConversationClientStructureTests
{
    private static readonly (string Path, string Call)[] s_sites =
    [
        ("ui/Nx.UI.ViewModels/Timeline/MessageActionPolicy.cs", "GroupConversationPolicy.AllowsRecall("),
        ("app/Nx.Shell/Services/ChannelRecallSessionService.cs", "GroupConversationPolicy.AllowsRecall("),
        ("ui/Nx.UI.ViewModels/Timeline/ReactionBarBuilder.cs", "GroupConversationPolicy.AllowsReaction("),
        ("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs", "GroupConversationPolicy.AllowsReaction("),
        ("app/Nx.Shell/Services/ChannelReactionSessionService.cs", "GroupConversationPolicy.AllowsReaction("),
        ("ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs", "GroupConversationPolicy.AllowsSend("),
        ("app/Nx.Shell/Services/AttachmentSessionService.cs", "GroupConversationPolicy.AllowsSend("),
    ];

    private static readonly string[] s_clientRoots = ["ui", "app"];

    public static TheoryData<string, string> Sites
    {
        get
        {
            TheoryData<string, string> data = [];
            foreach ((string path, string call) in s_sites)
            {
                data.Add(path, call);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Sites))]
    public void GroupGate_IsAppliedAtEverySwitchSite(string relative, string expectedCall)
    {
        string source = Read(relative);
        Assert.Contains(expectedCall, source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("GroupConversationPolicy.AllowsOutbound(", source, System.StringComparison.Ordinal);
    }

    [Fact]
    public void NoStaleGate_RemainsAnywhereInClientSources()
    {
        HashSet<string> allowed = [.. s_sites.Select(s => s.Path), "ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs"];
        foreach (string file in ClientSources())
        {
            string relative = Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("AllowsOutbound(", source, System.StringComparison.Ordinal);
            Assert.DoesNotContain("ActiveRoomIsGroup", source, System.StringComparison.Ordinal);
            if (source.Contains("GroupConversationPolicy.Allows", System.StringComparison.Ordinal))
            {
                Assert.Contains(relative, allowed);
            }
        }
    }

    [Fact]
    public void NoClientActionEnum_DuplicatesTheServerOne()
    {
        foreach (string file in ClientSources())
        {
            Assert.DoesNotMatch(OutboundActionEnum(), File.ReadAllText(file));
        }
    }

    [Fact]
    public void GroupGate_BlocksTheComposerFromData()
    {
        string source = Read("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs");
        Assert.Matches(IsSendBlockedLine(), source);
        Assert.Contains("GroupConversationPolicy.AllowsSend(room)", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("GroupReplyUnavailableText", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("GroupReplyUnavailableText", Read("ui/Nx.UI.Core/Resources/Strings.resx"), System.StringComparison.Ordinal);
        Assert.DoesNotContain("GroupReplyUnavailableText", Read("ui/Nx.UI.Core/Resources/Strings.en.resx"), System.StringComparison.Ordinal);
    }

    [Fact]
    public void RawProviderSenderId_IsNeverAClientModelField()
    {
        Assert.DoesNotContain("SenderProviderUserId", Read("ui/Nx.UI.Core/Models/ChatMessageItem.cs"), System.StringComparison.Ordinal);
        Assert.DoesNotContain("SenderProviderUserId", Read("ui/Nx.UI.Core/Models/ConversationRoomItem.cs"), System.StringComparison.Ordinal);

        string mapper = Read("app/Nx.Shell/Services/OmnichannelModelMapper.cs");
        foreach (Match match in ProviderIdReference().Matches(mapper))
        {
            Assert.Equal("m.SenderProviderUserId", match.Value);
        }

        Assert.Contains("GroupSenderIdentity.ToSenderId(m.SenderProviderUserId)", mapper, System.StringComparison.Ordinal);
    }

    [Fact]
    public void GroupFlag_IsDataNotAPlatformName()
    {
        foreach (string relative in new[] { "ui/Nx.UI.Core/Channels/GroupConversationPolicy.cs", "ui/Nx.UI.Core/Text/GroupSenderIdentity.cs" })
        {
            Assert.DoesNotMatch(PlatformName(), Read(relative));
        }

        Assert.DoesNotContain("ChannelConversationKind", Read("ui/Nx.UI.Core/Models/ConversationKind.cs"), System.StringComparison.Ordinal);
        Assert.Contains("ChannelCapabilitiesTable.For(", Read("ui/Nx.UI.Core/Channels/GroupConversationPolicy.cs"), System.StringComparison.Ordinal);
    }

    private static IEnumerable<string> ClientSources()
        => s_clientRoots
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, dir), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", System.StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", System.StringComparison.Ordinal)
                && !f.Contains(".Tests", System.StringComparison.Ordinal));

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [GeneratedRegex(@"public bool IsSendBlocked =>[^\n]*ActiveRoomRefusesSend")]
    private static partial Regex IsSendBlockedLine();

    [GeneratedRegex(@"enum\s+\w*OutboundAction\b")]
    private static partial Regex OutboundActionEnum();

    [GeneratedRegex(@"(?:\w+\.)?SenderProviderUserId")]
    private static partial Regex ProviderIdReference();

    [GeneratedRegex(@"\bChannelKind\.(ZaloPersonal|FacebookPage)\b|\bExternalChannelKind\b|FacebookMessenger")]
    private static partial Regex PlatformName();
}
