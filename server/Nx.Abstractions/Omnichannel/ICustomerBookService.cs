// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Abstractions.Omnichannel;

/// <summary>A read of the book as a client asks for it.</summary>
public sealed record CustomerBookRequest(
    string Text,
    Guid StageId,
    Guid[] TagIds,
    Guid AssigneeMemberId,
    bool Unassigned,
    InboxPhoneFilter Phone,
    Guid[] ChannelAccountIds,
    CustomerBoughtFilter Bought,
    long AddedFromUnixMs,
    long AddedToUnixMs,
    CustomerBookOrder Order,
    bool Ascending,
    Guid AfterContactId,
    long AfterPosition,
    int Limit,
    string AfterName = "");

/// <summary>The details as a client sends them.</summary>
public sealed record CustomerDetailsInput(byte BirthDay, byte BirthMonth, short BirthYear, string Email, MemberGender Gender);

/// <summary>Result of a read of the book; the count comes with the first page only.</summary>
public readonly record struct CustomerBookResult(OpStatus Status, CustomerBookPage? Page, CustomerBookCount? Count);

/// <summary>Result of reading or writing details.</summary>
public readonly record struct CustomerDetailsResult(OpStatus Status, CustomerDetails? Details);

/// <summary>Result of adding a customer: the new one, or with <c>Conflict</c> the holder of the number the caller may see.</summary>
public readonly record struct CustomerCreateResult(OpStatus Status, Guid ContactId);

/// <summary>
/// The book of all customers. Reads need <c>omnichannel.conversation.read</c>; adding and changing need
/// <c>omnichannel.conversation.handle</c>. A caller without <c>omnichannel.conversation.assign</c> sees what the inbox
/// visibility mode allows, and a customer they added that has no conversation yet.
/// </summary>
public interface ICustomerBookService
{
    /// <summary>Reads a page.</summary>
    Task<CustomerBookResult> ListAsync(RequestContext context, CustomerBookRequest request, CancellationToken ct = default);

    /// <summary>Reads the details of a contact.</summary>
    Task<CustomerDetailsResult> GetDetailsAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>Replaces the details read at <paramref name="version"/>.</summary>
    Task<CustomerDetailsResult> SetDetailsAsync(
        RequestContext context,
        Guid contactId,
        long version,
        CustomerDetailsInput input,
        CancellationToken ct = default);

    /// <summary>Adds a customer by hand.</summary>
    Task<CustomerCreateResult> CreateAsync(
        RequestContext context,
        string displayName,
        string phone,
        CustomerDetailsInput input,
        CancellationToken ct = default);
}
