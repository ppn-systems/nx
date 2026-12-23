// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>What the latest own customer reply says about its send: the line, the pill, the tick and the message details.</summary>
public sealed class FailureReasonDeliveryTests
{
    private static readonly DateTimeOffset s_sent = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(AppLocale.Vietnamese, MessageDeliveryState.Failed, "Chưa xác nhận đã gửi")]
    [InlineData(AppLocale.English, MessageDeliveryState.Failed, "Not confirmed")]
    [InlineData(AppLocale.Vietnamese, MessageDeliveryState.PartiallySent, "Chưa xác nhận đã gửi")]
    [InlineData(AppLocale.English, MessageDeliveryState.PartiallySent, "Not confirmed")]
    public async Task UnknownOutcome_IsNeverNamedFailed(AppLocale locale, MessageDeliveryState state, string expected)
    {
        (WorkspaceViewModel workspace, MessageEntryViewModel row) = await ProjectAsync(locale, state, MessageFailureReason.OutcomeUnknown).ConfigureAwait(true);

        Assert.Equal(expected, row.DeliveryTickAccessibleName);
        Assert.False(row.HasBottomDeliveryPill);
        // The pill is gone, so the footer has to keep the tick.
        Assert.True(row.ShowTimestamp);
        workspace.MessageTimeline.MessageDetails.Show(row.Message);
        Assert.Equal(expected, workspace.MessageTimeline.MessageDetails.Status);
    }

    [Theory]
    [InlineData(MessageDeliveryState.Failed, (MessageFailureReason)42, "The message was not sent.")]
    [InlineData(MessageDeliveryState.PartiallySent, (MessageFailureReason)42, "Part of the message was not sent.")]
    [InlineData(MessageDeliveryState.Failed, MessageFailureReason.Other, "The message was not sent.")]
    public async Task ANumberThisBuildDoesNotKnow_ReadsAsTheGeneralText(MessageDeliveryState state, MessageFailureReason reason, string expected)
    {
        (_, MessageEntryViewModel row) = await ProjectAsync(AppLocale.English, state, reason).ConfigureAwait(true);

        Assert.Equal(expected, row.FailureReasonText);
    }

    [Fact]
    public async Task AFailedReplyWithoutAReason_KeepsThePill()
    {
        (_, MessageEntryViewModel row) = await ProjectAsync(AppLocale.English, MessageDeliveryState.Failed, MessageFailureReason.None).ConfigureAwait(true);

        Assert.True(row.HasBottomDeliveryPill);
        Assert.Equal("Failed to send", row.BottomDeliveryPillText);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The session is a substitute and the view model lives as long as the test.")]
    private static async Task<(WorkspaceViewModel, MessageEntryViewModel)> ProjectAsync(AppLocale locale, MessageDeliveryState state, MessageFailureReason reason)
    {
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.FacebookPage,
            Title = "Lan",
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = s_sent,
        };
        ChatMessageItem message = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room.RoomId,
            RoomSeq = 1,
            SenderId = ChannelSessionFixture.Me,
            SenderName = "Tôi",
            Body = "Bảng giá kèm theo",
            CreatedAtUtc = s_sent,
            IsMine = true,
            DeliveryState = state,
            FailureReason = reason,
        };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.Presence.Returns(Substitute.For<IRoomPresenceSource>());
        LocalizationService loc = new() { Locale = locale };
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), new FakeTimeProvider(s_sent));
        await workspace.InitializeAsync().ConfigureAwait(true);
        await workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        return (workspace, workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single());
    }
}
