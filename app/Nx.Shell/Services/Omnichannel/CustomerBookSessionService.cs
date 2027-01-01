// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Customers;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Adapts the book of customers on the socket to <see cref="ICustomerBook"/>. Nothing is stored.</summary>
internal sealed class CustomerBookSessionService(
    ICustomerBookSocketClient book,
    IChannelContactSocketClient contacts,
    IWorkspaceSessionState state,
    ChannelAccountRegistry accounts) : ICustomerBook
{
    private event Action<Guid, string, string>? ContactChanged;

    /// <inheritdoc />
    public IReadOnlyList<CustomerChannelAccount> ChannelAccounts
        => state.OmnichannelPermissions.CanRead ? accounts.Known() : [];

    /// <inheritdoc />
    public async Task<CustomerBookPage> LoadPageAsync(CustomerBookRequest request, CustomerBookKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerBookPage(OpStatus.Forbidden, [], null);
        }

        CustomerBookFilter filter = new(
            request.Text,
            request.StageId,
            request.TagIds,
            request.AssigneeMemberId,
            request.Unassigned,
            request.Phone,
            request.ChannelAccountIds,
            request.Bought,
            request.AddedFromUnixMs,
            request.AddedToUnixMs,
            request.Order,
            request.Ascending);
        CustomerBookPageKey? from = after is null ? null : new(after.ContactId, after.Position, after.Name);
        CustomerBookOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => book.ListAsync(filter, from, ct),
            static status => new CustomerBookOutcome(status, [], null, 0, false),
            ct).ConfigureAwait(false);
        CustomerBookKey? next = outcome.Next is { } key ? new(key.ContactId, key.Position, key.Name) : null;
        return new CustomerBookPage(outcome.Status, [.. outcome.Customers.Select(Map)], next, outcome.Total, outcome.TotalIsMore);
    }

    /// <inheritdoc />
    public async Task<CustomerAddOutcome> AddAsync(NewCustomer customer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(customer);
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return new CustomerAddOutcome(OpStatus.Forbidden, Guid.Empty);
        }

        NewCustomerDraft draft = new(
            customer.Name, customer.Phone, customer.BirthDay, customer.BirthMonth, customer.BirthYear, customer.Email, customer.Gender);
        CustomerCreateOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => book.CreateAsync(draft, ct),
            static status => new CustomerCreateOutcome(status, Guid.Empty),
            ct).ConfigureAwait(false);
        return new CustomerAddOutcome(outcome.Status, outcome.ContactId);
    }

    /// <inheritdoc />
    public Task<CustomerDetailsAnswer> LoadDetailsAsync(Guid contactId, CancellationToken ct = default)
        => !state.OmnichannelPermissions.CanRead
            ? Task.FromResult(new CustomerDetailsAnswer(OpStatus.Forbidden, null))
            : DetailsAsync(() => book.GetDetailsAsync(contactId, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDetailsAnswer> SaveDetailsAsync(Guid contactId, CustomerDetails details, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(details);
        CustomerDetailsSnapshot wanted = new(
            details.Version, details.BirthDay, details.BirthMonth, details.BirthYear, details.Email, details.Gender);
        return !state.OmnichannelPermissions.CanHandle
            ? Task.FromResult(new CustomerDetailsAnswer(OpStatus.Forbidden, null))
            : DetailsAsync(() => book.SetDetailsAsync(contactId, wanted, ct), ct);
    }

    /// <inheritdoc />
    public async Task<CustomerContact> LoadContactAsync(Guid contactId, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerContact(OpStatus.Forbidden, string.Empty, string.Empty);
        }

        GetChannelContactOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => contacts.GetChannelContactAsync(contactId, ct),
            static status => new GetChannelContactOutcome(status, null),
            ct).ConfigureAwait(false);
        return outcome.IsOk && outcome.Contact is { } contact
            ? new CustomerContact(OpStatus.Ok, contact.DisplayName, contact.Phone)
            : new CustomerContact(outcome.IsOk ? OpStatus.NotFound : outcome.Status, string.Empty, string.Empty);
    }

    /// <inheritdoc />
    public IDisposable SubscribeContactChanged(Action<Guid, string, string> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        this.ContactChanged += onChanged;
        return new Unsubscribe(() => this.ContactChanged -= onChanged);
    }

    /// <summary>A pushed contact; a customer without a conversation is in no room.</summary>
    internal void OnContactPush(ChannelContactSnapshot contact)
    {
        if (state.OmnichannelPermissions.CanRead)
        {
            this.ContactChanged?.Invoke(contact.ContactId, contact.DisplayName, contact.Phone);
        }
    }

    private static async Task<CustomerDetailsAnswer> DetailsAsync(Func<Task<CustomerDetailsOutcome>> call, CancellationToken ct)
    {
        CustomerDetailsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            call,
            static status => new CustomerDetailsOutcome(status, new CustomerDetailsSnapshot(0, 0, 0, 0, string.Empty, default)),
            ct).ConfigureAwait(false);

        // Only an answer about the details carries them; a stale write brings the newer ones.
        CustomerDetailsSnapshot d = outcome.Details;
        return new CustomerDetailsAnswer(
            outcome.Status,
            outcome.Status is OpStatus.Ok or OpStatus.Stale
                ? new CustomerDetails(d.Version, d.BirthDay, d.BirthMonth, d.BirthYear, d.Email, d.Gender)
                : null);
    }

    private static CustomerBookRow Map(CustomerBookEntry c)
        => new()
        {
            ContactId = c.ContactId,
            Name = c.DisplayName,
            MaskedPhone = c.MaskedPhone,
            Channels = c.ChannelKinds,
            StageId = c.StageId,
            TagIds = c.TagIds,
            AssigneeIds = c.AssigneeMemberIds,
            TimesBought = c.TimesBought,
            LastPurchaseAtUtc = At(c.LastPurchaseAtUnixMs),
            LastMessageAtUtc = At(c.LastMessageAtUnixMs),
            ConversationId = c.ConversationId,
        };

    private static DateTimeOffset? At(long unixMs) => unixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs) : null;

    private sealed class Unsubscribe(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
