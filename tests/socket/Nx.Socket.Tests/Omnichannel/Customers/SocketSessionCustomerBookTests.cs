// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel.Customers;

public sealed class SocketSessionCustomerBookTests
{
    [Fact]
    public void List_Populate_RoundTrips_AndWritesEveryFieldOfAPooledRequest()
    {
        Guid stage = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        using ListCustomerBook req = new();
        CustomerBookSocketClient.PopulateList(
            req,
            new CustomerBookFilter("an", stage, [tag], member, true, InboxPhoneFilter.WithoutPhone, [account], CustomerBoughtFilter.NotBought, 5, 9, CustomerBookOrder.Name, true, 20),
            new CustomerBookPageKey(contact, 77, "an"));

        using ListCustomerBook copy = ListCustomerBook.Deserialize(req.Serialize());

        Assert.Equal(
            ("an", stage, member, true, InboxPhoneFilter.WithoutPhone, CustomerBoughtFilter.NotBought, 5L, 9L, CustomerBookOrder.Name, true, contact, 77L, 20),
            (copy.Text, copy.StageId, copy.AssigneeMemberId, copy.Unassigned, copy.Phone, copy.Bought, copy.AddedFromUnixMs, copy.AddedToUnixMs, copy.Order, copy.Ascending, copy.AfterContactId, copy.AfterPosition, copy.Limit));
        Assert.Equal([tag], copy.TagIds);
        Assert.Equal([account], copy.ChannelAccountIds);
        Assert.Equal("an", copy.AfterName);

        CustomerBookSocketClient.PopulateList(req, new CustomerBookFilter(), null);

        Assert.Equal(
            (string.Empty, Guid.Empty, Guid.Empty, false, InboxPhoneFilter.Any, CustomerBoughtFilter.Any, 0L, 0L, CustomerBookOrder.LastMessage, false, Guid.Empty, 0L, 0),
            (req.Text, req.StageId, req.AssigneeMemberId, req.Unassigned, req.Phone, req.Bought, req.AddedFromUnixMs, req.AddedToUnixMs, req.Order, req.Ascending, req.AfterContactId, req.AfterPosition, req.Limit));
        Assert.Empty(req.TagIds);
        Assert.Empty(req.ChannelAccountIds);
        Assert.Empty(req.AfterName);
    }

    [Fact]
    public void Create_AndDetails_Populate_RoundTrip()
    {
        using CreateCustomer create = new();
        CustomerBookSocketClient.PopulateCreate(create, new NewCustomerDraft("Khách", "0901234567", 3, 4, 2000, "a@b.vn", MemberGender.Male));
        using CreateCustomer created = CreateCustomer.Deserialize(create.Serialize());

        Assert.Equal(
            ("Khách", "0901234567", (byte)3, (byte)4, (short)2000, "a@b.vn", MemberGender.Male),
            (created.DisplayName, created.PhoneNumber, created.BirthDay, created.BirthMonth, created.BirthYear, created.Email, created.Gender));

        Guid contact = Guid.CreateVersion7();
        using SetCustomerDetails set = new();
        CustomerBookSocketClient.PopulateDetails(set, contact, new CustomerDetailsSnapshot(6, 5, 7, 1990, "c@d.vn", MemberGender.Female));
        using SetCustomerDetails written = SetCustomerDetails.Deserialize(set.Serialize());

        Assert.Equal(
            (contact, 6L, (byte)5, (byte)7, (short)1990, "c@d.vn", MemberGender.Female),
            (written.ContactId, written.Version, written.BirthDay, written.BirthMonth, written.BirthYear, written.Email, written.Gender));
    }

    [Fact]
    public void Reply_Copy_CarriesEveryField_AndAsksTheNextPageAfterTheLastRow()
    {
        CustomerBookRowWire full = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Phụ huynh",
            MaskedPhone = "•••567",
            ChannelKinds = [ChannelKind.FacebookPage],
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberIds = [Guid.CreateVersion7()],
            TimesBought = 3,
            LastPurchaseAtUnixMs = 4,
            LastMessageAtUnixMs = 5,
            AddedAtUnixMs = 6,
            ConversationId = Guid.CreateVersion7(),
        };
        using ListCustomerBookReply reply = new() { Status = OpStatus.Ok, Customers = [full], HasMore = true, NextPosition = 42, Total = 7, TotalIsMore = true, NextName = "phu huynh" };
        using ListCustomerBookReply roundTripped = ListCustomerBookReply.Deserialize(reply.Serialize());

        CustomerBookOutcome outcome = CustomerBookSocketClient.CopyList(roundTripped);

        Assert.Equal((OpStatus.Ok, 7, true, new CustomerBookPageKey(full.ContactId, 42, "phu huynh")), (outcome.Status, outcome.Total, outcome.TotalIsMore, outcome.Next));
        CustomerBookEntry row = Assert.Single(outcome.Customers);
        Assert.Equal(
            (full.ContactId, "Phụ huynh", "•••567", full.StageId, 3, 4L, 5L, 6L, full.ConversationId),
            (row.ContactId, row.DisplayName, row.MaskedPhone, row.StageId, row.TimesBought, row.LastPurchaseAtUnixMs, row.LastMessageAtUnixMs, row.AddedAtUnixMs, row.ConversationId));
        Assert.Equal(full.ChannelKinds, row.ChannelKinds);
        Assert.Equal(full.TagIds, row.TagIds);
        Assert.Equal(full.AssigneeMemberIds, row.AssigneeMemberIds);

