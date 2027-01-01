// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>The book of customers in memory, with every call recorded and every answer in the test's hands.</summary>
internal sealed class FakeCustomerBook : ICustomerBook
{
    private Action<Guid, string, string>? _contact;

    public List<CustomerBookRow> Customers { get; } = [];

    /// <summary>Answers a read instead of <see cref="Customers"/> as one page.</summary>
    public Func<CustomerBookRequest, CustomerBookKey?, CustomerBookPage>? Page { get; set; }

    public OpStatus Status { get; set; } = OpStatus.Ok;

    public List<(CustomerBookRequest Request, CustomerBookKey? After)> Requests { get; } = [];

    /// <summary>Holds the next read; it answers with what was there when it was asked.</summary>
    public TaskCompletionSource? HoldPage { get; set; }

    public List<NewCustomer> Added { get; } = [];

    public CustomerAddOutcome AddAnswer { get; set; } = new(OpStatus.Ok, Guid.Parse("01930000-0000-7000-8000-00000000b001"));

    public TaskCompletionSource? HoldAdd { get; set; }

    public CustomerDetailsAnswer Details { get; set; } = new(OpStatus.Ok, new CustomerDetails(4, 5, 3, 1990, "lan@example.com", MemberGender.Female));

    public CustomerDetailsAnswer? SaveAnswer { get; set; }

    public List<(Guid Contact, CustomerDetails Details)> Saved { get; } = [];

    public List<Guid> DetailsRead { get; } = [];

    public TaskCompletionSource? HoldDetails { get; set; }

    public TaskCompletionSource? HoldSave { get; set; }

    public CustomerContact Contact { get; set; } = new(OpStatus.Ok, "Lan Nguyễn", "0900000123");

    public List<Guid> ContactsRead { get; } = [];

    public int ContactListeners { get; private set; }

    public List<CustomerChannelAccount> Accounts { get; } = [];

    public IReadOnlyList<CustomerChannelAccount> ChannelAccounts => this.Accounts;

    public async Task<CustomerBookPage> LoadPageAsync(CustomerBookRequest request, CustomerBookKey? after, CancellationToken ct = default)
    {
        this.Requests.Add((request, after));
        CustomerBookPage answer = this.Page?.Invoke(request, after)
            ?? new CustomerBookPage(this.Status, this.Status == OpStatus.Ok ? [.. this.Customers] : [], null, this.Customers.Count);
        if (this.HoldPage is { } hold)
        {
            this.HoldPage = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public async Task<CustomerAddOutcome> AddAsync(NewCustomer customer, CancellationToken ct = default)
    {
        this.Added.Add(customer);
        CustomerAddOutcome answer = this.AddAnswer;
        if (this.HoldAdd is { } hold)
        {
            this.HoldAdd = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public async Task<CustomerDetailsAnswer> LoadDetailsAsync(Guid contactId, CancellationToken ct = default)
    {
        this.DetailsRead.Add(contactId);
        CustomerDetailsAnswer answer = this.Details;
        if (this.HoldDetails is { } hold)
        {
            this.HoldDetails = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public async Task<CustomerDetailsAnswer> SaveDetailsAsync(Guid contactId, CustomerDetails details, CancellationToken ct = default)
    {
        this.Saved.Add((contactId, details));
        CustomerDetailsAnswer answer = this.SaveAnswer ?? new(OpStatus.Ok, details with { Version = details.Version + 1 });
        if (this.HoldSave is { } hold)
        {
            this.HoldSave = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public Task<CustomerContact> LoadContactAsync(Guid contactId, CancellationToken ct = default)
    {
        this.ContactsRead.Add(contactId);
        return Task.FromResult(this.Contact);
    }

    public IDisposable SubscribeContactChanged(Action<Guid, string, string> onChanged)
    {
        this._contact += onChanged;
        this.ContactListeners++;
        return new Subscription(() =>
        {
            this._contact -= onChanged;
            this.ContactListeners--;
        });
    }

    public void PushContact(Guid contactId, string name, string phone) => this._contact?.Invoke(contactId, name, phone);

    private sealed class Subscription(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref this._end, null)?.Invoke();
    }
}
