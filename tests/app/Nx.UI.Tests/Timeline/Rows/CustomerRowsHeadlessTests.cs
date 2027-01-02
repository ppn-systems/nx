// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>Rows of a customer conversation: the side says who speaks, and each shows the right name and picture.</summary>
[Collection("Headless")]
public sealed class CustomerRowsHeadlessTests
{
    private static readonly byte[] s_png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAIAAAAmkwkpAAAAEElEQVR4nGNQmJAARwzEcQC2QxEB2M13NQAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Gửi từ điện thoại hoặc ứng dụng khác")]
    [InlineData(AppLocale.English, "Sent from the phone or another app")]
    public async Task OneConversation_ShowsEveryKindOfRowOnItsSide(AppLocale locale, string phone)
    {
        LocalizationService loc = new() { Locale = locale };
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        ChatMessageItem[] messages =
        [
            CustomerRowsScene.Map(room, 1, "đồng nghiệp", MessageDirection.Outbound, CustomerRowsScene.Colleague, loc: loc),
            CustomerRowsScene.Map(room, 2, "điện thoại", MessageDirection.Outbound, loc: loc),
            CustomerRowsScene.Map(room, 3, "của tôi", MessageDirection.Outbound, ChannelSessionFixture.Me, loc: loc),
            CustomerRowsScene.Map(room, 4, "khách hỏi", MessageDirection.Inbound, loc: loc),
            CustomerRowsScene.Map(room, 5, "ghi chú", MessageDirection.InternalNote, CustomerRowsScene.Colleague, loc: loc),
        ];
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, messages, localization: loc).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            Control[] views = RowViews(host);
            Assert.Equal(
                [typeof(OutgoingMessageRow), typeof(OutgoingMessageRow), typeof(OutgoingMessageRow), typeof(IncomingMessageRow), typeof(InternalNoteMessageRow)],
                views.Select(static v => v.GetType()));
            Assert.Equal(
                ["Bình Trần", phone, null, "Khách Lan"],
                views.Take(4).Select(ShownName));
            Assert.Equal([0, 0, 0, 1], views.Take(4).Select(static v => v.GetVisualDescendants().OfType<AvatarBadgeControl>().Count(static a => a.IsEffectivelyVisible)));

