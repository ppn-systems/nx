// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;
using static Nx.UI.Tests.Composer.Suggestions.ComposerMentionTests;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>Structured mention highlighting and message mapping (prompt 169).</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class MentionTimelineTests
{
    private const string Body = "Chào @Nguyễn Văn A, @Foo và @all";

    private static readonly ConversationMemberItem s_a = Member(1, "Nguyễn Văn A");

    [Fact]
    public async Task StructuredMention_IsHighlighted_UntaggedAtWordIsPlainText()
    {
        MessageEntryViewModel entry = await ProjectAsync(Msg(Body, [s_a.MemberId], mentionAll: false)).ConfigureAwait(true);

        MessageTextSpan mention = Assert.Single(entry.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention);
        Assert.Equal("@Nguyễn Văn A", mention.Text);
        Assert.Equal(Body, string.Concat(entry.BodySpans.Select(static s => s.Text)));
    }

    [Fact]
    public async Task AtAll_HighlightedOnlyWhenMessageHasMentionAll()
    {
        MessageEntryViewModel withAll = await ProjectAsync(Msg(Body, [s_a.MemberId], mentionAll: true)).ConfigureAwait(true);
        MessageEntryViewModel withoutAll = await ProjectAsync(Msg("họp @all nhé", [], mentionAll: false)).ConfigureAwait(true);

        Assert.Equal(["@Nguyễn Văn A", "@all"], withAll.BodySpans.Where(static s => s.Kind == MessageTextSpanKind.Mention).Select(static s => s.Text));
        Assert.DoesNotContain(withoutAll.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention);
    }

    [Fact]
    public async Task MentionOfMemberWhoLeft_IsNotHighlightedAndDoesNotThrow()
    {
        MessageEntryViewModel entry = await ProjectAsync(Msg(Body, [Guid.NewGuid()], mentionAll: false)).ConfigureAwait(true);

        Assert.DoesNotContain(entry.BodySpans, static s => s.Kind == MessageTextSpanKind.Mention);
    }

    [Fact]
    public async Task OmnichannelMessage_KeepsLegacyHeuristicTokenizer()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Empty);
        ChatMessageItem omni = Msg(Body, [], mentionAll: false) with { RoomId = ChannelVmFixture.Room };
        _ = session.LoadMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([omni]));
        _ = session.LoadCachedMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([omni]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.Equal(["@Nguyễn Văn A", "@Foo", "@all"], entry.BodySpans.Where(static s => s.Kind == MessageTextSpanKind.Mention).Select(static s => s.Text));
        }
    }

    [Fact]
    public async Task MessageMentioningMeOrAll_SetsMentionedRowClass()
    {
        MessageEntryViewModel me = await ProjectAsync(Msg("hi", [Me], mentionAll: false, mentionsMe: true)).ConfigureAwait(true);
        MessageEntryViewModel all = await ProjectAsync(Msg("hi", [], mentionAll: true, mentionsMe: true)).ConfigureAwait(true);
        MessageEntryViewModel none = await ProjectAsync(Msg("hi", [], mentionAll: false)).ConfigureAwait(true);

        Assert.True(me.MentionsMe);
        Assert.True(all.MentionsMe);
        Assert.False(none.MentionsMe);
    }

    [Fact]
    public void MapMessage_FillsMentionedMemberIdsAndMentionAll_AndRecalledClearsThem()
    {
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        LocalizationService loc = new();

        ChatMessageItem live = WorkspaceModelMapper.MapMessage(Snapshot([a, b], mentionAll: true, recalled: false), a, "Tôi", loc);
        ChatMessageItem other = WorkspaceModelMapper.MapMessage(Snapshot([a], mentionAll: true, recalled: false), Guid.NewGuid(), "Tôi", loc);
        ChatMessageItem recalled = WorkspaceModelMapper.MapMessage(Snapshot([a, b], mentionAll: true, recalled: true), a, "Tôi", loc);

        Assert.Equal([a, b], live.MentionedMemberIds);
        Assert.True(live.MentionAll);
        Assert.True(live.MentionsMe);
        Assert.True(other.MentionsMe);
        Assert.Empty(recalled.MentionedMemberIds);
        Assert.False(recalled.MentionAll);
        Assert.False(recalled.MentionsMe);
        Assert.False(recalled.MentionsMeDirectly);
        Assert.True(live.MentionsMeDirectly);
        Assert.False(other.MentionsMeDirectly);
        ChatMessageItem none = WorkspaceModelMapper.MapMessage(Snapshot([b], mentionAll: false, recalled: false), a, "Tôi", loc);
        Assert.False(none.MentionsMe);
        Assert.False(none.MentionsMeDirectly);
        foreach (ChatMessageItem item in new[] { live, other, recalled, none })
        {
            Assert.Equal(item.MentionsMeDirectly || item.MentionAll, item.MentionsMe);
        }
    }

    private static async Task<MessageEntryViewModel> ProjectAsync(ChatMessageItem message)
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [s_a], messages: [message]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            return h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
        }
    }

    private static ChatMessageItem Msg(string body, IReadOnlyList<Guid> ids, bool mentionAll, bool mentionsMe = false)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = Room,
            RoomSeq = 2,
            SenderId = Guid.Parse("01930000-0000-7000-8000-00000000a200"),
            SenderName = "Peer",
            Body = body,
            MentionedMemberIds = ids,
            MentionAll = mentionAll,
            MentionsMe = mentionsMe,
            CreatedAtUtc = Now,
        };

    private static ChatMessageSnapshot Snapshot(IReadOnlyList<Guid> ids, bool mentionAll, bool recalled)
        => new(
            Guid.NewGuid(), Room, 3, 0, Guid.NewGuid(), Guid.NewGuid(), MessageKind.User, Guid.Empty,
            recalled ? string.Empty : "hi", ids, mentionAll, 1_700_000_000_000, 0, recalled);
}
