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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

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

    // A state or a reason this table does not list fails the test until somebody writes its text down.
    private static readonly Dictionary<MessageDeliveryState, string> s_stateTexts = new()
    {
        [MessageDeliveryState.Sent] = "Đã gửi",
        [MessageDeliveryState.Seen] = "Đã xem",
        [MessageDeliveryState.Failed] = "Gửi thất bại",
        [MessageDeliveryState.PartiallySent] = "Gửi một phần",
        [MessageDeliveryState.NotConfirmed] = "Chưa xác nhận đã gửi",
        [MessageDeliveryState.Sending] = "Đang gửi",
    };

    private static readonly Dictionary<MessageFailureReason, string> s_reasonTexts = new()
    {
        [MessageFailureReason.None] = "",
        [MessageFailureReason.ReplyWindowClosed] = "Đã hết thời gian được trả lời. Hãy chờ khách nhắn lại.",
        [MessageFailureReason.Throttled] = "Kênh đang giới hạn gửi tin. Hãy gửi lại sau.",
        [MessageFailureReason.AccountReconnectRequired] = "Tài khoản kênh cần được kết nối lại. Hãy báo người quản lý.",
        [MessageFailureReason.RecipientUnreachable] = "Hiện không gửi được cho người này.",
        [MessageFailureReason.AttachmentRefused] = "Tệp đính kèm bị từ chối. Hãy thử tệp khác.",
        [MessageFailureReason.OutcomeUnknown] = "Tin nhắn có thể đã đến nơi. Hãy kiểm tra trước khi gửi lại.",
        [MessageFailureReason.Other] = "Tin nhắn chưa gửi được.",
        [MessageFailureReason.StorageFull] = "Tổ chức đã hết dung lượng.",
        [MessageFailureReason.QuoteRefused] = "Không trích dẫn được tin này.",
    };

    [Theory]
    [InlineData(WorkspaceSection.Omnichannel)]
    [InlineData(WorkspaceSection.InternalChat)]
    public async Task EveryStateAndReason_ReadsTheSameUnderTheMessageAndInItsDetails(WorkspaceSection section)
    {
        // Only a customer message has a reason from its channel; a full organization refuses a file anywhere.
        MessageFailureReason[] reasons = section == WorkspaceSection.Omnichannel
            ? Enum.GetValues<MessageFailureReason>()
            : [MessageFailureReason.None, MessageFailureReason.StorageFull];
        foreach (MessageDeliveryState state in Enum.GetValues<MessageDeliveryState>())
        {
            foreach (MessageFailureReason reason in reasons)
            {
                (WorkspaceViewModel workspace, MessageEntryViewModel row) = await ProjectAsync(AppLocale.Vietnamese, state, reason, section).ConfigureAwait(true);
                MessageDetailsDialogViewModel details = workspace.MessageTimeline.MessageDetails;

                details.Show(row.Message);

                bool failed = state is MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent;
                string label = failed && reason == MessageFailureReason.OutcomeUnknown ? s_stateTexts[MessageDeliveryState.NotConfirmed] : s_stateTexts[state];
                string why = state == MessageDeliveryState.PartiallySent && reason == MessageFailureReason.Other
                    ? "Một phần tin nhắn chưa gửi được."
                    : s_reasonTexts[reason];
                Assert.Equal((state, reason, label, why), (state, reason, details.Status, details.FailureReason));
                Assert.Equal((state, reason, label, why), (state, reason, row.DeliveryTickAccessibleName, row.FailureReasonText));
                Assert.True(details.HasStatus);
                Assert.Equal(why.Length > 0, details.HasFailureReason);
            }
        }
    }

    [Theory]
    [InlineData(WorkspaceSection.Omnichannel, MessageDeliveryState.Sent)]
    [InlineData(WorkspaceSection.InternalChat, MessageDeliveryState.Seen)]
    public async Task AMessageOfSomebodyElse_HasNoDeliveryState(WorkspaceSection section, MessageDeliveryState state)
    {
        (WorkspaceViewModel workspace, MessageEntryViewModel row) = await ProjectAsync(AppLocale.Vietnamese, state, MessageFailureReason.None, section, mine: false).ConfigureAwait(true);
        MessageDetailsDialogViewModel details = workspace.MessageTimeline.MessageDetails;

        details.Show(row.Message);

        Assert.True(details.IsOpen);
        Assert.False(details.HasStatus);
        Assert.False(details.HasFailureReason);
    }

    [Fact]
    public async Task AColleaguesFailedReply_SaysSoAsUnderTheMessage()
    {
        (WorkspaceViewModel workspace, MessageEntryViewModel row) = await ProjectAsync(
            AppLocale.Vietnamese, MessageDeliveryState.Failed, MessageFailureReason.Throttled, mine: false).ConfigureAwait(true);
        MessageDetailsDialogViewModel details = workspace.MessageTimeline.MessageDetails;

        details.Show(row.Message);

        Assert.Equal(s_stateTexts[MessageDeliveryState.Failed], details.Status);
        Assert.Equal(row.FailureReasonText, details.FailureReason);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The session is a substitute and the view model lives as long as the test.")]
    private static async Task<(WorkspaceViewModel, MessageEntryViewModel)> ProjectAsync(AppLocale locale, MessageDeliveryState state, MessageFailureReason reason,
        WorkspaceSection section = WorkspaceSection.Omnichannel, bool mine = true)
    {
        bool external = section == WorkspaceSection.Omnichannel;
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = section,
            Kind = external ? ConversationKind.ExternalCustomer : ConversationKind.PublicChannel,
            ExternalChannel = external ? ChannelKind.FacebookPage : null,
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
            SenderId = mine ? ChannelSessionFixture.Me : Guid.CreateVersion7(),
            SenderName = "Tôi",
            Body = "Bảng giá kèm theo",
            CreatedAtUtc = s_sent,
            IsMine = mine,
            DeliveryState = state,
            FailureReason = reason,
        };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.Presence.Returns(Substitute.For<IRoomPresenceSource>());
        LocalizationService loc = new() { Locale = locale };
        WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), loc, new FakeFilePickerService(), new FakeTimeProvider(s_sent));
        await workspace.InitializeAsync().ConfigureAwait(true);
        await workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        return (workspace, workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single());
    }
}
