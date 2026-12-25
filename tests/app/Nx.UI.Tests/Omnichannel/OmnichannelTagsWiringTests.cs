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
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;
using Nx.UI.Tests.Fixtures;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Shared fixtures for the omnichannel tag, quick-reply and contact wiring tests.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
internal sealed class ChannelSessionFixture : IAsyncDisposable
{
    public static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-00000000f100");
    public static readonly Guid RoomA = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    public static readonly Guid RoomB = Guid.Parse("01930000-0000-7000-8000-00000000f202");
    public static readonly Guid ContactA = Guid.Parse("01930000-0000-7000-8000-00000000f301");

    private Action<IReadOnlyList<TagSnapshot>>? _tags;
    private Action<QuickReplyScope>? _quickReplies;
    private Action<ChannelContactSnapshot>? _contact;
    private Action<string[]>? _permissions;
    private Action<ConversationSnapshot>? _conversation;

    private ChannelSessionFixture(string[] permissions)
    {
        this.Socket = Substitute.For<ISocketSession>();
        _ = this.Socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Conversations.SubscribeConversationChanges(Arg.Do<Action<ConversationSnapshot>>(cb => _conversation = cb)).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Tags.SubscribeTagsChanged(Arg.Do<Action<IReadOnlyList<TagSnapshot>>>(cb => _tags = cb)).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.QuickReplies.SubscribeQuickRepliesChanged(Arg.Do<Action<QuickReplyScope>>(cb => _quickReplies = cb)).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.ChannelContacts.SubscribeChannelContactChanged(Arg.Do<Action<ChannelContactSnapshot>>(cb => _contact = cb)).Returns(Substitute.For<IDisposable>());
        _ = this.Socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => _permissions = cb)).Returns(Substitute.For<IDisposable>());

        this.Session = new SocketWorkspaceSession(
            new ServerAccountDescriptor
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
                MemberId = Me,
                DisplayName = "Tôi",
                EffectivePermissions = new HashSet<string>(permissions),
            },
            this.Socket,
            localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef"));
    }

    public ISocketSession Socket { get; }

    public SocketWorkspaceSession Session { get; }

    public static ChannelSessionFixture Create(params string[] permissions) => new(permissions);

    public static ConversationSnapshot Conv(Guid id, Guid contactId, params Guid[] tagIds)
        => new(
            id,
            Guid.NewGuid(),
            ChannelKind.ZaloPersonal,
            contactId,
            "Khách",
            Guid.Empty,
            3,
            0,
            0,
            1_700_000_000_000,
            "preview",
            [],
            tagIds);

    public void PushConversation(ConversationSnapshot snapshot) => _conversation!(snapshot);

    public void PushTags(params TagSnapshot[] tags) => _tags!(tags);

    public void PushQuickReplies(QuickReplyScope scope) => _quickReplies!(scope);

    public void PushContact(ChannelContactSnapshot contact) => _contact!(contact);

    public void PushPermissions(params string[] nodes) => _permissions!(nodes);

    public ValueTask DisposeAsync() => this.Session.DisposeAsync();
}

/// <summary>Builds a <see cref="WorkspaceViewModel"/> over a substituted <see cref="IWorkspaceSession"/> with one omnichannel room.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed by the caller.")]
internal static class ChannelVmFixture
{
    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    public static readonly Guid Contact = Guid.Parse("01930000-0000-7000-8000-00000000e301");