            MessageEntryViewModel[] rows = [.. scene.Rows];
            // Standing on the right gives nothing: the colleague's reply is recalled by the assign permission the member
            // holds, as before, and only the member's own row carries a tick.
            Assert.Equal([true, false, true, false, false], rows.Select(static r => r.CanRecallMessage));
            Assert.Equal([false, false, false, false, false], rows.Select(static r => r.CanEditMessage));
            Assert.Equal([false, false, true, false, false], rows.Select(static r => r.DeliveryTick != DeliveryTickKind.None));
            Assert.Equal([false, false, true, false, false], rows.Select(static r => r.HasBottomDeliveryPill));
            return Task.CompletedTask;
        }, width: 1100).ConfigureAwait(true);
    }

    [Fact]
    public async Task ARenamedCustomer_IsNamedSoInRowsAlreadyOnScreen()
    {
        ConversationRoomItem numbered = CustomerRowsScene.Customer("8431234567890");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            numbered, [CustomerRowsScene.Map(numbered, 1, "xin chào", MessageDirection.Inbound)]).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            Control row = Assert.Single(RowViews(host));
            Assert.Equal("8431234567890", ShownName(row));

            scene.PushConversation(CustomerRowsScene.Customer("Nguyễn Thu Hà"));
            host.Pump();

            Control renamed = Assert.Single(RowViews(host));
            Assert.Equal("Nguyễn Thu Hà", ShownName(renamed));
            Assert.Equal("TH", renamed.GetVisualDescendants().OfType<AvatarBadgeControl>().Single().Initials);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ACustomerRenamedByTheAgent_IsNamedSoWhileTheServerIsAsked()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("8431234567890");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, "xin chào", MessageDirection.Inbound)]).ConfigureAwait(true);
        TaskCompletionSource<OpStatus> saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(saved.Task);

        await scene.RunAsync(async host =>
        {
            scene.Workspace.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            scene.Workspace.CustomerInfo.EditCustomerNameInput = "Chị Thu";
            Task saving = scene.Workspace.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);
            host.Pump();

            Assert.Equal("Chị Thu", ShownName(Assert.Single(RowViews(host))));
            saved.SetResult(OpStatus.Ok);
            await saving.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task APictureThatArrivesLate_IsShownByEveryRow_AndAskedForOnce()
    {
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan", CustomerRowsScene.Picture);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room,
            [
                CustomerRowsScene.Map(room, 1, "một", MessageDirection.Inbound),
                CustomerRowsScene.Map(room, 2, "hai", MessageDirection.Inbound),
                CustomerRowsScene.Map(room, 3, "ba", MessageDirection.Inbound),
            ],
            download: () => download.Task).ConfigureAwait(true);

        await scene.RunAsync(async host =>
        {
            Assert.Equal(3, RowViews(host).Length);
            Assert.Empty(Pictures(host));

            download.SetResult(s_png);
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == 3;
            }).ConfigureAwait(true);

            // One decoded picture for all of them.
            _ = Assert.Single(Pictures(host).Select(static i => i.Source).Distinct());
            _ = await scene.Session.Objects.Received(1).DownloadObjectBytesAsync(CustomerRowsScene.Picture, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task APictureThePushedConversationBrings_ReachesTheRows_AlsoAfterARoomOfTheSameName()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        ConversationRoomItem other = room with { RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e202") };
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room,
            [CustomerRowsScene.Map(room, 1, "một", MessageDirection.Inbound)],
            download: static () => Task.FromResult<byte[]?>(s_png)).ConfigureAwait(true);
        _ = scene.Session.LoadMessagesAsync(other.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([CustomerRowsScene.Map(other, 2, "hai", MessageDirection.Inbound)]));

        await scene.RunAsync(async host =>
        {
            scene.PushConversation(other);
            host.Pump();
            await scene.Workspace.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            host.Pump();
            Assert.Equal(other.RoomId, scene.Workspace.Room.ActiveRoomId);
            Assert.Empty(Pictures(host));

            scene.PushConversation(other with { AvatarObjectId = CustomerRowsScene.Picture });
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == 1;
            }).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(ConversationKind.PublicChannel)]
    [InlineData(ConversationKind.Direct)]
    public async Task AColleagueInAnInternalRoom_HasTheirPicture(ConversationKind kind)
    {
        ConversationRoomItem room = InternalRoom(kind, avatar: kind == ConversationKind.Direct ? CustomerRowsScene.Picture : default);
        IReadOnlyList<ConversationMemberItem> members = kind == ConversationKind.Direct
            ? []
            : [new ConversationMemberItem { MemberId = CustomerRowsScene.Colleague, DisplayName = "Bình Trần", AvatarObjectId = CustomerRowsScene.Picture }];
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, [FromColleague(room)], members, () => download.Task).ConfigureAwait(true);

        await scene.RunAsync(async host =>
        {
            download.SetResult(s_png);
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == 1;
            }).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASenderInAProviderGroup_KeepsInitials_AndTheirAvatarOpensNothing()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Nhóm lớp", CustomerRowsScene.Picture, group: true);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room,
            [CustomerRowsScene.Map(room, 1, "chào cả nhóm", MessageDirection.Inbound, providerSender: "Anh An")],
            download: static () => Task.FromResult<byte[]?>(s_png)).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            Control row = Assert.Single(RowViews(host));
            Assert.Equal("Anh An", ShownName(row));
            Assert.Empty(Pictures(host));

            // The picture stays, but it is no button: no tab stop, no pointer, nothing to announce as one.
            SenderAvatarView avatar = Assert.Single(row.GetVisualDescendants().OfType<SenderAvatarView>(), static a => a.IsEffectivelyVisible);
            Assert.Null(avatar.FindAncestorOfType<Button>());
            Assert.False(avatar.IsHitTestVisible);
            Assert.Equal("Anh An", AutomationProperties.GetName(avatar));
            Assert.DoesNotContain(
                row.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible),
                static b => AutomationProperties.GetName(b)?.Contains("Anh An", StringComparison.Ordinal) == true);
            Assert.False(avatar.Focusable);
            Assert.DoesNotContain(avatar.GetVisualDescendants().OfType<Control>(), static c => c.Focusable);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAvatarOfACustomer_OpensTheCustomerDetails_AndNoMemberProfile(bool compact)
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, "xin chào", MessageDirection.Inbound)]).ConfigureAwait(true);
        scene.Workspace.SetCompactLayout(compact);
        scene.Workspace.Navigation.IsDetailsPaneOpen = false;
        scene.Workspace.Navigation.IsMobileConversationOpen = true;

        await scene.RunAsync(host =>
        {
            Button avatar = AvatarButton(host);
            avatar.Command!.Execute(null);
            // A second click leaves them open.
            avatar.Command.Execute(null);

            Assert.Equal(compact, scene.Workspace.Navigation.IsMobileDetailsOpen);
            Assert.Equal(!compact, scene.Workspace.Navigation.IsDetailsPaneOpen);
            Assert.Empty(scene.OpenedProfiles);
            return Task.CompletedTask;
        }, width: compact ? 390 : 900).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(RoomMemberRole.Owner, true)]
    [InlineData(RoomMemberRole.Member, false)]
    public async Task ALeadersKey_IsDrawnOverTheirPicture(RoomMemberRole role, bool keyed)
    {
        ConversationRoomItem room = InternalRoom(ConversationKind.PublicChannel) with { HighlightAdminMessages = true };
        ConversationMemberItem[] members =
        [
            new ConversationMemberItem { MemberId = CustomerRowsScene.Colleague, DisplayName = "Bình Trần", AvatarObjectId = CustomerRowsScene.Picture, Role = role },
        ];
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [FromColleague(room)], members, static () => Task.FromResult<byte[]?>(s_png)).ConfigureAwait(true);

        await scene.RunAsync(async host =>
        {
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == 1;
            }).ConfigureAwait(true);

            Assert.Equal(
                keyed ? 1 : 0,
                host.View.GetVisualDescendants().OfType<Border>().Count(
                    static b => b.Name == "AdminKeyBadge" && b.IsEffectivelyVisible && b.FindAncestorOfType<SenderAvatarView>() is not null));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ARowMappedInAnotherColour_TakesTheColourOfTheConversation()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        ChatMessageItem mapped = CustomerRowsScene.Map(room, 1, "xin chào", MessageDirection.Inbound);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [mapped with { SenderColorIndex = (byte)(room.AvatarColorIndex + 1) }]).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            Assert.Equal(room.AvatarColorIndex, Assert.Single(scene.Rows).AvatarColorIndex);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task APictureThatDidNotLoad_IsAskedForAgainWhenTheRoomIsOpenedAgain()
    {
        bool reachable = false;
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan", CustomerRowsScene.Picture);
        ConversationRoomItem other = CustomerRowsScene.Customer("Khách Hà") with { RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e203") };
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room,
            [CustomerRowsScene.Map(room, 1, "một", MessageDirection.Inbound)],
            download: () => Task.FromResult(reachable ? s_png : null)).ConfigureAwait(true);
        _ = scene.Session.LoadMessagesAsync(other.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([CustomerRowsScene.Map(other, 2, "hai", MessageDirection.Inbound)]));

        await scene.RunAsync(async host =>
        {
            scene.PushConversation(other);
            host.Pump();
            Assert.Empty(Pictures(host));
            await scene.Workspace.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            host.Pump();

            reachable = true;
            await scene.Workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == 1;
            }).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Không tải được ảnh — xem trên điện thoại")]
    [InlineData(AppLocale.English, "Image could not be loaded — see it on the phone")]
    public async Task AMessengerPictureWithoutAFile_ShowsItsSentenceInTheRowAndInTheList(AppLocale locale, string sentence)
    {
        LocalizationService loc = new() { Locale = locale };
        ConversationRoomItem room = Nx.Shell.Services.Omnichannel.OmnichannelModelMapper.MapConversation(
            CustomerRowsScene.Conversation("Khách Lan", preview: MessagePlaceholders.Picture) with { Channel = ChannelKind.FacebookPage },
            new Dictionary<Guid, string>(),
            loc,
            sendUnavailable: false);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, MessagePlaceholders.Picture, MessageDirection.Inbound, loc: loc)], localization: loc).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            Assert.Equal(sentence, scene.Workspace.ConversationList.Conversations.Single().PreviewText);
            Assert.Contains(RowViews(host).Single().GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == sentence);

            // A message that arrives goes through the list's own path.
            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(
                CustomerRowsScene.Map(room, 10, MessagePlaceholders.Video, MessageDirection.Inbound, loc: loc));
            host.Pump();
            Assert.Equal(loc.Get("ChannelBodyVideoNotFetched"), scene.Workspace.ConversationList.Conversations.Single().PreviewText);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheAvatar_LiesInTheSamePlace_WithAndWithoutAnAction(bool pictured, bool keyed)
    {
        // The same internal row, first with a profile to open and then, as a customer group's sender, without one.
        ConversationRoomItem room = InternalRoom(ConversationKind.PublicChannel) with { HighlightAdminMessages = true };
        ConversationMemberItem[] members =
        [
            new ConversationMemberItem
            {
                MemberId = CustomerRowsScene.Colleague,
                DisplayName = "Bình Trần",
                AvatarObjectId = pictured ? CustomerRowsScene.Picture : Guid.Empty,
                Role = keyed ? RoomMemberRole.Owner : RoomMemberRole.Member,
            },
        ];
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [FromColleague(room)], members, static () => Task.FromResult<byte[]?>(s_png)).ConfigureAwait(true);

        await scene.RunAsync(async host =>
        {
            await PictureScene.UntilAsync(() =>
            {
                host.Pump();
                return Pictures(host).Length == (pictured ? 1 : 0);
            }).ConfigureAwait(true);

            Control row = RowViews(host).Single();
            SenderAvatarView Shown() => row.GetVisualDescendants().OfType<SenderAvatarView>().Single(static a => a.IsEffectivelyVisible);
            Rect[] Drawn()
            {
                SenderAvatarView avatar = Shown();
                return [.. avatar.GetVisualDescendants().OfType<Control>()
                    .Where(static c => c is AvatarBadgeControl || c.Name is "AvatarImage" or "AdminKeyBadge")
                    .Where(static c => c.IsEffectivelyVisible)
                    .Select(c => new Rect(c.TranslatePoint(default, row)!.Value, c.Bounds.Size))];
            }

            Rect[] inTheButton = Drawn();
            MessageEntryViewModel entry = (MessageEntryViewModel)row.DataContext!;
            row.DataContext = new MessageEntryViewModel(
                entry.Model with { Header = entry.Model.Header with { Target = SenderTarget.None } },
                null,
                Substitute.For<IMessageRowActions>());
            host.Pump();
            SenderAvatarView plain = Shown();

            Assert.Null(plain.FindAncestorOfType<Button>());
            Assert.Equal(inTheButton, Drawn());
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("[chat.photo]", false, false)]
    [InlineData("[chat.photo]", true, false)]
    [InlineData("ảnh đẹp", false, true)]
    [InlineData("ảnh đẹp", true, true)]
    public async Task APlaceholderRow_ShowsNoForwardButton(string body, bool withAFile, bool offered)
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room,
            [
                CustomerRowsScene.Map(room, 1, body, MessageDirection.Inbound) with
                {
                    Attachment = withAFile ? ShareRowFile() : null,
                },
            ]).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            RowPointer.OverEveryRow(host.Window, host.View);
            Button forward = host.View.GetVisualDescendants().OfType<Button>().First(static b => b.Name == "ShareMessageButton");
            Assert.Equal(offered, forward.IsVisible);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheQuoteBar_NamesARenamedCustomerAsTheRowsDo(bool renamedByTheAgent)
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("8431234567890");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, "xin chào", MessageDirection.Inbound)]).ConfigureAwait(true);
        _ = scene.Session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));

        await scene.RunAsync(async host =>
        {
            Assert.Single(scene.Rows).ReplyCommand.Execute(null);
            Assert.Equal("8431234567890", scene.Workspace.MessageComposer.QuoteReplyAuthor);

            if (renamedByTheAgent)
            {
                scene.Workspace.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                scene.Workspace.CustomerInfo.EditCustomerNameInput = "Chị Thu";
                await scene.Workspace.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else
            {
                scene.PushConversation(CustomerRowsScene.Customer("Chị Thu"));
            }

            host.Pump();
            Assert.Equal("Chị Thu", Assert.Single(scene.Rows).SenderName);
            Assert.Equal("Chị Thu", scene.Workspace.MessageComposer.QuoteReplyAuthor);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAvatarOfAColleague_OpensTheirProfile(bool compact)
    {
        ConversationRoomItem room = InternalRoom(ConversationKind.PublicChannel);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, [FromColleague(room)]).ConfigureAwait(true);
        scene.Workspace.SetCompactLayout(compact);
        scene.Workspace.Navigation.IsMobileConversationOpen = true;

        await scene.RunAsync(host =>
        {
            AvatarButton(host).Command!.Execute(null);
            Assert.Equal([CustomerRowsScene.Colleague], scene.OpenedProfiles);
            return Task.CompletedTask;
        }, width: compact ? 390 : 900).ConfigureAwait(true);
    }

    [Fact]
    public async Task WhatWasSentFromThePhone_IsNotNew()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan") with { LastSeq = 1, LastReadSeq = 1, UnreadCount = 0 };
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, "đã đọc", MessageDirection.Inbound)]).ConfigureAwait(true);

        await scene.RunAsync(host =>
        {
            scene.Workspace.MessageTimeline.UpdateScrollAtBottom(false);
            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(
                CustomerRowsScene.Map(room, 2, "trả lời từ điện thoại", MessageDirection.Outbound));
            host.Pump();
            ConversationListItemViewModel listed = scene.Workspace.ConversationList.Conversations.Single();
            Assert.Equal(0, listed.UnreadCount);
            Assert.Equal("trả lời từ điện thoại", listed.PreviewText);
            // A preview names nobody for it.
            Assert.Empty(listed.PreviewPrefix);
            Assert.Empty(scene.Workspace.MessageTimeline.TimelineEntries.OfType<UnreadDividerEntryViewModel>());

            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(
                CustomerRowsScene.Map(room, 3, "khách hỏi tiếp", MessageDirection.Inbound));
            host.Pump();

            // The divider stands above the customer's message, below the one from the phone.
            List<TimelineEntryViewModel> entries = [.. scene.Workspace.MessageTimeline.TimelineEntries];
            int divider = entries.FindIndex(static e => e is UnreadDividerEntryViewModel);
            Assert.Equal("khách hỏi tiếp", Assert.IsType<MessageEntryViewModel>(entries[divider + 1]).Message.Body);
            Assert.Equal(1, scene.Workspace.ConversationList.Conversations.Single().UnreadCount);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private static ChatAttachmentPreview ShareRowFile()
        => new()
        {
            ObjectId = CustomerRowsScene.Picture,
            FileName = "a.pdf",
            FileSizeLabel = "1 KB",
            PreviewTitle = "a.pdf",
            PreviewSummary = "1 KB",
        };

    private static ConversationRoomItem InternalRoom(ConversationKind kind, Guid avatar = default)
        => new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.InternalChat,
            Kind = kind,
            Title = "Bình Trần",
            PeerMemberId = kind == ConversationKind.Direct ? CustomerRowsScene.Colleague : Guid.Empty,
            AvatarObjectId = avatar,
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = CustomerRowsScene.Start,
        };

    private static ChatMessageItem FromColleague(ConversationRoomItem room)
        => new()
        {
            MessageId = Guid.Parse("01930000-0000-7000-8000-00000000fb01"),
            RoomId = room.RoomId,
            RoomSeq = 1,
            SenderId = CustomerRowsScene.Colleague,
            SenderName = "Bình Trần",
            Body = "chào bạn",
            CreatedAtUtc = CustomerRowsScene.Start,
        };

    private static Control[] RowViews(ConversationViewHost host)
        => [.. host.View.GetVisualDescendants().OfType<Control>()
            .Where(static c => c is IncomingMessageRow or OutgoingMessageRow or InternalNoteMessageRow && c.IsEffectivelyVisible)
            .OrderBy(static c => ((MessageEntryViewModel)c.DataContext!).Message.RoomSeq)];

    // The name above the text of a row, as drawn.
    private static string? ShownName(Control row)
    {
        string name = ((MessageEntryViewModel)row.DataContext!).SenderName;
        return row.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == name && t.FontWeight == Avalonia.Media.FontWeight.Bold)
            ? name
            : null;
    }

    private static Image[] Pictures(ConversationViewHost host)
        => [.. host.View.GetVisualDescendants().OfType<Image>()
            .Where(static i => i.Name == "AvatarImage" && i.FindAncestorOfType<SenderAvatarView>() is not null && i.IsEffectivelyVisible && i.Source is not null)];

    private static Button AvatarButton(ConversationViewHost host)
        => host.View.GetVisualDescendants().OfType<AvatarBadgeControl>()
            .Where(static a => a.IsEffectivelyVisible && a.FindAncestorOfType<IncomingMessageRow>() is not null)
            .Select(static a => a.FindAncestorOfType<Button>()!)
            .First();
}