        using ListCustomerBookReply last = new() { Status = OpStatus.Ok, Customers = [full], NextPosition = 42 };
        Assert.Null(CustomerBookSocketClient.CopyList(last).Next);
        using ListCustomerBookReply empty = new() { Status = OpStatus.Ok, HasMore = true };
        Assert.Null(CustomerBookSocketClient.CopyList(empty).Next);
    }

    [Fact]
    public void Import_Populate_WritesEveryFieldOfEveryLine()
    {
        Guid id = Guid.CreateVersion7();
        using ImportCustomers req = new();

        CustomerBookSocketClient.PopulateImport(
            req,
            [new CustomerImportDraft(id, new NewCustomerDraft("Khách", "0901234567", 3, 4, 2000, "a@b.vn", MemberGender.Male))]);
        using ImportCustomers copy = ImportCustomers.Deserialize(req.Serialize());

        CustomerImportLineWire line = Assert.Single(copy.Lines);
        Assert.Equal(
            (id, "Khách", "0901234567", (byte)3, (byte)4, (short)2000, "a@b.vn", MemberGender.Male),
            (line.Id, line.DisplayName, line.PhoneNumber, line.BirthDay, line.BirthMonth, line.BirthYear, line.Email, line.Gender));
    }

    [Fact]
    public void Export_Populate_RoundTrips_AndWritesEveryFieldOfAPooledRequest()
    {
        Guid export = Guid.CreateVersion7();
        Guid stage = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        using ExportCustomers req = new();

        CustomerBookSocketClient.PopulateExport(
            req,
            export,
            new CustomerBookFilter("an", stage, [tag], member, true, InboxPhoneFilter.WithoutPhone, [account], CustomerBoughtFilter.NotBought, 5, 9, CustomerBookOrder.Name, true, 20));
        using ExportCustomers copy = ExportCustomers.Deserialize(req.Serialize());

        Assert.Equal(
            (export, "an", stage, member, true, InboxPhoneFilter.WithoutPhone, CustomerBoughtFilter.NotBought, 5L, 9L, CustomerBookOrder.Name, true),
            (copy.ExportId, copy.Text, copy.StageId, copy.AssigneeMemberId, copy.Unassigned, copy.Phone, copy.Bought, copy.AddedFromUnixMs, copy.AddedToUnixMs, copy.Order, copy.Ascending));
        Assert.Equal([tag], copy.TagIds);
        Assert.Equal([account], copy.ChannelAccountIds);

        CustomerBookSocketClient.PopulateExport(req, Guid.Empty, new CustomerBookFilter());
        Assert.Equal((Guid.Empty, string.Empty, Guid.Empty, false, 0L), (req.ExportId, req.Text, req.StageId, req.Unassigned, req.AddedFromUnixMs));
        Assert.Empty(req.TagIds);
        Assert.Empty(req.ChannelAccountIds);
    }

    [Fact]
    public void Export_Reply_IsCopiedWithEveryField()
    {
        CustomerExportRowWire row = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Khách",
            PhoneNumber = "0901234567",
            ChannelKinds = [ChannelKind.ZaloPersonal],
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberIds = [Guid.CreateVersion7()],
            TimesBought = 2,
            LastPurchaseAtUnixMs = 3,
            LastMessageAtUnixMs = 4,
            AddedAtUnixMs = 5,
        };
        using ExportCustomersReply reply = new() { Status = OpStatus.Ok, ExportId = Guid.CreateVersion7(), Customers = [row], HasMore = true, Total = 7, TooMany = true };
        using ExportCustomersReply roundTripped = ExportCustomersReply.Deserialize(reply.Serialize());

        CustomerExportPage page = CustomerBookSocketClient.CopyExport(roundTripped);

        Assert.Equal((OpStatus.Ok, reply.ExportId, true, 7, true), (page.Status, page.ExportId, page.HasMore, page.Total, page.TooMany));
        CustomerExportEntry entry = Assert.Single(page.Customers);
        Assert.Equal(
            (row.ContactId, "Khách", "0901234567", row.StageId, 2, 3L, 4L, 5L),
            (entry.ContactId, entry.DisplayName, entry.PhoneNumber, entry.StageId, entry.TimesBought, entry.LastPurchaseAtUnixMs, entry.LastMessageAtUnixMs, entry.AddedAtUnixMs));
        Assert.Equal(row.ChannelKinds, entry.ChannelKinds);
        Assert.Equal(row.TagIds, entry.TagIds);
        Assert.Equal(row.AssigneeMemberIds, entry.AssigneeMemberIds);
    }

    // A line carries its own id, so it may be sent again; a second ask for a page would skip one.
    [Fact]
    public async Task AnImportIsRepeatedAfterALostConnection_AnExportPageIsNot()
    {
        using ImportCustomersReply imported = new() { Status = OpStatus.Ok, Outcomes = [CustomerImportOutcome.NumberInUse] };
        using ExportCustomersReply exported = new() { Status = OpStatus.Ok };
        RetryChannel importing = new(imported);
        RetryChannel exporting = new(exported);

        CustomerImportResponse response = await new CustomerBookSocketClient(importing)
            .ImportAsync([new CustomerImportDraft(Guid.CreateVersion7(), new NewCustomerDraft("Khách"))])
            .ConfigureAwait(true);
        _ = await new CustomerBookSocketClient(exporting).ExportAsync(Guid.Empty, new CustomerBookFilter()).ConfigureAwait(true);

        Assert.Equal([CustomerImportOutcome.NumberInUse], response.Lines);
        Assert.Equal((RequestRetryMode.Idempotent, RequestRetryMode.None), (importing.Retry, exporting.Retry));
    }

    private sealed class RetryChannel(IPacket reply) : ISocketRequestChannel
    {
        public RequestRetryMode? Retry { get; private set; }

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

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
            this.Retry = retry;
            return Task.FromResult(map((TReply)reply));
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated() => throw new NotSupportedException();
    }
}
