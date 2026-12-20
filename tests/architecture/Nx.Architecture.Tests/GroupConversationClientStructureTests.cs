// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the group (receive-only) rule data-driven, applied at every switch site and free of raw provider ids.</summary>
public sealed partial class GroupConversationClientStructureTests
{
    [Theory]
    [InlineData("ui/Nx.UI.ViewModels/Timeline/MessageActionPolicy.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Timeline/ReactionBarBuilder.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs")]
    [InlineData("app/Nx.Shell/Services/AttachmentSessionService.cs")]
    [InlineData("app/Nx.Shell/Services/ChannelReactionSessionService.cs")]
    [InlineData("app/Nx.Shell/Services/ChannelRecallSessionService.cs")]
    public void GroupGate_IsAppliedAtEverySwitchSite(string relative)
        => Assert.Contains("GroupConversationPolicy.AllowsOutbound(", Read(relative), System.StringComparison.Ordinal);

    [Fact]
    public void GroupGate_BlocksTheComposerFromData()
    {
        string source = Read("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs");
        Assert.Matches(IsSendBlockedLine(), source);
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
    }

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [GeneratedRegex(@"public bool IsSendBlocked =>[^\n]*ActiveRoomIsGroup")]
    private static partial Regex IsSendBlockedLine();

    [GeneratedRegex(@"(?:\w+\.)?SenderProviderUserId")]
    private static partial Regex ProviderIdReference();

    [GeneratedRegex(@"\bChannelKind\.(ZaloPersonal|FacebookPage)\b|\bExternalChannelKind\b|FacebookMessenger")]
    private static partial Regex PlatformName();
}
