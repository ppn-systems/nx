// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;
using Harness = Nx.UI.Tests.Timeline.ChannelRecallMenuTimelineTests.Harness;

namespace Nx.UI.Tests.Channels;

/// <summary>Client policies read the capability table: recall, content gate, mapper and the undefined-kind fallback.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The view model is disposed via await using.")]
public sealed class ChannelClientPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Recall_OfferedForEveryTableRecallWindow_NotBeyond()
    {
        TimeSpan window = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Recall!.Window;
        foreach ((TimeSpan age, bool expected) in new[] { (window, true), (window + TimeSpan.FromMilliseconds(1), false) })
        {
            Harness h = await Harness.CreateAsync(ChannelRecallMenuTimelineTests.Own() with { CreatedAtUtc = s_now - age }).ConfigureAwait(true);
            await using (h.Vm.ConfigureAwait(true))
            {
                Assert.Equal(expected, h.Entry().CanRecallMessage);
            }
        }
    }

    [Fact]
    public async Task Recall_NotOfferedWhereTableHasNoRecall()
    {
        Assert.Null(ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).Recall);
        Harness h = await Harness.CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.FacebookPage).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task Recall_UndefinedKind_NotOffered_NoAttachmentAccepted_NoBadge_NoPicker()
    {
        ChannelKind undefined = (ChannelKind)99;
        Harness h = await Harness.CreateAsync(ChannelRecallMenuTimelineTests.Own(), undefined).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Entry();
            Assert.False(entry.CanRecallMessage);
            Assert.False(entry.HasReactionPicker);
            Assert.Equal(string.Empty, h.Vm.Room.ActiveRoomChannelBadge);
        }

        Assert.Equal(ChannelContentVerdict.TypeNotAccepted, ChannelContentGate.Evaluate(undefined, "image/png", 1, 0));
    }

    [Fact]
    public async Task Recall_OtherAgentsMessage_OfferedOnlyWithAssign()
    {
        ChatMessageItem other = ChannelRecallMenuTimelineTests.Own() with { IsMine = false, IsAgentSent = true };
        Harness without = await Harness.CreateAsync(other).ConfigureAwait(true);
        await using (without.Vm.ConfigureAwait(true))
        {
            Assert.False(without.Entry().CanRecallMessage);
        }

        Harness with = await Harness.CreateAsync(other, assign: true).ConfigureAwait(true);
        await using (with.Vm.ConfigureAwait(true))
        {
            Assert.True(with.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task Recall_CustomerMessageOrPhoneTypedMessage_NeverOffered_EvenWithAssign()
    {
        ChatMessageItem other = ChannelRecallMenuTimelineTests.Own() with { IsMine = false, IsAgentSent = false };
        Harness h = await Harness.CreateAsync(other, assign: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task Recall_RequiresHandle()
    {
        Harness h = await Harness.CreateAsync(ChannelRecallMenuTimelineTests.Own(), handle: false, assign: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public void ContentGate_MatchesTheTable_ForEveryKind()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            ChannelCapabilities caps = ChannelCapabilitiesTable.For(kind);
            Assert.Equal(ChannelContentVerdict.TypeNotAccepted, ChannelContentGate.Evaluate(kind, "application/x-unknown", 1, 0));
            foreach (ChannelAttachmentRule rule in caps.Attachments)
            {
                Assert.Equal(ChannelContentVerdict.Accepted, ChannelContentGate.Evaluate(kind, rule.ContentType, rule.MaxBytes, 0));
                Assert.Equal(ChannelContentVerdict.TooLarge, ChannelContentGate.Evaluate(kind, rule.ContentType, rule.MaxBytes + 1, 0));
                if (caps.MaxTextChars is int max && !rule.AllowsCaption)
                {
                    Assert.Equal(ChannelContentVerdict.Accepted, ChannelContentGate.Evaluate(kind, rule.ContentType, 1, max));
                    Assert.Equal(ChannelContentVerdict.CaptionUndeliverable, ChannelContentGate.Evaluate(kind, rule.ContentType, 1, max + 1));
                }
            }
        }

        Assert.Equal(ChannelContentVerdict.TypeNotAccepted, ChannelContentGate.Evaluate(null, "image/png", 1, 0));
    }

    [Fact]
    public void Mapper_UndefinedKind_IsNotZalo()
    {
        ConversationSnapshot snapshot = new(
            Guid.NewGuid(), Guid.NewGuid(), (ChannelKind)99, Guid.NewGuid(), "Khách", Guid.Empty, 1, 0, 0, 0, string.Empty, [], []);

        ConversationRoomItem room = OmnichannelModelMapper.MapConversation(snapshot, new Dictionary<Guid, string>(), new LocalizationService(), sendUnavailable: false);

        Assert.Equal((ChannelKind)99, room.ExternalChannel);
        Assert.NotEqual(ChannelKind.ZaloPersonal, room.ExternalChannel);
    }

    [Fact]
    public void CachedRoom_WithZeroChannel_IsInternal_NoRecallNoPresentation()
    {
        const string Json = """{"RoomId":"01930000-0000-7000-8000-00000000f501","Section":0,"Kind":0,"ExternalChannel":0,"Title":"Nhóm"}""";

        ConversationRoomItem? room = System.Text.Json.JsonSerializer.Deserialize<ConversationRoomItem>(Json);

        Assert.NotNull(room);
        Assert.Null(room.ExternalChannel);
        Assert.Equal(ChannelPresentation.Neutral, ChannelPresentationTable.For(room.ExternalChannel));
    }

    [Fact]
    public void Mapper_AgentSentFlag()
    {
        Guid agent = Guid.NewGuid();
        Assert.True(Map(MessageDirection.Outbound, agent).IsAgentSent);
        Assert.False(Map(MessageDirection.Inbound, Guid.Empty).IsAgentSent);
        Assert.False(Map(MessageDirection.InternalNote, agent).IsAgentSent);
        Assert.False(Map(MessageDirection.Outbound, Guid.Empty).IsAgentSent);
    }

    private static ChatMessageItem Map(MessageDirection direction, Guid sender)
    {
        ChannelMessageSnapshot m = new(
            Guid.NewGuid(), Guid.NewGuid(), 1, direction, sender, Guid.Empty, "hi", Guid.Empty, string.Empty, string.Empty, 0,
            DeliveryState.Sent, 1_700_000_000_000, Guid.Empty, false, Reaction.None, Reaction.None);
        ConversationRoomItem room = new()
        {
            RoomId = m.ConversationId,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Khách",
        };
        return OmnichannelModelMapper.MapMessage(m, room, Guid.NewGuid(), "Tôi", new Dictionary<Guid, string>());
    }
}
