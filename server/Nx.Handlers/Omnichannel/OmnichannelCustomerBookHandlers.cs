// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the packets of the book of all customers (`0x40F2–0x40FD`). Each has a typed reply and carries no
/// <c>[RequirePermission]</c>: the service enforces the node and replies with the typed packet carrying <c>Forbidden</c>.
/// Names, phone numbers, emails, birthdays and search text are never logged.
/// </summary>
[PacketHandler("Nx.Omnichannel.CustomerBook")]
public sealed class OmnichannelCustomerBookHandlers
{
    private readonly ICustomerBookService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelCustomerBookHandlers(ICustomerBookService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40F2</c>. Reads a page of the book.</summary>
    [PacketOpcode(OmnichannelOpCode.ListCustomerBook)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListAsync(IPacketContext<ListCustomerBook> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Copied before the first await: the packet goes back to its pool.
        CustomerBookRequest asked = OmnichannelWireMapper.ToRequest(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.ListAsync(rc, state.asked, ct),
            static (ListCustomerBookReply reply, CustomerBookResult state) =>
            {
                reply.Status = state.Status;
                reply.Customers = OmnichannelWireMapper.ToWire(state.Page?.Customers ?? []);
                reply.HasMore = state.Page?.HasMore ?? false;
                reply.NextPosition = state.Page?.NextPosition ?? 0;
                reply.NextName = state.Page?.NextName ?? string.Empty;
                reply.Total = state.Count?.Total ?? 0;
                reply.TotalIsMore = state.Count?.IsMore ?? false;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40F4</c>. Adds a customer by hand.</summary>
    [PacketOpcode(OmnichannelOpCode.CreateCustomer)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleCreateAsync(IPacketContext<CreateCustomer> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        CreateCustomer packet = context.Packet;
        (string Name, string Phone, CustomerDetailsInput Details) asked = (
            packet.DisplayName,
            packet.PhoneNumber,
            OmnichannelWireMapper.ToDetailsInput(packet.BirthDay, packet.BirthMonth, packet.BirthYear, packet.Email, packet.Gender));
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.CreateAsync(rc, state.asked.Name, state.asked.Phone, state.asked.Details, ct),
            static (CreateCustomerReply reply, CustomerCreateResult state) =>
            {
                reply.Status = state.Status;
                reply.ContactId = state.ContactId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40FA</c>. Adds the customers of lines of a file.</summary>
    [PacketOpcode(OmnichannelOpCode.ImportCustomers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(15_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationAssign)]
    public ValueTask HandleImportAsync(IPacketContext<ImportCustomers> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Copied before the first await: the packet goes back to its pool.
        CustomerImportLine[] lines = OmnichannelWireMapper.ToImportLines(context.Packet.Lines);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, lines),
            static (rc, state, ct) => state._service.ImportAsync(rc, state.lines, ct),
            static (ImportCustomersReply reply, CustomerImportResult state) =>
            {
                reply.Status = state.Status;
                reply.Outcomes = OmnichannelWireMapper.CopyOutcomes(state.Outcomes);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40FC</c>. Reads a page of an export of customers, full phone numbers included.</summary>
    [PacketOpcode(OmnichannelOpCode.ExportCustomers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(15_000)]
    [PermissionCheckedByService(Permissions.ComplianceExport, Permissions.OmnichannelConversationAssign)]
    public ValueTask HandleExportAsync(IPacketContext<ExportCustomers> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (Guid Export, CustomerBookRequest Request) asked = (context.Packet.ExportId, OmnichannelWireMapper.ToRequest(context.Packet));
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.ExportAsync(rc, state.asked.Export, state.asked.Request, ct),
            static (ExportCustomersReply reply, CustomerExportResult state) =>
            {
                reply.Status = state.Status;
                reply.ExportId = state.ExportId;
                reply.Customers = OmnichannelWireMapper.ToWire(state.Customers ?? []);
                reply.HasMore = state.HasMore;
                reply.Total = state.Total;
                reply.TooMany = state.TooMany;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40F6</c>. Reads the details of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.GetCustomerDetails)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleGetDetailsAsync(IPacketContext<GetCustomerDetails> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contact = context.Packet.ContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, contact),
            static (rc, state, ct) => state._service.GetDetailsAsync(rc, state.contact, ct),
            static (GetCustomerDetailsReply reply, CustomerDetailsResult state) =>
            {
                reply.Status = state.Status;
                reply.Details = OmnichannelWireMapper.ToWire(state.Details);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40F8</c>. Replaces the details of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.SetCustomerDetails)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSetDetailsAsync(IPacketContext<SetCustomerDetails> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SetCustomerDetails packet = context.Packet;
        (Guid Contact, long Version, CustomerDetailsInput Details) asked = (
            packet.ContactId,
            packet.Version,
            OmnichannelWireMapper.ToDetailsInput(packet.BirthDay, packet.BirthMonth, packet.BirthYear, packet.Email, packet.Gender));
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.SetDetailsAsync(rc, state.asked.Contact, state.asked.Version, state.asked.Details, ct),
            static (SetCustomerDetailsReply reply, CustomerDetailsResult state) =>
            {
                reply.Status = state.Status;
                reply.Details = OmnichannelWireMapper.ToWire(state.Details);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }
}
