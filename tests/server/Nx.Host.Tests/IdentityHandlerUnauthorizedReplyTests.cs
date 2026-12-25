// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Push;
using Nx.Abstractions.Storage;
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
using Nx.Handlers.Identity;
using Nx.Handlers.Push;
using Nx.Handlers.Session;
using Nx.Handlers.Storage;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Pins the Unauthorized reply (status and default payload) of every reply-bearing identity, push and storage handler.</summary>
public sealed class IdentityHandlerUnauthorizedReplyTests
{
    private static ulong s_nextConnectionId = 9_000UL;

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

    private static void AssertNoServiceCalls(params object[] services)
    {
        foreach (object service in services)
        {
            Assert.Empty(service.ReceivedCalls());
        }
    }

    [Fact]
    public async Task HandleGetLocalDataKeyShare_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        ILocalDataKeyShareService svc = Substitute.For<ILocalDataKeyShareService>();
        LocalDataKeyShareHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int length) = await RunAsync<GetLocalDataKeyShare, GetLocalDataKeyShareReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleGetLocalDataKeyShareAsync,
            x => (x.Status, x.KeyShare.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, length);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListAuditLog_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IAuditLogService svc = Substitute.For<IAuditLogService>();
        AuditLogHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int entries, bool hasMore) = await RunAsync<ListAuditLog, ListAuditLogReply, (OpStatus, int, bool)>(
            static _ => { }, handlers.HandleListAuditLogAsync,
            x => (x.Status, x.Entries.Length, x.HasMore));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, entries);
        Assert.False(hasMore);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleCreateDataSubjectRequest_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IDataSubjectService svc = Substitute.For<IDataSubjectService>();
        DataSubjectHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid requestId) = await RunAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (OpStatus, Guid)>(
            static p => p.Confirmation = "confirm", handlers.HandleCreateDataSubjectRequestAsync,
            x => (x.Status, x.RequestId));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, requestId);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListDataSubjectRequests_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IDataSubjectService svc = Substitute.For<IDataSubjectService>();
        DataSubjectHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int items) = await RunAsync<ListDataSubjectRequests, ListDataSubjectRequestsReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleListDataSubjectRequestsAsync,
            x => (x.Status, x.Items.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, items);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleGetDataSubjectExportDownload_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IDataSubjectService svc = Substitute.For<IDataSubjectService>();
        DataSubjectHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, string url, long expires, string fileName) = await RunAsync<GetDataSubjectExportDownload, GetDataSubjectExportDownloadReply, (OpStatus, string, long, string)>(
            static p => p.RequestId = Guid.CreateVersion7(), handlers.HandleGetDataSubjectExportDownloadAsync,
            x => (x.Status, x.Url, x.ExpiresAtUnixMs, x.FileName));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(string.Empty, url);
        Assert.Equal(0L, expires);
        Assert.Equal(string.Empty, fileName);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleProvisionMember_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAccountService svc = Substitute.For<IMemberAccountService>();
        MemberAccountHandlers handlers = NewMemberAccountHandlers(svc);

        (OpStatus status, Guid memberId) = await RunAsync<ProvisionMember, ProvisionMemberReply, (OpStatus, Guid)>(
            static p =>
            {
                p.Email = "a@example.test";
                p.DisplayName = "A";
                p.InitialPassword = "pw";
            },
            handlers.HandleProvisionMemberAsync,
            x => (x.Status, x.MemberId));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, memberId);
        AssertNoServiceCalls(svc);
    }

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
                p.Email = "a@example.test";
                p.DisplayName = "A";
                p.InitialPassword = "pw";
                p.RoleGrants = [new RoleGrantWire { Slug = "member", ExpiresAtUnixMs = -1 }];
            },
            handlers.HandleProvisionMemberAsync,
            x => (x.Status, x.MemberId),
            caller.Connection);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(Guid.Empty, memberId);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleSearchOrganizationMembers_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAccountService svc = Substitute.For<IMemberAccountService>();
        MemberAccountHandlers handlers = NewMemberAccountHandlers(svc);

        (OpStatus status, int members) = await RunAsync<SearchOrganizationMembers, SearchOrganizationMembersReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleSearchOrganizationMembersAsync,
            x => (x.Status, x.Members.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, members);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleGetMemberProfile_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAccountService svc = Substitute.For<IMemberAccountService>();
        MemberAccountHandlers handlers = NewMemberAccountHandlers(svc);

        (OpStatus status, bool hasProfile) = await RunAsync<GetMemberProfile, GetMemberProfileReply, (OpStatus, bool)>(
            static p => p.TargetMemberId = Guid.CreateVersion7(), handlers.HandleGetMemberProfileAsync,
            x => (x.Status, x.Profile is not null));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.True(hasProfile);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleUpdateOwnProfile_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAccountService svc = Substitute.For<IMemberAccountService>();
        MemberAccountHandlers handlers = NewMemberAccountHandlers(svc);

        (OpStatus status, bool hasProfile) = await RunAsync<UpdateOwnProfile, UpdateOwnProfileReply, (OpStatus, bool)>(
            static _ => { }, handlers.HandleUpdateOwnProfileAsync,
            x => (x.Status, x.Profile is not null));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.True(hasProfile);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListMembersForAdmin_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAdminService svc = Substitute.For<IMemberAdminService>();
        MemberAdminHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int members) = await RunAsync<ListMembersForAdmin, ListMembersForAdminReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleListMembersForAdminAsync,
            x => (x.Status, x.Members.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, members);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListMemberDeviceSessions_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IMemberAdminService svc = Substitute.For<IMemberAdminService>();
        MemberAdminHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int sessions) = await RunAsync<ListMemberDeviceSessions, ListMemberDeviceSessionsReply, (OpStatus, int)>(
            static p => p.TargetMemberId = Guid.CreateVersion7(), handlers.HandleListMemberDeviceSessionsAsync,
            x => (x.Status, x.Sessions.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, sessions);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListOrganizationRoles_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationRbacService svc = Substitute.For<IOrganizationRbacService>();
        OrganizationRbacHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int roles) = await RunAsync<ListOrganizationRoles, ListOrganizationRolesReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleListOrganizationRolesAsync,
            x => (x.Status, x.Roles.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, roles);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleUpsertOrganizationRole_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationRbacService svc = Substitute.For<IOrganizationRbacService>();
        OrganizationRbacHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid roleId) = await RunAsync<UpsertOrganizationRole, UpsertOrganizationRoleReply, (OpStatus, Guid)>(
            static p =>
            {
                p.Slug = "custom";
                p.DisplayName = "Custom";
            },
            handlers.HandleUpsertOrganizationRoleAsync,
            x => (x.Status, x.RoleId));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, roleId);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleGetOrganizationChatSettings_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationSettingsService svc = Substitute.For<IOrganizationSettingsService>();
        OrganizationSettingsHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, bool enabled) = await RunAsync<GetOrganizationChatSettings, GetOrganizationChatSettingsReply, (OpStatus, bool)>(
            static _ => { }, handlers.HandleGetOrganizationChatSettingsAsync,
            x => (x.Status, x.ChatReceiptsEnabled));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.False(enabled);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListOrganizationUnits_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationUnitService svc = Substitute.For<IOrganizationUnitService>();
        OrganizationUnitHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int units) = await RunAsync<ListOrganizationUnits, ListOrganizationUnitsReply, (OpStatus, int)>(
            static _ => { }, handlers.HandleListOrganizationUnitsAsync,
            x => (x.Status, x.Units.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, units);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleUpsertOrganizationUnit_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationUnitService svc = Substitute.For<IOrganizationUnitService>();
        OrganizationUnitHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid unitId, Guid roomId) = await RunAsync<UpsertOrganizationUnit, UpsertOrganizationUnitReply, (OpStatus, Guid, Guid)>(
            static p =>
            {
                p.UnitId = Guid.CreateVersion7();
                p.Name = "Unit";
            },
            handlers.HandleUpsertOrganizationUnitAsync,
            x => (x.Status, x.UnitId, x.RoomId));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, unitId);
        Assert.Equal(Guid.Empty, roomId);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleListOrganizationUnitMembers_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationUnitService svc = Substitute.For<IOrganizationUnitService>();
        OrganizationUnitHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int memberIds) = await RunAsync<ListOrganizationUnitMembers, ListOrganizationUnitMembersReply, (OpStatus, int)>(
            static p => p.UnitId = Guid.CreateVersion7(), handlers.HandleListOrganizationUnitMembersAsync,
            x => (x.Status, x.MemberIds.Length));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, memberIds);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleSetOrganizationUnitMembers_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IOrganizationUnitService svc = Substitute.For<IOrganizationUnitService>();
        OrganizationUnitHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int added, int removed) = await RunAsync<SetOrganizationUnitMembers, SetOrganizationUnitMembersReply, (OpStatus, int, int)>(
            static p =>
            {
                p.UnitId = Guid.CreateVersion7();
                p.AddMemberIds = [Guid.CreateVersion7()];
                p.RemoveMemberIds = [Guid.CreateVersion7()];
            },
            handlers.HandleSetOrganizationUnitMembersAsync,
            x => (x.Status, x.Added, x.Removed));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleGetPrivacyNoticeStatus_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IPrivacyNoticeService svc = Substitute.For<IPrivacyNoticeService>();
        PrivacyNoticeHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, int current, int acknowledged, long at) = await RunAsync<GetPrivacyNoticeStatus, GetPrivacyNoticeStatusReply, (OpStatus, int, int, long)>(
            static _ => { }, handlers.HandleGetPrivacyNoticeStatusAsync,
            x => (x.Status, x.CurrentVersion, x.AcknowledgedVersion, x.AcknowledgedAtUnixMs));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(0, current);
        Assert.Equal(0, acknowledged);
        Assert.Equal(0L, at);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleRegisterPushDevice_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IPushDeviceService svc = Substitute.For<IPushDeviceService>();
        PushDeviceHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid pushDeviceId) = await RunAsync<RegisterPushDevice, RegisterPushDeviceReply, (OpStatus, Guid)>(
            static p => p.Token = "token", handlers.HandleRegisterPushDeviceAsync,
            x => (x.Status, x.PushDeviceId));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, pushDeviceId);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleRequestObjectUpload_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IStorageService svc = Substitute.For<IStorageService>();
        StorageHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid objectId, string baseUrl, string ticket, long expires) = await RunAsync<RequestObjectUpload, RequestObjectUploadReply, (OpStatus, Guid, string, string, long)>(
            static _ => { }, handlers.HandleRequestObjectUploadAsync,
            x => (x.Status, x.ObjectId, x.SidecarBaseUrl, x.PresignTicket, x.ExpiresAtUnixMs));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, objectId);
        Assert.Equal(string.Empty, baseUrl);
        Assert.Equal(string.Empty, ticket);
        Assert.Equal(0L, expires);
        AssertNoServiceCalls(svc);
    }

    [Fact]
    public async Task HandleRequestObjectDownload_NoPrincipal_RepliesUnauthorizedWithoutCallingService()
    {
        IStorageService svc = Substitute.For<IStorageService>();
        StorageHandlers handlers = new(svc, NewRegistry());

        (OpStatus status, Guid objectId, string baseUrl, string ticket, string fileName, string contentType, long size, long expires) =
            await RunAsync<RequestObjectDownload, RequestObjectDownloadReply, (OpStatus, Guid, string, string, string, string, long, long)>(
                static p => p.ObjectId = Guid.CreateVersion7(), handlers.HandleRequestObjectDownloadAsync,
                x => (x.Status, x.ObjectId, x.SidecarBaseUrl, x.PresignTicket, x.OriginalFileName, x.ContentType, x.SizeBytes, x.ExpiresAtUnixMs));

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Equal(Guid.Empty, objectId);
        Assert.Equal(string.Empty, baseUrl);
        Assert.Equal(string.Empty, ticket);
        Assert.Equal(string.Empty, fileName);
        Assert.Equal(string.Empty, contentType);
        Assert.Equal(0L, size);
        Assert.Equal(0L, expires);
        AssertNoServiceCalls(svc);
    }
}
