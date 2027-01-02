// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Access;
using Nx.Application.Omnichannel.Contacts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Common;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Customers;

/// <summary>
/// The book of all customers. Who sees which customer is decided by the store's statements for the list and by
/// <see cref="OmnichannelAccess.CanSeeContactAsync"/> for one customer. Names, phone numbers, e-mails, birthdays and
/// search texts are never logged.
/// </summary>
public sealed partial class CustomerBookService : ICustomerBookService
{
    private readonly ICustomerBookStore _book;
    private readonly IInboxStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly TimeProvider _time;
    private readonly IAuditLogWriter _audit;

    /// <summary>Initializes a new <see cref="CustomerBookService"/>.</summary>
    public CustomerBookService(
        ICustomerBookStore book,
        IInboxStore inbox,
        IMemberDirectoryReader members,
        IAuditLogWriter audit,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);

        _audit = audit;
        _book = book;
        _inbox = inbox;
        _members = members;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<CustomerBookResult> ListAsync(RequestContext context, CustomerBookRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerBookResult(gate, null, null);
        }

        bool hasCursor = request.AfterContactId != Guid.Empty || request.AfterPosition != 0 || !string.IsNullOrEmpty(request.AfterName);
        if (!PageWindow.TryCreate(request.Page, request.Limit, hasCursor, out PageWindow window)
            || !TryReadQuery(request, out CustomerBookQuery? query))
        {
            return new CustomerBookResult(OpStatus.Invalid, null, null);
        }

        CustomerBookScope scope = new(context.MemberId.Value, context.Permissions.SeesEveryConversation());
        CustomerBookCursor? after = request.AfterContactId == Guid.Empty
            ? null
            : new CustomerBookCursor(request.AfterContactId, request.AfterPosition, request.AfterName ?? string.Empty);
        CustomerBookPage page = await _book
            .ListAsync(context.OrganizationId, scope, query, after, window.IsNumbered ? window.Limit : CustomerBookRules.ClampLimit(window.Limit), window.Offset, ct)
            .ConfigureAwait(false);

