// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NSubstitute;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>A customer message that was not sent says why under its bubble, at phone and desktop width, in both languages.</summary>
[Collection("Headless")]
public sealed class FailureReasonLineHeadlessTests
{
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000c011");
    private static readonly DateTimeOffset s_sent = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(360, AppLocale.Vietnamese, "Đã hết thời gian được trả lời. Hãy chờ khách nhắn lại.", "Tin nhắn có thể đã đến nơi. Hãy kiểm tra trước khi gửi lại.", "Một phần tin nhắn chưa gửi được.")]
    [InlineData(1100, AppLocale.English, "The reply time has ended. Wait for the customer to write again.", "The message may have arrived. Check before sending it again.", "Part of the message was not sent.")]
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view model owns the session, and ConversationViewHost disposes the view model.")]
    public async Task FailedAndPartiallySentMessages_SayWhyUnderTheBubble(int width, AppLocale locale, string window, string unknown, string partial)
    {
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.FacebookPage,
            Title = "Lan",
            LastSeq = 6,
            LastReadSeq = 6,
            LastActivityAtUtc = s_sent,
        };
        ChatMessageItem[] messages =
        [
            Map(room, 1, "Giá lớp tối là 500.000đ ạ", DeliveryState.Sent, DeliveryFailureReason.None),
            Map(room, 2, "Em gửi chị lịch học", DeliveryState.Failed, DeliveryFailureReason.ReplyWindowClosed),
            Map(room, 3, "Chị xem giúp em nhé", DeliveryState.Failed, DeliveryFailureReason.OutcomeUnknown),
            Map(room, 4, "Bảng giá kèm theo", DeliveryState.PartiallySent, DeliveryFailureReason.Other),
            // A colleague's reply, on the right like every reply of the organization.
            Map(room, 5, "Để anh gửi lại", DeliveryState.Failed, DeliveryFailureReason.ReplyWindowClosed, sender: s_colleague),
            // The customer's own message never says why, whatever it carries.
            Map(room, 6, "Cảm ơn em", DeliveryState.Failed, DeliveryFailureReason.Throttled, MessageDirection.Inbound, Guid.Empty),
        ];
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));
        _ = session.Presence.Returns(Substitute.For<IRoomPresenceSource>());
        LocalizationService loc = new() { Locale = locale };
        WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), loc, new FakeFilePickerService(), new FakeTimeProvider(s_sent));
        await workspace.InitializeAsync().ConfigureAwait(true);
        await workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(
            workspace,
            host =>
            {
                // The colours the shell merges, so the line is read as the app draws it.
                Uri theme = new("avares://Nx.UI.Components/Themes/ThemeResources.axaml");
                host.Window.Resources.MergedDictionaries.Add(new ResourceInclude(theme) { Source = theme });
                host.Pump();

                TextBlock[] lines = [.. host.View.GetVisualDescendants().OfType<TextBlock>()
                    .Where(static t => t.Name == "FailureReasonLine" && t.IsEffectivelyVisible)];

                Assert.Equal([window, unknown, partial, window], lines.Select(static t => t.Text));
                Assert.Equal([window, unknown, partial, window], lines.Select(AutomationProperties.GetName));
                // Wrapped inside the window, not cut at its edge.
                Assert.All(lines, t => Assert.True(t.Bounds.Width > 0 && t.Bounds.Width <= width));

                using WriteableBitmap? frame = host.Window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("NX_UI_SHOTS") is { Length: > 0 } folder)
                {
                    frame.Save(Path.Combine(folder, $"failure-reason-{width}.png"), new PngBitmapEncoderOptions());
                }

                return Task.CompletedTask;
            },
            width).ConfigureAwait(true);
    }

    private static ChatMessageItem Map(ConversationRoomItem room, long seq, string body, DeliveryState state, DeliveryFailureReason reason,
        MessageDirection direction = MessageDirection.Outbound, Guid? sender = null)
        => OmnichannelModelMapper.MapMessage(
            new ChannelMessageSnapshot(
                Guid.CreateVersion7(),
                room.RoomId,
                seq,
                direction,
                sender ?? ChannelSessionFixture.Me,
                Guid.Empty,
                body,
                Guid.Empty,
                string.Empty,
                string.Empty,
                0,
                state,
                s_sent.AddMinutes(seq).ToUnixTimeMilliseconds(),
                Guid.Empty,
                false,
                Reaction.None,
                Reaction.None,
                FailureReason: reason),
            room,
            ChannelSessionFixture.Me,
            "Tôi",
            new Dictionary<Guid, string>());
}
