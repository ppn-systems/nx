// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Administration.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Socket.Chat.Administration;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.StaffRecords;
using Nx.Socket.Omnichannel.Customers;
using Xunit;

namespace Nx.Socket.Tests.Paging;

/// <summary>What the numbered lists send, and that their totals come back.</summary>
public sealed class PagedSocketClientTests
{
    [Fact]
    public void People_SendsEveryNewQuestion_AndReadsTheTotalTheDepartmentsAndTheStartDate()
    {
        Guid role = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        PeopleQuery query = new()
        {
            Page = 3,
            Limit = 25,
            Sort = PeopleSort.StartDate,
            Descending = true,
            Department = "Kho",
            RoleId = role,
            AccountIds = [account],
        };
        using ListPeople request = new();
        StaffRecordSocketClient.Populate(request, query);
        using ListPeople sent = ListPeople.Deserialize(request.Serialize());
        using ListPeopleReply reply = new()
        {
            Status = OpStatus.Ok,
            People = [new PersonRowWire { AccountMemberId = account, Name = "aa", StartDate = 20240105 }],
            Total = 10_000,
            TotalIsMore = true,
            Departments = ["Kho"],
        };

        (OpStatus status, PeoplePage? page) = StaffRecordSocketClient.ToPeople(reply);

        Assert.Equal(
            (3, 25, PeopleSort.StartDate, true, "Kho", role),
            (sent.Page, sent.Limit, sent.Sort, sent.Descending, sent.Department, sent.RoleId));
        Assert.Equal([account], sent.AccountIds);
        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(new PagedTotal(10_000, true), page!.Total);
        Assert.Equal(["Kho"], page.Departments);
        Assert.Equal(20240105, Assert.Single(page.People).StartDate);
    }

    [Fact]
    public void Customers_SendsThePage()
    {
        using ListCustomerBook request = new();

        CustomerBookSocketClient.PopulateList(request, new CustomerBookFilter { Page = 4 }, null);

        Assert.Equal(4, request.Page);
    }

    [Fact]
    public async Task RoomsAndMembers_ByPage_SendThePageAndTheOrder_AndReadTheTotal()
    {
        using ListAdministeredRoomsReply rooms = new() { Status = OpStatus.Ok, Rooms = [], Total = 7 };
        using Channel roomChannel = new(rooms);
        using ListAdministeredRoomMembersReply members = new() { Status = OpStatus.Ok, Members = [], Total = 9, TotalIsMore = true };
        using Channel memberChannel = new(members);

        AdministeredRoomsOutcome listed = await new RoomAdministrationSocketClient(roomChannel)
            .ListRoomsPageAsync("k", AdministeredRoomKindFilter.Public, AdministeredRoomFilter.Closed, 2, AdministeredRoomSort.Members, descending: true, limit: 20)
            .ConfigureAwait(true);
        AdministeredRoomMembersOutcome found = await new RoomAdministrationSocketClient(memberChannel)
            .ListMembersPageAsync(Guid.CreateVersion7(), "m", 5, limit: 30)
            .ConfigureAwait(true);

        ListAdministeredRooms askedRooms = Assert.IsType<ListAdministeredRooms>(roomChannel.Sent);
        ListAdministeredRoomMembers askedMembers = Assert.IsType<ListAdministeredRoomMembers>(memberChannel.Sent);
        Assert.Equal((2, 20, AdministeredRoomSort.Members, true, Guid.Empty), (askedRooms.Page, askedRooms.Limit, askedRooms.Sort, askedRooms.Descending, askedRooms.AfterRoomId));
        Assert.Equal((5, 30, Guid.Empty), (askedMembers.Page, askedMembers.Limit, askedMembers.AfterMemberId));
        Assert.Equal(new PagedTotal(7, false), listed.Total);
        Assert.Equal(new PagedTotal(9, true), found.Total);
    }

    [Fact]
    public async Task TheAuditLog_SendsItsActionsAndCursor_AndReadsTheTotal()
    {
        Guid after = Guid.CreateVersion7();
        using ListAuditLogReply reply = new() { Status = OpStatus.Ok, Entries = [], HasMore = true, Total = 42 };
        using Channel channel = new(reply);
        AuditLogFilter filter = new() { Actions = [AuditAction.MemberDisabled, AuditAction.MemberEnabled], AfterId = after };

        AuditLogPage page = await new ComplianceSocketClient(channel).ReadAuditLogAsync(filter).ConfigureAwait(true);

        ListAuditLog sent = Assert.IsType<ListAuditLog>(channel.Sent);
        Assert.Equal([AuditAction.MemberDisabled, AuditAction.MemberEnabled], sent.Actions);
        Assert.Equal(after, sent.AfterId);
        Assert.Equal((OpStatus.Ok, true, new PagedTotal(42, false)), (page.Status, page.HasMore, page.Total));
        Assert.Empty(page.Entries);
    }

    // Answers every request with one prepared reply and keeps what was sent.
    private sealed class Channel(IPacket reply) : ISocketRequestChannel, IDisposable
    {
        public IPacket? Sent { get; private set; }

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
        {
            // The lease goes back to its pool after the answer, so a copy of what was asked is kept.
            this.Sent = request switch
            {
                ListAdministeredRooms rooms => ListAdministeredRooms.Deserialize(rooms.Serialize()),
                ListAdministeredRoomMembers members => ListAdministeredRoomMembers.Deserialize(members.Serialize()),
                ListAuditLog audit => ListAuditLog.Deserialize(audit.Serialize()),
                _ => request,
            };
            return ValueTask.FromResult((TResponse)reply);
        }

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => this.RequestAsync<TResponse>(request, timeoutMs, ct);

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 0)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            => throw new NotSupportedException();

        public Task<TResult> RequestPooledAsync<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
            TResult>(
            Action<TRequest> populate,
            Func<TReply, TResult> map,
            CancellationToken ct,
            RequestRetryMode retry = RequestRetryMode.None)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
        {
            TRequest request = new();
            populate(request);
            this.Sent = request;
            return Task.FromResult(map((TReply)reply));
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated() => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