    public static IWorkspaceSession CreateSession(
        OmnichannelPermissionSet permissions,
        IReadOnlyList<QuickReplyTemplate>? replies = null,
        IReadOnlyList<ConversationLabelItem>? labels = null,
        IReadOnlyList<Guid>? assignees = null,
        bool withConnection = false)
    {
        ConversationRoomItem room = new()
        {
            RoomId = Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Lan",
            CustomerHandle = "0901234567",
            ChannelContactId = Contact,
            AssigneeMemberIds = assignees ?? [],
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

        IWorkspaceSession session = withConnection
            ? (IWorkspaceSession)Substitute.For(
                [typeof(IWorkspaceSession), typeof(IRoomHistoryWorkspaceSession), typeof(IMemberNameWorkspaceSession), typeof(ISessionConnectionWorkspaceSession)],
                [])
            : Substitute.For<IWorkspaceSession, IRoomHistoryWorkspaceSession, IMemberNameWorkspaceSession>();
        IMemberNameWorkspaceSession names = (IMemberNameWorkspaceSession)session;
        _ = names.WithMemberName(Arg.Any<ConversationRoomItem>()).Returns(static call => call.Arg<ConversationRoomItem>());
        _ = names.WithMemberName(Arg.Any<ChatMessageItem>()).Returns(static call => call.Arg<ChatMessageItem>());
        _ = names.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(static call => call.Arg<ConversationMemberItem>());
        _ = session.Account.Returns(new ServerAccountDescriptor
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
            MemberId = ChannelSessionFixture.Me,
            DisplayName = "Tôi",
        });
        _ = session.OmnichannelPermissions.Returns(permissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        DirectoryStub.Answers(session, []);
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, replies ?? [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(labels ?? []));
        _ = session.LoadOmnichannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, "0901234567")));
        return session;
    }

    public static async Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, LocalizationService loc)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(Room).ConfigureAwait(true);
        return vm;
    }
}

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class OmnichannelTagsWiringTests
{
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000f401");

    [Fact]
    public async Task RenamingACustomer_SetsTheName_AndAnEmptyNameIsSentOnlyWhenThereIsNone()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Guid room = ChannelSessionFixture.RoomA;

            // The stored copy: what a save changes, and what the next start shows.
            async Task<ConversationRoomItem> StoredAsync()
                => (await f.Session.LoadCachedRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == room);

            Assert.Equal(OpStatus.Invalid, await f.Session.UpdateOmnichannelCustomerInfoAsync(room, " ", "0901234567").ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await f.Session.UpdateOmnichannelCustomerInfoAsync(room, "Lan Anh", "0901234567").ConfigureAwait(true));
            Assert.Equal("Lan Anh", (await StoredAsync().ConfigureAwait(true)).ContactName);

            // As after an erasure: the title stays, the name is gone.
            f.PushContact(new ChannelContactSnapshot(ChannelSessionFixture.ContactA, string.Empty, string.Empty, Guid.Empty, [room], 1));
            string title = (await StoredAsync().ConfigureAwait(true)).Title;
            Assert.Equal(OpStatus.Ok, await f.Session.UpdateOmnichannelCustomerInfoAsync(room, string.Empty, "0901234567").ConfigureAwait(true));
            Assert.Equal(title, (await StoredAsync().ConfigureAwait(true)).Title);
            Assert.Equal(string.Empty, (await StoredAsync().ConfigureAwait(true)).ContactName);
            _ = await f.Socket.ChannelContacts.Received(1)
                .UpdateChannelContactAsync(ChannelSessionFixture.ContactA, string.Empty, "0901234567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadLabels_CallsListTagsOnceAndMapsColorAndRoomIds()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>())
                .Returns(new ListTagsOutcome(OpStatus.Ok, [new TagSnapshot(s_tag, "VIP", 0xFF1E88E5, 2, false)]));
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA, s_tag));

            IReadOnlyList<ConversationLabelItem> labels = await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);

            _ = await f.Socket.Tags.Received(1).ListTagsAsync(true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            ConversationLabelItem label = Assert.Single(labels);
            Assert.Equal(s_tag, label.LabelId);
            Assert.Equal("VIP", label.Name);
            Assert.Equal(3, label.ColorIndex);
            Assert.Equal(ChannelSessionFixture.RoomA, Assert.Single(label.RoomIds));
        }
    }

    [Fact]
    public async Task LoadLabels_WithoutRead_NeverCallsServer()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationLabelItem> labels = await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);

            Assert.Empty(labels);
            _ = await f.Socket.Tags.DidNotReceive().ListTagsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpsertLabel_Success_SendsUpsertTagThenBulkTagWithDiff()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomB, ChannelSessionFixture.ContactA, s_tag));
            _ = f.Socket.Tags.UpsertTagAsync(s_tag, "VIP", 0xFF1E88E5, Arg.Any<CancellationToken>())
                .Returns(new UpsertTagOutcome(OpStatus.Ok, s_tag));
            _ = f.Socket.Tags.BulkTagConversationsAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);

            // RoomB currently has the tag, RoomA does not: target = {RoomA}.
            (OpStatus status, ConversationLabelItem? label) = await f.Session
                .UpsertOmnichannelLabelAsync(s_tag, "VIP", 3, 0, [ChannelSessionFixture.RoomA])
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(label);
            _ = await f.Socket.Tags.Received(1).UpsertTagAsync(s_tag, "VIP", 0xFF1E88E5, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.Tags.Received(1).BulkTagConversationsAsync(
                Arg.Is<IReadOnlyList<Guid>>(c => c.SequenceEqual(new[] { ChannelSessionFixture.RoomA })),
                Arg.Is<IReadOnlyList<Guid>>(a => a.SequenceEqual(new[] { s_tag })),
                Arg.Is<IReadOnlyList<Guid>>(r => r.Count == 0),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.Tags.Received(1).BulkTagConversationsAsync(
                Arg.Is<IReadOnlyList<Guid>>(c => c.SequenceEqual(new[] { ChannelSessionFixture.RoomB })),
                Arg.Is<IReadOnlyList<Guid>>(a => a.Count == 0),
                Arg.Is<IReadOnlyList<Guid>>(r => r.SequenceEqual(new[] { s_tag })),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpsertLabel_BulkFailsAfterCreate_ReturnsCreatedTagAndRetryUsesItsId()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Handle, OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.Tags.UpsertTagAsync(Arg.Any<Guid>(), "VIP", Arg.Any<uint>(), Arg.Any<CancellationToken>())
                .Returns(new UpsertTagOutcome(OpStatus.Ok, s_tag));
            _ = f.Socket.Tags.BulkTagConversationsAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Fault, OpStatus.Ok);

            (OpStatus status, ConversationLabelItem? label) = await f.Session
                .UpsertOmnichannelLabelAsync(Guid.Empty, "VIP", 0, 0, [ChannelSessionFixture.RoomA]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Fault, status);
            Assert.Equal(s_tag, label?.LabelId);

            (OpStatus retry, _) = await f.Session
                .UpsertOmnichannelLabelAsync(label!.LabelId, "VIP", 0, 0, [ChannelSessionFixture.RoomA]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, retry);
            _ = await f.Socket.Tags.Received(1).UpsertTagAsync(s_tag, "VIP", Arg.Any<uint>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SaveLabel_PartialCreate_RetryUpdatesSameTag()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        ConversationLabelItem created = new() { LabelId = s_tag, Name = "VIP", ColorIndex = 0 };
        _ = session.UpsertOmnichannelLabelAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<byte>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Fault, created)),
                Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, created)));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.ConversationList.OmnichannelLabels.DraftName = "VIP";
            await vm.ConversationList.OmnichannelLabels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.ConversationList.OmnichannelLabels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received(1).UpsertOmnichannelLabelAsync(
                Guid.Empty, "VIP", Arg.Any<byte>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.Received(1).UpsertOmnichannelLabelAsync(
                s_tag, "VIP", Arg.Any<byte>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.Conflict)]
    [InlineData(OpStatus.Invalid)]
    public async Task UpsertLabel_ServerRefuses_PassesStatusThroughAndSendsNoBulk(OpStatus refusal)
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Handle, OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Tags.UpsertTagAsync(Guid.Empty, "VIP", Arg.Any<uint>(), Arg.Any<CancellationToken>())
                .Returns(new UpsertTagOutcome(refusal, Guid.Empty));

            (OpStatus status, ConversationLabelItem? label) = await f.Session
                .UpsertOmnichannelLabelAsync(Guid.Empty, "VIP", 0, 0, [ChannelSessionFixture.RoomA])
                .ConfigureAwait(true);

            Assert.Equal(refusal, status);
            Assert.Null(label);
            _ = await f.Socket.Tags.DidNotReceive().BulkTagConversationsAsync(
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpsertLabel_SocketThrows_MapsToFault()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Tags.UpsertTagAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new InvalidOperationException("boom"));

            (OpStatus status, _) = await f.Session.UpsertOmnichannelLabelAsync(Guid.Empty, "VIP", 0, 0, []).ConfigureAwait(true);

            Assert.Equal(OpStatus.Fault, status);
        }
    }

    [Fact]
    public async Task DeleteLabel_SendsArchiveTagTrue()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Tags.ArchiveTagAsync(s_tag, true, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = await f.Session.DeleteOmnichannelLabelAsync(s_tag).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await f.Socket.Tags.Received(1).ArchiveTagAsync(s_tag, true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetRoomLabels_SendsFullReplaceAndUpdatesLabels()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>())
                .Returns(new ListTagsOutcome(OpStatus.Ok, [new TagSnapshot(s_tag, "VIP", 0xFFE53935, 0, false)]));
            _ = f.Socket.Tags.SetConversationTagsAsync(ChannelSessionFixture.RoomA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);
            _ = await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);

            OpStatus status = await f.Session.SetOmnichannelRoomLabelsAsync(ChannelSessionFixture.RoomA, [s_tag]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await f.Socket.Tags.Received(1).SetConversationTagsAsync(
                ChannelSessionFixture.RoomA,
                Arg.Is<IReadOnlyList<Guid>>(t => t.SequenceEqual(new[] { s_tag })),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
            ConversationLabelItem label = Assert.Single(await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true));
            Assert.Contains(ChannelSessionFixture.RoomA, label.RoomIds);
        }
    }

    [Fact]
    public async Task SetOmnichannelRoomLabels_OverFiftyTags_ReturnsInvalid_AndNeverCallsTheSocket()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.Tags.SetConversationTagsAsync(ChannelSessionFixture.RoomA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);

            Guid[] fifty = [.. Enumerable.Range(0, 50).Select(static _ => Guid.CreateVersion7())];
            Assert.Equal(OpStatus.Ok, await f.Session.SetOmnichannelRoomLabelsAsync(ChannelSessionFixture.RoomA, fifty).ConfigureAwait(true));
            _ = await f.Socket.Tags.Received(1).SetConversationTagsAsync(ChannelSessionFixture.RoomA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            Guid[] fiftyOne = [.. fifty, Guid.CreateVersion7()];
            Assert.Equal(OpStatus.Invalid, await f.Session.SetOmnichannelRoomLabelsAsync(ChannelSessionFixture.RoomA, fiftyOne).ConfigureAwait(true));
            _ = await f.Socket.Tags.Received(1).SetConversationTagsAsync(ChannelSessionFixture.RoomA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task NoHandle_SetRoomLabelsAndBulkNeverCallServer()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Assign);
        await using (f.ConfigureAwait(true))
        {
            Assert.Equal(OpStatus.Forbidden, await f.Session.SetOmnichannelRoomLabelsAsync(ChannelSessionFixture.RoomA, [s_tag]).ConfigureAwait(true));
            (OpStatus status, _) = await f.Session
                .UpsertOmnichannelLabelAsync(s_tag, "VIP", 0, 0, [ChannelSessionFixture.RoomA])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, status);
            _ = await f.Socket.Tags.DidNotReceive().SetConversationTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.Tags.DidNotReceive().UpsertTagAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TagsChangedEvent_RaisesLabelsChanged_AndArchivedTagsDisappear()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            List<IReadOnlyList<ConversationLabelItem>> raised = [];
            f.Session.OmnichannelLabelsChanged += raised.Add;

            f.PushTags(new TagSnapshot(s_tag, "VIP", 0xFF00BFA5, 0, false));
            Assert.Equal(2, Assert.Single(raised[^1]).ColorIndex);

            f.PushTags(new TagSnapshot(s_tag, "VIP", 0xFF00BFA5, 0, true));
            Assert.Empty(raised[^1]);
            Assert.Equal(2, raised.Count);
        }
    }

    [Fact]
    public async Task ConversationPush_WithTagIds_ReachesLabels_AndAnEmptyPushRemovesThem()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>())
                .Returns(new ListTagsOutcome(OpStatus.Ok, [new TagSnapshot(s_tag, "VIP", 0xFFE53935, 0, false)]));
            _ = await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true);

            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA, s_tag));
            Assert.Contains(ChannelSessionFixture.RoomA, Assert.Single(await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true)).RoomIds);

            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Assert.Empty(Assert.Single(await f.Session.LoadOmnichannelLabelsAsync().ConfigureAwait(true)).RoomIds);
        }
    }

    [Fact]
    public async Task ToggleRoomLabel_ServerFails_RevertsIsAssigned()
    {
        LocalizationService loc = new();
        ConversationLabelItem label = new() { LabelId = s_tag, Name = "VIP", ColorIndex = 1, RoomIds = [] };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, labels: [label]);
        _ = session.SetOmnichannelRoomLabelsAsync(ChannelVmFixture.Room, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Fault));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            QuickLabelAssignmentItemViewModel item = Assert.Single(vm.Room.QuickLabels.Items);
            Assert.False(item.IsAssigned);

            await item.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(item.IsAssigned);
            Assert.Equal(loc.OmnichannelErrorGeneric, vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    [Fact]
    public async Task ToggleRoomLabel_Success_KeepsAssignment()
    {
        LocalizationService loc = new();
        ConversationLabelItem label = new() { LabelId = s_tag, Name = "VIP", ColorIndex = 1, RoomIds = [] };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, labels: [label]);
        _ = session.SetOmnichannelRoomLabelsAsync(ChannelVmFixture.Room, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            QuickLabelAssignmentItemViewModel item = Assert.Single(vm.Room.QuickLabels.Items);
            await item.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(item.IsAssigned);
            Assert.False(vm.CustomerInfo.HasOmnichannelError);
        }
    }

    [Fact]
    public async Task NoHandlePermission_ToggleRoomLabelNeverCallsServer()
    {
        LocalizationService loc = new();
        ConversationLabelItem label = new() { LabelId = s_tag, Name = "VIP", ColorIndex = 1, RoomIds = [] };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read), labels: [label]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            QuickLabelAssignmentItemViewModel item = Assert.Single(vm.Room.QuickLabels.Items);

            await item.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(item.IsAssigned);
            Assert.Equal(loc.OmnichannelErrorNoPermission, vm.CustomerInfo.OmnichannelErrorText);
            _ = await session.DidNotReceive().SetOmnichannelRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task NoAssignPermission_HidesLabelManagerAndNeverCallsUpsertTag()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.CanAssignOmnichannel);
            Assert.False(vm.ConversationList.OmnichannelLabels.CanManage);

            vm.ConversationList.OmnichannelLabels.DraftName = "VIP";
            await vm.ConversationList.OmnichannelLabels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.DidNotReceive().UpsertOmnichannelLabelAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<byte>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ManageLabelsEntryButton_VisibleOnlyWithAssign()
    {
        IWorkspaceSession denied = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(denied, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.Navigation.IsOmnichannelSection);
            Assert.False(vm.ConversationList.ActiveLabels.CanManage);

            denied.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.All);

            Assert.True(vm.ConversationList.ActiveLabels.CanManage);
        }
    }

    [Fact]
    public async Task EmptyPermissionSet_FailsClosed()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Empty);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            Assert.False(vm.CustomerInfo.CanAssignOmnichannel);
            Assert.False(vm.CustomerInfo.CanManageSharedQuickReplies);
            Assert.False(vm.CustomerInfo.CanEditCustomerInfo);
            Assert.False(vm.ConversationList.OmnichannelLabels.CanManage);
        }
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "OmnichannelErrorTagDuplicate")]
    [InlineData(OpStatus.Invalid, "OmnichannelErrorTagInvalid")]
    [InlineData(OpStatus.Forbidden, "OmnichannelErrorNoPermission")]
    [InlineData(OpStatus.Fault, "OmnichannelErrorGeneric")]
    public async Task SaveLabel_ServerRefuses_ShowsMappedNeutralError(OpStatus status, string expectedKey)
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.UpsertOmnichannelLabelAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<byte>(), Arg.Any<int>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, ConversationLabelItem?)>((status, null)));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.ConversationList.OmnichannelLabels.DraftName = "VIP";
            await vm.ConversationList.OmnichannelLabels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(loc.Get(expectedKey), vm.ConversationList.OmnichannelLabels.ValidationError);
        }
    }

    [Fact]
    public async Task DeleteLabel_ServerFails_RestoresItemAndShowsError()
    {
        LocalizationService loc = new();
        ConversationLabelItem label = new() { LabelId = s_tag, Name = "VIP", ColorIndex = 1, RoomIds = [] };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, labels: [label]);
        _ = session.DeleteOmnichannelLabelAsync(s_tag, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Fault));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            ConversationLabelOptionViewModel option = Assert.Single(vm.ConversationList.OmnichannelLabels.Items);

            await option.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Same(option, Assert.Single(vm.ConversationList.OmnichannelLabels.Items));
            Assert.Equal(loc.OmnichannelErrorGeneric, vm.ConversationList.OmnichannelLabels.ActionError);
        }
    }

    [Fact]
    public async Task LabelsChangedEvent_UpdatesOrganizationLabels()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Empty(vm.ConversationList.OmnichannelLabels.Items);

            IReadOnlyList<ConversationLabelItem> pushed = [new ConversationLabelItem { LabelId = s_tag, Name = "VIP", ColorIndex = 2 }];
            session.OmnichannelLabelsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(pushed);

            Assert.Equal("VIP", Assert.Single(vm.ConversationList.OmnichannelLabels.Items).Name);
        }
    }
}
