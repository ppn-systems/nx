// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer.Suggestions;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class ChannelMentionComposerSendTests
{
    private static readonly Guid s_quoted = Guid.Parse("01930000-0000-7000-8000-0000000c0001");

    private static readonly Guid s_secondRoom = Guid.Parse("01930000-0000-7000-8000-00000000c0f2");

    private static async Task<ChannelRecallMenuTimelineTests.Harness> CreateAsync(params (string Id, string Name)[] people)
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true, secondRoomId: s_secondRoom).ConfigureAwait(true);
        IGroupParticipantClient client = h.Session.GroupParticipantClient;
        List<GroupParticipantItem> items = [.. people.Select((p, i) => new GroupParticipantItem(p.Id, p.Name, DateTimeOffset.UnixEpoch.AddMinutes(-i)))];
        _ = client.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GroupParticipantList(OpStatus.Ok, items.Count, false, items)));
        GroupConversationComposerTests.ArrangeSend(h);
        return h;
    }

    private static IReadOnlyList<ChannelMentionWire> SentMentions(IWorkspaceSession session)
    {
        NSubstitute.Core.ICall call = session.ReceivedCalls().Single(c => c.GetMethodInfo().Name == "SendMessageAsync");
        return (IReadOnlyList<ChannelMentionWire>)call.GetArguments()[7]!;
    }

    private static void Pick(WorkspaceViewModel vm, string typed)
    {
        vm.MessageComposer.ComposerText = typed;
        Assert.True(vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
        Assert.True(vm.MessageComposer.Autocomplete.TryAcceptChannelMention());
    }

    [Fact]
    public async Task Send_AfterAPick_PassesTheSpanToTheSession()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            Assert.Equal("@Lan ", h.Vm.MessageComposer.ComposerText);
            h.Vm.MessageComposer.ComposerText += "hi";

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), "@Lan hi", null, false, Arg.Any<IReadOnlyList<Guid>>(), false,
                Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            ChannelMentionWire wire = Assert.Single(SentMentions(h.Session));
            Assert.Equal("uid-1", wire.ProviderUserId);
            Assert.Equal(0, wire.Offset);
            Assert.Equal(4, wire.Length);
        }
    }

    [Fact]
    public async Task Send_AfterTrimmedBody_PassesReAnchoredOffsets()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "   hi @la";
            Assert.True(h.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.True(h.Vm.MessageComposer.Autocomplete.TryAcceptChannelMention());
            h.Vm.MessageComposer.ComposerText += "  ";

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            ChannelMentionWire wire = Assert.Single(SentMentions(h.Session));
            Assert.Equal(3, wire.Offset);
            Assert.Equal("@Lan", "hi @Lan".Substring(wire.Offset, wire.Length));
        }
    }

    [Fact]
    public async Task Send_InInternalNoteMode_PassesNoMentions()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(SentMentions(h.Session));
        }
    }

    [Fact]
    public async Task Send_WithAQuote_PassesNoMentions()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            h.Vm.MessageComposer.ActiveQuoteReply = new QuoteReplyPreview(s_quoted, "Khách", "xin chào");

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(SentMentions(h.Session));
        }
    }

    [Fact]
    public async Task Send_WithQueuedAttachments_PassesNoMentions()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            _ = h.Vm.MessageComposer.Attachments.PrepareScreenshotAttachment()(ChatAttachmentPreview.Create(Guid.Empty, "clip.png", "image/png", 8, [1, 2, 3, 4], 10, 10), null);
            Assert.False(h.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.All(
                h.Session.ReceivedCalls().Where(c => c.GetMethodInfo().Name == "SendMessageAsync"),
                c => Assert.Empty((IReadOnlyList<ChannelMentionWire>)c.GetArguments()[7]!));
        }
    }

    [Fact]
    public async Task Send_InAnInternalRoom_PassesNoChannelMentionsAndKeepsMemberIds()
    {
        ConversationMemberItem a = ComposerMentionTests.Member(1, "Nguyễn Văn A");
        ComposerMentionTests.MentionHarness h = await ComposerMentionTests.MentionHarness.CreateAsync(members: [a]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Nguyễn";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single(s => s.TargetMemberId == a.MemberId));
            Assert.False(h.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([a.MemberId], h.Sent.Single().MentionIds);
            Assert.Empty(SentMentions(h.Session));
        }
    }

    [Fact]
    public async Task Send_ClearsTheDraftSpans()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            h.Vm.MessageComposer.ComposerText = "@Lan again";
            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            IReadOnlyList<ChannelMentionWire>[] all = [.. h.Session.ReceivedCalls()
                .Where(c => c.GetMethodInfo().Name == "SendMessageAsync")
                .Select(c => (IReadOnlyList<ChannelMentionWire>)c.GetArguments()[7]!)];
            Assert.Equal(2, all.Length);
            _ = Assert.Single(all[0]);
            Assert.Empty(all[1]);
        }
    }

    [Fact]
    public async Task DraftRestoreAfterSwitch_HasNoSpans()
    {
        ChannelRecallMenuTimelineTests.Harness h = await CreateAsync(("uid-1", "Lan")).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Pick(h.Vm, "@la");
            h.Vm.MessageComposer.ComposerText += "hi";

            Guid first = h.Vm.Room.ActiveRoomId;
            await h.Vm.SelectRoomAsync(s_secondRoom).ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(first).ConfigureAwait(true);
            h.Vm.MessageComposer.ComposerText = "@Lan hi";
            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(SentMentions(h.Session));
        }
    }
}