        // A numbered page counts every time and further; by cursor the first page alone, as far as before.
        CustomerBookCount? count = window.IsNumbered || after is null
            ? await _book
                .CountAsync(context.OrganizationId, scope, query, window.IsNumbered ? PageTotal.Cap : CustomerBookRules.CountCap, ct)
                .ConfigureAwait(false)
            : null;
        return new CustomerBookResult(OpStatus.Ok, page, count);
    }

    /// <inheritdoc />
    public async Task<CustomerDetailsResult> GetDetailsAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerDetailsResult(gate, null);
        }

        if (contactId == Guid.Empty)
        {
            return new CustomerDetailsResult(OpStatus.Invalid, null);
        }

        // The survivor of a merge: that is where the details are.
        if (await this.SeenContactAsync(context, contactId, ct).ConfigureAwait(false) is not { } profile
            || await _book.GetDetailsAsync(context.OrganizationId, profile.Id, ct).ConfigureAwait(false) is not { } read)
        {
            return new CustomerDetailsResult(OpStatus.NotFound, null);
        }

        return read.IsGroup
            ? new CustomerDetailsResult(OpStatus.Invalid, null)
            : new CustomerDetailsResult(OpStatus.Ok, read.Details);
    }

    /// <inheritdoc />
    public async Task<CustomerDetailsResult> SetDetailsAsync(
        RequestContext context,
        Guid contactId,
        long version,
        CustomerDetailsInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerDetailsResult(gate, null);
        }

        if (contactId == Guid.Empty || !TryReadDetails(input, version, out CustomerDetails? details))
        {
            return new CustomerDetailsResult(OpStatus.Invalid, null);
        }

        if (await this.SeenContactAsync(context, contactId, ct).ConfigureAwait(false) is null)
        {
            return new CustomerDetailsResult(OpStatus.NotFound, null);
        }

        // The id the caller named, not the survivor: a form of a merged contact must not be saved over it.
        CustomerDetailsWriteResult written = await _book
            .SetDetailsAsync(context.OrganizationId, contactId, details, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        OpStatus status = written.Status switch
        {
            CustomerDetailsWriteStatus.Ok => OpStatus.Ok,
            CustomerDetailsWriteStatus.Stale => OpStatus.Stale,
            CustomerDetailsWriteStatus.Merged => OpStatus.Conflict,
            CustomerDetailsWriteStatus.NotFound => OpStatus.NotFound,
            CustomerDetailsWriteStatus.Group => OpStatus.Invalid,
            _ => OpStatus.NotFound,
        };
        return new CustomerDetailsResult(status, written.Details);
    }

    /// <inheritdoc />
    public async Task<CustomerCreateResult> CreateAsync(
        RequestContext context,
        string displayName,
        string phone,
        CustomerDetailsInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerCreateResult(gate, Guid.Empty);
        }

        if (this.ReadNewCustomer(Guid.CreateVersion7(), context, displayName, phone, input) is not { } customer)
        {
            return new CustomerCreateResult(OpStatus.Invalid, Guid.Empty);
        }

        IReadOnlyList<Guid> holders = await _book.CreateAsync(context.OrganizationId, customer, ct).ConfigureAwait(false);
        if (holders.Count == 0)
        {
            return new CustomerCreateResult(OpStatus.Ok, customer.ContactId);
        }

        // Only a holder the caller may see is named.
        foreach (Guid holder in holders)
        {
            if (await this.SeenContactAsync(context, holder, ct).ConfigureAwait(false) is not null)
            {
                return new CustomerCreateResult(OpStatus.Conflict, holder);
            }
        }

        return new CustomerCreateResult(OpStatus.Conflict, Guid.Empty);
    }

    // The rules of a customer added by hand, for one added alone or from a file. Null = the input breaks one.
    private NewCustomer? ReadNewCustomer(Guid id, RequestContext context, string displayName, string phone, CustomerDetailsInput input)
    {
        string name = (displayName ?? string.Empty).Trim();
        string rawPhone = (phone ?? string.Empty).Trim();
        if (name.Length == 0
            || name.Length > ContactService.MaxDisplayNameLength
            || rawPhone.Length > IdentityValidationPolicy.MaxPhoneNumberLength
            || !TryReadDetails(input, 0, out CustomerDetails? details))
        {
            return null;
        }

        string normalized = string.Empty;
        return rawPhone.Length > 0 && !VietnamesePhoneDetector.TryNormalize(rawPhone, out normalized)
            ? null
            : new NewCustomer(id, name, normalized, details, context.MemberId.Value, _time.GetUtcNow());
    }

    private static bool TryReadDetails(
        CustomerDetailsInput input,
        long version,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CustomerDetails? details)
    {
        details = null;
        string rawEmail = (input.Email ?? string.Empty).Trim();
        string email = string.Empty;
        if (!Enum.IsDefined(input.Gender)
            || !CustomerBookRules.IsValidBirthday(input.BirthDay, input.BirthMonth, input.BirthYear)
            || (rawEmail.Length > 0 && !EmailAddressNormalizer.TryNormalize(rawEmail, out email)))
        {
            return false;
        }

        details = new CustomerDetails(version, input.BirthDay, input.BirthMonth, input.BirthYear, email, input.Gender);
        return true;
    }

    private static bool TryReadQuery(CustomerBookRequest request, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CustomerBookQuery? query)
    {
        query = null;
        string text = (request.Text ?? string.Empty).Trim();
        if (text.Length > CustomerBookRules.MaxTextLength
            || !Enum.IsDefined(request.Phone)
            || !Enum.IsDefined(request.Bought)
            || !Enum.IsDefined(request.Order)
            || (request.Order == CustomerBookOrder.LastMessage && request.Ascending)
            || (request.Unassigned && request.AssigneeMemberId != Guid.Empty)
            || !TryReadInstant(request.AddedFromUnixMs, out DateTimeOffset? from)
            || !TryReadInstant(request.AddedToUnixMs, out DateTimeOffset? to)
            || (from is not null && to is not null && to <= from))
        {
            return false;
        }

        query = new CustomerBookQuery
        {
            Text = text,
            StageId = request.StageId,
            TagIds = [.. (request.TagIds ?? []).Distinct()],
            AssigneeMemberId = request.AssigneeMemberId,
            Unassigned = request.Unassigned,
            Phone = request.Phone,
            ChannelAccountIds = [.. (request.ChannelAccountIds ?? []).Distinct()],
            Bought = request.Bought,
            AddedFrom = from,
            AddedTo = to,
            Order = request.Order,
            Ascending = request.Ascending,
        };
        return true;
    }

    // 0 = no bound.
    private static bool TryReadInstant(long unixMs, out DateTimeOffset? instant)
    {
        instant = null;
        if (unixMs == 0)
        {
            return true;
        }

        if (unixMs < 0 || unixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return false;
        }

        instant = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }

    // A contact the caller cannot see answers like one that does not exist.
    private async Task<ContactProfile?> SeenContactAsync(RequestContext context, Guid contactId, CancellationToken ct)
    {
        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        return profile is not null && await OmnichannelAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false)
            ? profile
            : null;
    }
}
