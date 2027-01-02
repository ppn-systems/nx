// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Session;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CacheFirstWorkspaceTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_sender = Guid.Parse("01930000-0000-7000-8000-00000000b001");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task Initialize_RendersCachedRoomsAndActiveTimeline_BeforeNetworkCompletes()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> networkRooms = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IWorkspaceSession session = this.CreateSession(Seed(), networkRooms.Task);

        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            Task init = vm.InitializeAsync();

            Assert.False(init.IsCompleted);
            Assert.Equal(2, vm.ConversationList.Conversations.Count);
            Assert.NotEmpty(vm.MessageTimeline.TimelineEntries);

            networkRooms.SetResult(Seed().Rooms);
            await init.ConfigureAwait(true);

            Assert.Equal(2, vm.ConversationList.Conversations.Count);
            Assert.NotEmpty(vm.MessageTimeline.TimelineEntries);
        }
    }

    [Fact]
    public async Task Initialize_NetworkFailure_KeepsCachedUi()
    {
        IWorkspaceSession session = this.CreateSession(Seed(), Task.FromException<IReadOnlyList<ConversationRoomItem>>(new IOException("offline")));

        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            Assert.Equal(2, vm.ConversationList.Conversations.Count);
            Assert.NotEmpty(vm.MessageTimeline.TimelineEntries);
            Assert.NotEqual(Guid.Empty, vm.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task Drafts_RestoredFromLocalStore_AfterNewWorkspaceInstance()
    {
        FakeWorkspaceSession session = new(_time);
        await using (session.ConfigureAwait(true))
        {
            Guid draftRoomId;
            WorkspaceViewModel first = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
            await using (first.ConfigureAwait(true))
            {
                await first.InitializeAsync().ConfigureAwait(true);
                draftRoomId = first.Room.ActiveRoomId;
                first.MessageComposer.ComposerText = "Nháp chưa gửi";
                Guid otherRoomId = first.ConversationList.Conversations.First(c => c.RoomId != draftRoomId).RoomId;
                await first.SelectRoomAsync(otherRoomId).ConfigureAwait(true);
            }

            IReadOnlyDictionary<Guid, RoomDraftState> persisted = await session.LoadDraftsAsync().ConfigureAwait(true);
            Assert.Equal("Nháp chưa gửi", persisted[draftRoomId].Text);

            WorkspaceViewModel second = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
            await using (second.ConfigureAwait(true))
            {
                await second.InitializeAsync().ConfigureAwait(true);
                await second.SelectRoomAsync(draftRoomId).ConfigureAwait(true);

                Assert.Equal("Nháp chưa gửi", second.MessageComposer.ComposerText);
            }
        }
    }

    [Fact]
    public async Task SavedAttachmentPath_PersistedAndRestored()
    {
        FakeFilePickerService picker = new();
        FakeWorkspaceSession session = new(_time);
        await using (session.ConfigureAwait(true))
        {
            Guid attachmentMessageId;
            WorkspaceViewModel first = new(session, new FakeSynchronousUIDispatcher(), _loc, picker, _time);
            await using (first.ConfigureAwait(true))
            {
                await first.InitializeAsync().ConfigureAwait(true);
                picker.NextFiles.Add(new PickedMediaFile
                {
                    FileName = "hop-dong.pdf",
                    ContentType = "application/pdf",
                    Data = [0x25, 0x50, 0x44, 0x46, 0x2D],
                });
                await first.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
                await first.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel sent = first.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                attachmentMessageId = sent.MessageId;
                Assert.NotNull(sent.OpenAttachmentFolderCommand);
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)sent.OpenAttachmentFolderCommand).ExecuteAsync(null).ConfigureAwait(true);
            }

            IReadOnlyDictionary<Guid, string> persisted = await session.LoadSavedAttachmentPathsAsync().ConfigureAwait(true);
            Assert.True(persisted.ContainsKey(attachmentMessageId));

            WorkspaceViewModel second = new(session, new FakeSynchronousUIDispatcher(), _loc, picker, _time);
            await using (second.ConfigureAwait(true))
            {
                await second.InitializeAsync().ConfigureAwait(true);

                MessageEntryViewModel restored = second.MessageTimeline.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .Single(m => m.MessageId == attachmentMessageId);
                Assert.True(restored.IsAttachmentSavedLocally);
            }
        }
    }

    [Fact]
    public async Task AutoRestoreDraftsOff_DeletesPersistedDrafts()
    {
        FakeWorkspaceSession session = new(_time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Guid draftRoomId = vm.Room.ActiveRoomId;
                vm.MessageComposer.ComposerText = "Nháp sẽ bị xoá";
                await vm.SelectRoomAsync(vm.ConversationList.Conversations.First(c => c.RoomId != draftRoomId).RoomId).ConfigureAwait(true);
                _ = Assert.Single(await session.LoadDraftsAsync().ConfigureAwait(true));

                vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = false });

                Assert.Empty(await session.LoadDraftsAsync().ConfigureAwait(true));
            }
        }
    }

    private static ServerAccountDescriptor CreateAccount()
        => new()
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = s_sender,
            DisplayName = "Tôi",
        };

    private static SeedData Seed()
    {
        DateTimeOffset now = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);
        ConversationRoomItem[] rooms =
        [
            new ConversationRoomItem
            {
                RoomId = s_roomA,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-a",
                LastSeq = 2,
                LastActivityAtUtc = now,
            },
            new ConversationRoomItem
            {
                RoomId = s_roomB,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-b",
                LastSeq = 1,
                LastActivityAtUtc = now.AddMinutes(-5),
            },
        ];
        ChatMessageItem[] messages =
        [
            Message(s_roomA, 1, "xin chào", now.AddMinutes(-2)),
            Message(s_roomA, 2, "đã nhận", now.AddMinutes(-1)),
        ];
        return new SeedData(rooms, messages);
    }

    private static ChatMessageItem Message(Guid roomId, long seq, string body, DateTimeOffset at)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = s_sender,
            SenderName = "Đồng nghiệp",
            Body = body,
            CreatedAtUtc = at,
        };

    /// <summary>Session whose cached methods return seeded data and whose network room list is test-controlled.</summary>
    private IWorkspaceSession CreateSession(SeedData seed, Task<IReadOnlyList<ConversationRoomItem>> networkRooms)
    {
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Account.Returns(CreateAccount());

        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(seed.Rooms));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [.. seed.Messages.Where(m => m.RoomId == call.ArgAt<Guid>(0))]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));

        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(networkRooms);
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [.. seed.Messages.Where(m => m.RoomId == call.ArgAt<Guid>(0))]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.QuickReplies.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(Contracts.Common.OpStatus.Ok, [])));
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        return session;
    }

    private sealed record SeedData(IReadOnlyList<ConversationRoomItem> Rooms, IReadOnlyList<ChatMessageItem> Messages);
}
