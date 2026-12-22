// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the group outbound rule in one policy, with no second action enum and no raw provider ids in client models.</summary>
public sealed partial class GroupConversationClientStructureTests
{
    private static readonly string[] s_gateUsers =
    [
        "ui/Nx.UI.ViewModels/Timeline/MessageActionPolicy.cs",
        "app/Nx.Shell/Services/ChannelRecallSessionService.cs",
        "ui/Nx.UI.ViewModels/Timeline/ReactionBarBuilder.cs",
        "ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs",
        "app/Nx.Shell/Services/ChannelReactionSessionService.cs",
        "ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs",
        "app/Nx.Shell/Services/AttachmentSessionService.cs",
        "ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs",
    ];

    private static readonly string[] s_clientRoots = ["ui", "app"];

    [Fact]
    public void NoStaleGate_RemainsAnywhereInClientSources()
    {
        foreach (string file in ClientSources())
        {
            string relative = Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("AllowsOutbound(", source, System.StringComparison.Ordinal);
            Assert.DoesNotContain("ActiveRoomIsGroup", source, System.StringComparison.Ordinal);
            if (source.Contains("GroupConversationPolicy.Allows", System.StringComparison.Ordinal))
            {
                Assert.Contains(relative, s_gateUsers);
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

    private static IEnumerable<string> ClientSources()
        => s_clientRoots
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, dir), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", System.StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", System.StringComparison.Ordinal)
                && !f.Contains(".Tests", System.StringComparison.Ordinal));

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [GeneratedRegex(@"enum\s+\w*OutboundAction\b")]
    private static partial Regex OutboundActionEnum();

    [GeneratedRegex(@"(?:\w+\.)?SenderProviderUserId")]
    private static partial Regex ProviderIdReference();
}
