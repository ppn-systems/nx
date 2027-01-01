// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>The book of all customers.</summary>
internal sealed class CustomerBookSocketClient : ICustomerBookSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public CustomerBookSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<CustomerBookOutcome> ListAsync(CustomerBookFilter query, CustomerBookPageKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListCustomerBook, ListCustomerBookReply, CustomerBookOutcome>(
            req => PopulateList(req, query, after),
            static reply => CopyList(reply),
            ct,
            RequestRetryMode.Idempotent);
    }

    // Not repeated: an add that was made answers "in use" the second time.
    /// <inheritdoc />
    public Task<CustomerCreateOutcome> CreateAsync(NewCustomerDraft customer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(customer);
        return _channel.RequestPooledAsync<CreateCustomer, CreateCustomerReply, CustomerCreateOutcome>(
            req => PopulateCreate(req, customer),
            static reply => new CustomerCreateOutcome(reply.Status, reply.ContactId),
            ct);
    }

    /// <inheritdoc />
    public Task<CustomerDetailsOutcome> GetDetailsAsync(Guid contactId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetCustomerDetails, GetCustomerDetailsReply, CustomerDetailsOutcome>(
            req => req.ContactId = contactId,
            static reply => new CustomerDetailsOutcome(reply.Status, Copy(reply.Details)),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<CustomerDetailsOutcome> SetDetailsAsync(Guid contactId, CustomerDetailsSnapshot details, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(details);
        return _channel.RequestPooledAsync<SetCustomerDetails, SetCustomerDetailsReply, CustomerDetailsOutcome>(
            req => PopulateDetails(req, contactId, details),
            static reply => new CustomerDetailsOutcome(reply.Status, Copy(reply.Details)),
            ct);
    }

    // Repeated after a lost connection: the ids of the lines keep the server from writing one twice.
    /// <inheritdoc />
    public Task<CustomerImportResponse> ImportAsync(IReadOnlyList<CustomerImportDraft> lines, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return _channel.RequestPooledAsync<ImportCustomers, ImportCustomersReply, CustomerImportResponse>(
            req => PopulateImport(req, lines),
            static reply => new CustomerImportResponse(reply.Status, [.. reply.Outcomes ?? []]),
            ct,
            RequestRetryMode.Idempotent);
    }

    // Not repeated: the server keeps the place, and a second ask would skip a page.
    /// <inheritdoc />
    public Task<CustomerExportPage> ExportAsync(Guid exportId, CustomerBookFilter query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ExportCustomers, ExportCustomersReply, CustomerExportPage>(
            req => PopulateExport(req, exportId, query),
            static reply => CopyExport(reply),
            ct);
    }

    internal static void PopulateImport(ImportCustomers req, IReadOnlyList<CustomerImportDraft> lines)
        => req.Lines =
        [
            .. lines.Select(static line => new CustomerImportLineWire
            {
                Id = line.Id,
                DisplayName = line.Customer.DisplayName,
                PhoneNumber = line.Customer.PhoneNumber,
                BirthDay = line.Customer.BirthDay,
                BirthMonth = line.Customer.BirthMonth,
                BirthYear = line.Customer.BirthYear,
                Email = line.Customer.Email,
                Gender = line.Customer.Gender,
            }),
        ];

    internal static void PopulateExport(ExportCustomers req, Guid exportId, CustomerBookFilter query)
    {
        req.ExportId = exportId;
        req.Text = query.Text;
        req.StageId = query.StageId;
        req.TagIds = [.. query.TagIds ?? []];
        req.AssigneeMemberId = query.AssigneeMemberId;
        req.Unassigned = query.Unassigned;
        req.Phone = query.Phone;
        req.ChannelAccountIds = [.. query.ChannelAccountIds ?? []];
        req.Bought = query.Bought;
        req.AddedFromUnixMs = query.AddedFromUnixMs;
        req.AddedToUnixMs = query.AddedToUnixMs;
        req.Order = query.Order;
        req.Ascending = query.Ascending;
    }

    internal static CustomerExportPage CopyExport(ExportCustomersReply reply)
        => new(
            reply.Status,
            reply.ExportId,
            [.. (reply.Customers ?? []).Select(static w => new CustomerExportEntry(
                w.ContactId,
                w.DisplayName ?? string.Empty,
                w.PhoneNumber ?? string.Empty,
                [.. w.ChannelKinds ?? []],
                w.StageId,
                [.. w.TagIds ?? []],
                [.. w.AssigneeMemberIds ?? []],
                w.TimesBought,
                w.LastPurchaseAtUnixMs,
                w.LastMessageAtUnixMs,
                w.AddedAtUnixMs))],
            reply.HasMore,
            reply.Total,
            reply.TooMany);

    // The request is pooled: every field is written, so nothing of an earlier one stays.
    internal static void PopulateList(ListCustomerBook req, CustomerBookFilter query, CustomerBookPageKey? after)
    {
        req.Text = query.Text;
        req.StageId = query.StageId;
        req.TagIds = [.. query.TagIds ?? []];
        req.AssigneeMemberId = query.AssigneeMemberId;
        req.Unassigned = query.Unassigned;
        req.Phone = query.Phone;
        req.ChannelAccountIds = [.. query.ChannelAccountIds ?? []];
        req.Bought = query.Bought;
        req.AddedFromUnixMs = query.AddedFromUnixMs;
        req.AddedToUnixMs = query.AddedToUnixMs;
        req.Order = query.Order;
        req.Ascending = query.Ascending;
        req.AfterContactId = after?.ContactId ?? Guid.Empty;
        req.AfterPosition = after?.Position ?? 0;
        req.AfterName = after?.Name ?? string.Empty;
        req.Limit = query.Limit;
        req.Page = query.Page;
    }

    internal static void PopulateCreate(CreateCustomer req, NewCustomerDraft customer)
    {
        req.DisplayName = customer.DisplayName;
        req.PhoneNumber = customer.PhoneNumber;
        req.BirthDay = customer.BirthDay;
        req.BirthMonth = customer.BirthMonth;
        req.BirthYear = customer.BirthYear;
        req.Email = customer.Email;
        req.Gender = customer.Gender;
    }

    internal static void PopulateDetails(SetCustomerDetails req, Guid contactId, CustomerDetailsSnapshot details)
    {
        req.ContactId = contactId;
        req.Version = details.Version;
        req.BirthDay = details.BirthDay;
        req.BirthMonth = details.BirthMonth;
        req.BirthYear = details.BirthYear;
        req.Email = details.Email;
        req.Gender = details.Gender;
    }

    internal static CustomerBookOutcome CopyList(ListCustomerBookReply reply)
    {
        CustomerBookRowWire[] wires = reply.Customers ?? [];
        CustomerBookEntry[] rows = new CustomerBookEntry[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            rows[i] = Copy(wires[i]);
        }

        CustomerBookPageKey? next = reply.HasMore && rows.Length > 0 ? new CustomerBookPageKey(rows[^1].ContactId, reply.NextPosition, reply.NextName) : null;
        return new CustomerBookOutcome(reply.Status, rows, next, reply.Total, reply.TotalIsMore);
    }

    private static CustomerBookEntry Copy(CustomerBookRowWire w)
        => new(
            w.ContactId,
            w.DisplayName ?? string.Empty,
            w.MaskedPhone ?? string.Empty,
            [.. w.ChannelKinds ?? []],
            w.StageId,
            [.. w.TagIds ?? []],
            [.. w.AssigneeMemberIds ?? []],
            w.TimesBought,
            w.LastPurchaseAtUnixMs,
            w.LastMessageAtUnixMs,
            w.AddedAtUnixMs,
            w.ConversationId);

    private static CustomerDetailsSnapshot Copy(CustomerDetailsWire? w)
        => w is null
            ? new CustomerDetailsSnapshot(0, 0, 0, 0, string.Empty, default)
            : new CustomerDetailsSnapshot(w.Version, w.BirthDay, w.BirthMonth, w.BirthYear, w.Email ?? string.Empty, w.Gender);
}
