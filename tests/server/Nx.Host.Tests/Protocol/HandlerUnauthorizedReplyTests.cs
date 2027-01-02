// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Friends;
using Nx.Abstractions.Chat.Labels;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Push;
using Nx.Abstractions.Storage;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Board.S2C;
using Nx.Contracts.Chat.Friends.C2S;
using Nx.Contracts.Chat.Friends.S2C;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Oversee.S2C;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.DataSubjects.S2C;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Privacy.C2S;
using Nx.Contracts.Identity.Privacy.S2C;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Push.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Handlers.Chat;
using Nx.Handlers.Identity;
using Nx.Handlers.Push;
using Nx.Handlers.Session;
using Nx.Handlers.Storage;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests.Protocol;

/// <summary>Pins the Unauthorized reply (status, echoed ids, empty or default payload) of every reply-bearing chat, identity, push and storage handler.</summary>
public sealed class HandlerUnauthorizedReplyTests
{
    private static ulong s_nextConnectionId = 7_000UL;
    private static readonly Guid s_echoed = Guid.CreateVersion7();

    private static readonly Dictionary<string, Func<Task>> s_rows = new(StringComparer.Ordinal)
    {
        ["HandleSyncFriends"] = Row<SyncFriends, SyncFriendsReply>(
            s => new ChatFriendHandlers(s.Of<IFriendshipService>(), NewRegistry()).HandleSyncFriendsAsync,
            x => (x.Status, x.AllowStrangerMessages, x.Friends.Length, x.IncomingRequests.Length, x.OutgoingRequests.Length, x.RoomInvitations.Length),
            (OpStatus.Unauthorized, true, 0, 0, 0, 0)),
        ["HandleSendFriendRequest"] = Row<SendFriendRequest, SendFriendRequestReply>(
            s => new ChatFriendHandlers(s.Of<IFriendshipService>(), NewRegistry()).HandleSendFriendRequestAsync,
            x => (x.Status, x.RequestId, x.AutoAccepted),
            (OpStatus.Unauthorized, Guid.Empty, false),
            static p => { p.TargetMemberId = Guid.CreateVersion7(); p.Greeting = "hi"; }),
        ["HandleSendMessage"] = Row<SendMessage, SendMessageReply>(
            s => new ChatHandlers(s.Of<IRoomMessagingService>(), s.Of<IRoomSyncService>(), NewRegistry()).HandleSendMessageAsync,
            x => (x.Status, x.MessageId, x.RoomSeq, x.CreatedAtUnixMs),
            (OpStatus.Unauthorized, Guid.Empty, 0L, 0L),
            static p => { p.RoomId = s_echoed; p.ClientMessageId = Guid.CreateVersion7(); p.Body = "hello"; }),
        ["HandleSyncRooms"] = Row<SyncRooms, SyncRoomsReply>(
            s => new ChatHandlers(s.Of<IRoomMessagingService>(), s.Of<IRoomSyncService>(), NewRegistry()).HandleSyncRoomsAsync,
            x => (x.Status, x.Rooms.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleSyncRoom"] = Row<SyncRoom, SyncRoomReply>(
            s => new ChatHandlers(s.Of<IRoomMessagingService>(), s.Of<IRoomSyncService>(), NewRegistry()).HandleSyncRoomAsync,
            x => (x.Status, x.HasMore, x.Messages.Length),
            (OpStatus.Unauthorized, false, 0),
            static p => { p.RoomId = s_echoed; p.SinceModSeq = 5; p.Limit = 10; }),
        ["HandleGetRoomHistory"] = Row<GetRoomHistory, GetRoomHistoryReply>(
            s => new ChatHandlers(s.Of<IRoomMessagingService>(), s.Of<IRoomSyncService>(), NewRegistry()).HandleGetRoomHistoryAsync,
            x => (x.Status, x.HasMore, x.Messages.Length),
            (OpStatus.Unauthorized, false, 0),
            static p => { p.RoomId = s_echoed; p.BeforeRoomSeq = 9; p.Limit = 10; }),
        ["HandleSyncConversationLabels"] = Row<SyncConversationLabels, SyncConversationLabelsReply>(
            s => new ChatLabelHandlers(s.Of<IConversationLabelService>(), NewRegistry()).HandleSyncConversationLabelsAsync,
            x => (x.Status, x.Labels.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleUpsertConversationLabel"] = Row<UpsertConversationLabel, UpsertConversationLabelReply>(
            s => new ChatLabelHandlers(s.Of<IConversationLabelService>(), NewRegistry()).HandleUpsertConversationLabelAsync,
            x => (x.Status, x.Label.LabelId, x.Label.Name, x.Label.RoomIds.Length),
            (OpStatus.Unauthorized, Guid.Empty, string.Empty, 0),
            static p => { p.LabelId = Guid.CreateVersion7(); p.Name = "x"; }),
        ["HandleListRoomMembers"] = Row<ListRoomMembers, ListRoomMembersReply>(
            s => new ChatModerationHandlers(s.Of<IRoomModerationService>(), NewRegistry()).HandleListRoomMembersAsync,
            x => (x.Status, x.RoomId, x.Members.Length),
            (OpStatus.Unauthorized, s_echoed, 0),
            static p => p.RoomId = s_echoed),
        ["HandleSearchRoomMessages"] = Row<SearchRoomMessages, SearchRoomMessagesReply>(
            s => new ChatPreferenceHandlers(s.Of<IRoomPreferenceService>(), NewRegistry()).HandleSearchRoomMessagesAsync,
            x => (x.Status, x.RoomId, x.Messages.Length),
            (OpStatus.Unauthorized, s_echoed, 0),
            static p => { p.RoomId = s_echoed; p.Query = "q"; }),
        ["HandleListMutualGroups"] = Row<ListMutualGroups, ListMutualGroupsReply>(
            s => new ChatPreferenceHandlers(s.Of<IRoomPreferenceService>(), NewRegistry()).HandleListMutualGroupsAsync,
            x => (x.Status, x.PeerMemberId, x.Rooms.Length),
            (OpStatus.Unauthorized, s_echoed, 0),
            static p => p.PeerMemberId = s_echoed),
        ["HandleListPublicChannels"] = Row<ListPublicChannels, ListPublicChannelsReply>(
            s => new ChatRoomHandlers(s.Of<IRoomCreationService>(), s.Of<IRoomMembershipService>(), NewRegistry()).HandleListPublicChannelsAsync,
            x => (x.Status, x.Channels.Length, x.HasMore),
            (OpStatus.Unauthorized, 0, false),
            static p => { p.Query = "a"; p.Limit = 10; }),
        ["HandleListRoomBoardItems"] = Row<ListRoomBoardItems, ListRoomBoardItemsReply>(
            s => new ChatBoardHandlers(s.Of<IRoomBoardService>(), NewRegistry()).HandleListRoomBoardItemsAsync,
            x => (x.Status, x.RoomId, x.Items.Length),
            (OpStatus.Unauthorized, s_echoed, 0),
            static p => p.RoomId = s_echoed),
        ["HandleUpsertRoomBoardItem"] = Row<UpsertRoomBoardItem, UpsertRoomBoardItemReply>(
            s => new ChatBoardHandlers(s.Of<IRoomBoardService>(), NewRegistry()).HandleUpsertRoomBoardItemAsync,
            x => (x.Status, x.Item.ItemId, x.Item.Title),
            (OpStatus.Unauthorized, Guid.Empty, string.Empty),
            static p => { p.ItemId = Guid.CreateVersion7(); p.RoomId = Guid.CreateVersion7(); p.Title = "t"; }),
        ["HandleListOverseeRooms"] = Row<ListOverseeRooms, ListOverseeRoomsReply>(
            s => new ChatOverseeHandlers(s.Of<IRoomOverseeService>(), NewRegistry()).HandleListOverseeRoomsAsync,
            x => (x.Status, x.HasMore, x.Rooms.Length),
            (OpStatus.Unauthorized, false, 0),
            static p => p.Limit = 5),
        ["HandleReadOverseeRoomHistory"] = Row<ReadOverseeRoomHistory, ReadOverseeRoomHistoryReply>(
            s => new ChatOverseeHandlers(s.Of<IRoomOverseeService>(), NewRegistry()).HandleReadOverseeRoomHistoryAsync,
            x => (x.Status, x.HasMore, x.Messages.Length),
            (OpStatus.Unauthorized, false, 0),
            static p => { p.RoomId = s_echoed; p.Limit = 5; }),
        ["HandleGetRoomReadStates"] = Row<GetRoomReadStates, GetRoomReadStatesReply>(
            s => new ChatPresenceHandlers(s.Of<IRoomPresenceService>(), NewRegistry()).HandleGetRoomReadStatesAsync,
            x => (x.Status, x.RoomId, x.ReceiptsEnabled, x.IsAggregate, x.MemberIds.Length, x.ReadSeqs.Length),
            (OpStatus.Unauthorized, s_echoed, false, false, 0, 0),
            static p => p.RoomId = s_echoed),
        ["HandleOpenDirectRoom"] = Row<OpenDirectRoom, OpenRoomReply>(
            s => new ChatRoomHandlers(s.Of<IRoomCreationService>(), s.Of<IRoomMembershipService>(), NewRegistry()).HandleOpenDirectRoomAsync,
            x => (x.Status, x.RoomId, x.LastSeq),
            (OpStatus.Unauthorized, Guid.Empty, 0L),
            static p => p.PeerMemberId = Guid.CreateVersion7()),
        ["HandleCreateChannel"] = Row<CreateChannel, OpenRoomReply>(
            s => new ChatRoomHandlers(s.Of<IRoomCreationService>(), s.Of<IRoomMembershipService>(), NewRegistry()).HandleCreateChannelAsync,
            x => (x.Status, x.RoomId, x.LastSeq),
            (OpStatus.Unauthorized, Guid.Empty, 0L),
            static p => p.Name = "general"),
        ["HandleGetLocalDataKeyShare"] = Row<GetLocalDataKeyShare, GetLocalDataKeyShareReply>(
            s => new LocalDataKeyShareHandlers(s.Of<ILocalDataKeyShareService>(), NewRegistry()).HandleGetLocalDataKeyShareAsync,
            x => (x.Status, x.KeyShare.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleListAuditLog"] = Row<ListAuditLog, ListAuditLogReply>(
            s => new AuditLogHandlers(s.Of<IAuditLogService>(), NewRegistry()).HandleListAuditLogAsync,
            x => (x.Status, x.Entries.Length, x.HasMore),
            (OpStatus.Unauthorized, 0, false)),
        ["HandleCreateDataSubjectRequest"] = Row<CreateDataSubjectRequest, CreateDataSubjectRequestReply>(
            s => new DataSubjectHandlers(s.Of<IDataSubjectService>(), NewRegistry()).HandleCreateDataSubjectRequestAsync,
            x => (x.Status, x.RequestId),
            (OpStatus.Unauthorized, Guid.Empty),
            static p => p.Confirmation = "confirm"),
        ["HandleListDataSubjectRequests"] = Row<ListDataSubjectRequests, ListDataSubjectRequestsReply>(
            s => new DataSubjectHandlers(s.Of<IDataSubjectService>(), NewRegistry()).HandleListDataSubjectRequestsAsync,
            x => (x.Status, x.Items.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleGetDataSubjectExportDownload"] = Row<GetDataSubjectExportDownload, GetDataSubjectExportDownloadReply>(
            s => new DataSubjectHandlers(s.Of<IDataSubjectService>(), NewRegistry()).HandleGetDataSubjectExportDownloadAsync,
            x => (x.Status, x.Url),
            (OpStatus.Unauthorized, string.Empty),
            static p => p.RequestId = Guid.CreateVersion7()),
        ["HandleProvisionMember"] = Row<ProvisionMember, ProvisionMemberReply>(
            s => NewMemberAccountHandlers(s.Of<IMemberAccountService>()).HandleProvisionMemberAsync,
            x => (x.Status, x.MemberId),
            (OpStatus.Unauthorized, Guid.Empty),
            static p => FillProvision(p)),
        ["HandleSearchOrganizationMembers"] = Row<SearchOrganizationMembers, SearchOrganizationMembersReply>(
            s => NewMemberAccountHandlers(s.Of<IMemberAccountService>()).HandleSearchOrganizationMembersAsync,
            x => (x.Status, x.Members.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleGetMemberProfile"] = Row<GetMemberProfile, GetMemberProfileReply>(
            s => NewMemberAccountHandlers(s.Of<IMemberAccountService>()).HandleGetMemberProfileAsync,
            x => (x.Status, x.Profile is not null),
            (OpStatus.Unauthorized, true),
            static p => p.TargetMemberId = Guid.CreateVersion7()),
        ["HandleGetMemberPictures"] = Row<GetMemberPictures, GetMemberPicturesReply>(
            s => NewMemberAccountHandlers(s.Of<IMemberAccountService>()).HandleGetMemberPicturesAsync,
            x => (x.Status, x.Pictures.Length),
            (OpStatus.Unauthorized, 0),
            static p => p.MemberIds = [Guid.CreateVersion7()]),
        ["HandleUpdateOwnProfile"] = Row<UpdateOwnProfile, UpdateOwnProfileReply>(
            s => NewMemberAccountHandlers(s.Of<IMemberAccountService>()).HandleUpdateOwnProfileAsync,
            x => (x.Status, x.Profile is not null),
            (OpStatus.Unauthorized, true)),
        ["HandleListMembersForAdmin"] = Row<ListMembersForAdmin, ListMembersForAdminReply>(
            s => new MemberAdminHandlers(s.Of<IMemberAdminService>(), NewRegistry()).HandleListMembersForAdminAsync,
            x => (x.Status, x.Members.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleListMemberDeviceSessions"] = Row<ListMemberDeviceSessions, ListMemberDeviceSessionsReply>(
            s => new MemberAdminHandlers(s.Of<IMemberAdminService>(), NewRegistry()).HandleListMemberDeviceSessionsAsync,
            x => (x.Status, x.Sessions.Length),
            (OpStatus.Unauthorized, 0),
            static p => p.TargetMemberId = Guid.CreateVersion7()),
        ["HandleListOrganizationRoles"] = Row<ListOrganizationRoles, ListOrganizationRolesReply>(
            s => new OrganizationRbacHandlers(s.Of<IOrganizationRbacService>(), NewRegistry()).HandleListOrganizationRolesAsync,
            x => (x.Status, x.Roles.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleUpsertOrganizationRole"] = Row<UpsertOrganizationRole, UpsertOrganizationRoleReply>(
            s => new OrganizationRbacHandlers(s.Of<IOrganizationRbacService>(), NewRegistry()).HandleUpsertOrganizationRoleAsync,
            x => (x.Status, x.RoleId),
            (OpStatus.Unauthorized, Guid.Empty),
            static p => { p.Slug = "custom"; p.DisplayName = "Custom"; }),
        ["HandleGetOrganizationChatSettings"] = Row<GetOrganizationChatSettings, GetOrganizationChatSettingsReply>(
            s => new OrganizationSettingsHandlers(s.Of<IOrganizationSettingsService>(), NewRegistry()).HandleGetOrganizationChatSettingsAsync,
            x => (x.Status, x.ChatReceiptsEnabled),
            (OpStatus.Unauthorized, false)),
        ["HandleListOrganizationUnits"] = Row<ListOrganizationUnits, ListOrganizationUnitsReply>(
            s => new OrganizationUnitHandlers(s.Of<IOrganizationUnitService>(), NewRegistry()).HandleListOrganizationUnitsAsync,
            x => (x.Status, x.Units.Length),
            (OpStatus.Unauthorized, 0)),
        ["HandleUpsertOrganizationUnit"] = Row<UpsertOrganizationUnit, UpsertOrganizationUnitReply>(
            s => new OrganizationUnitHandlers(s.Of<IOrganizationUnitService>(), NewRegistry()).HandleUpsertOrganizationUnitAsync,
            x => (x.Status, x.UnitId, x.RoomId),
            (OpStatus.Unauthorized, Guid.Empty, Guid.Empty),
            static p => { p.UnitId = Guid.CreateVersion7(); p.Name = "Unit"; }),
        ["HandleListOrganizationUnitMembers"] = Row<ListOrganizationUnitMembers, ListOrganizationUnitMembersReply>(
            s => new OrganizationUnitHandlers(s.Of<IOrganizationUnitService>(), NewRegistry()).HandleListOrganizationUnitMembersAsync,
            x => (x.Status, x.MemberIds.Length),
            (OpStatus.Unauthorized, 0),
            static p => p.UnitId = Guid.CreateVersion7()),
        ["HandleSetOrganizationUnitMembers"] = Row<SetOrganizationUnitMembers, SetOrganizationUnitMembersReply>(
            s => new OrganizationUnitHandlers(s.Of<IOrganizationUnitService>(), NewRegistry()).HandleSetOrganizationUnitMembersAsync,
            x => (x.Status, x.Added, x.Removed),
            (OpStatus.Unauthorized, 0, 0),
            static p => { p.UnitId = Guid.CreateVersion7(); p.AddMemberIds = [Guid.CreateVersion7()]; p.RemoveMemberIds = [Guid.CreateVersion7()]; }),
        ["HandleGetPrivacyNoticeStatus"] = Row<GetPrivacyNoticeStatus, GetPrivacyNoticeStatusReply>(
            s => new PrivacyNoticeHandlers(s.Of<IPrivacyNoticeService>(), NewRegistry()).HandleGetPrivacyNoticeStatusAsync,
            x => (x.Status, x.CurrentVersion, x.AcknowledgedVersion),
            (OpStatus.Unauthorized, 0, 0)),
        ["HandleRegisterPushDevice"] = Row<RegisterPushDevice, RegisterPushDeviceReply>(
            s => new PushDeviceHandlers(s.Of<IPushDeviceService>(), NewRegistry()).HandleRegisterPushDeviceAsync,
            x => (x.Status, x.PushDeviceId),
            (OpStatus.Unauthorized, Guid.Empty),
            static p => p.Token = "token"),
        ["HandleRequestObjectUploadTicket"] = Row<RequestObjectUploadTicket, RequestObjectUploadTicketReply>(
            s => new StorageHandlers(s.Of<IStorageService>(), NewRegistry()).HandleRequestObjectUploadTicketAsync,
            x => (x.Status, x.ObjectId, x.SidecarBaseUrl, x.PresignTicket),
            (OpStatus.Unauthorized, Guid.Empty, string.Empty, string.Empty)),
        ["HandleRequestObjectDownloadTicket"] = Row<RequestObjectDownloadTicket, RequestObjectDownloadTicketReply>(
            s => new StorageHandlers(s.Of<IStorageService>(), NewRegistry()).HandleRequestObjectDownloadTicketAsync,
            x => (x.Status, x.SidecarBaseUrl, x.PresignTicket),
            (OpStatus.Unauthorized, string.Empty, string.Empty),
            static p => p.ObjectId = Guid.CreateVersion7()),
    };

    public static TheoryData<string> Handlers
    {
        get
        {
            TheoryData<string> data = [];
            foreach (string name in s_rows.Keys)
            {
                data.Add(name);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Handlers))]
    public Task NoPrincipal_RepliesUnauthorizedWithoutCallingService(string handler) => s_rows[handler]();

    [Fact]
    public async Task HandleProvisionMember_AuthenticatedInvalidPacket_RepliesInvalidWithoutCallingService()
    {
        RealtimeTestKit kit = new();
        TestConnection caller = kit.Connect(RealtimeIds.NewOrganization(), RealtimeIds.NewMember());
        IMemberAccountService svc = Substitute.For<IMemberAccountService>();
        MemberAccountHandlers handlers = new(svc, kit.Registry, kit.Publisher);

        (OpStatus status, Guid memberId) = await RunAsync<ProvisionMember, ProvisionMemberReply, (OpStatus, Guid)>(
            static p =>
            {
                FillProvision(p);
                p.RoleGrants = [new RoleGrantWire { Slug = "member", ExpiresAtUnixMs = -1 }];
            },
            handlers.HandleProvisionMemberAsync,
            x => (x.Status, x.MemberId),
            caller.Connection);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(Guid.Empty, memberId);
        Assert.Empty(svc.ReceivedCalls());
    }

    private static Func<Task> Row<TRequest, TReply>(
        Func<Mocks, Func<IPacketContext<TRequest>, ValueTask>> handler,
        Func<TReply, object> project,
        object expected,
        Action<TRequest>? configure = null)
        where TRequest : class, IPacket, IDisposable, new()
        where TReply : class, IPacket
        => async () =>
        {
            Mocks mocks = new();

            object reply = await RunAsync(configure ?? (static _ => { }), handler(mocks), project).ConfigureAwait(false);

            Assert.Equal(expected, reply);
            Assert.All(mocks.Created, static service => Assert.Empty(service.ReceivedCalls()));
        };

    private static void FillProvision(ProvisionMember packet)
    {
        packet.Email = "a@example.test";
        packet.DisplayName = "A";
        packet.InitialPassword = "pw";
    }

    private static ConnectionRegistry NewRegistry() => new RealtimeTestKit().Registry;

    private static MemberAccountHandlers NewMemberAccountHandlers(IMemberAccountService members)
    {
        RealtimeTestKit kit = new();
        return new MemberAccountHandlers(members, kit.Registry, kit.Publisher);
    }

    private static async Task<TOut> RunAsync<TRequest, TReply, TOut>(
        Action<TRequest> configure,
        Func<IPacketContext<TRequest>, ValueTask> handle,
        Func<TReply, TOut> project,
        IConnection? connection = null)
        where TRequest : class, IPacket, IDisposable, new()
        where TReply : class, IPacket
    {
        using TRequest packet = new();
        configure(packet);
        IConnection anonymous = connection ?? Substitute.For<IConnection>();
        if (connection is null)
        {
            _ = anonymous.ConnectionId.Returns(Interlocked.Increment(ref s_nextConnectionId));
        }

        TOut? captured = default;
        bool replied = false;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        sender.When(x => x.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()))
            .Do(ci =>
            {
                captured = project((TReply)ci.Arg<IPacket>());
                replied = true;
            });
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(ValueTask.CompletedTask);
#pragma warning restore CA2012

        IPacketContext<TRequest> context = Substitute.For<IPacketContext<TRequest>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(anonymous);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(packet);

        await handle(context).ConfigureAwait(false);

        Assert.True(replied, "handler did not reply");
        return captured!;
    }

    private sealed class Mocks
    {
        public List<object> Created { get; } = [];

        public T Of<T>()
            where T : class
        {
            T service = Substitute.For<T>();
            this.Created.Add(service);
            return service;
        }
    }
}
