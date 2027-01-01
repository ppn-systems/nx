// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>Answers that arrive too late: after forgetting, closing, asking something else or asking twice.</summary>
public sealed class CustomerBookGuardTests : CustomerBookHarness
{
    [Fact]
    public async Task ARead_AnsweredAfterForgetting_BringsNobodyBack()
    {
        using CustomerBookScreen screen = await this.ScreenAsync().ConfigureAwait(true);
        TaskCompletionSource<CustomerBookOutcome> held = new();
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(held.Task);
        Task read = screen.LoadAsync(new CustomerBookQuery());

        screen.Clear();
        held.SetResult(Outcome(this.Entries));
        await read.ConfigureAwait(true);

        Assert.Empty(screen.Customers);
        Assert.False(screen.IsLoaded);
    }

    [Fact]
    public async Task Forgetting_DropsTheNamesToo()
    {
        using CustomerBookScreen screen = await this.ScreenAsync().ConfigureAwait(true);
        await screen.LoadAsync(new CustomerBookQuery()).ConfigureAwait(true);
        Assert.Equal("Đồng Nghiệp", screen.Names.NameOrDash(Colleague));

        screen.Clear();

        Assert.Equal("—", screen.Names.NameOrDash(Colleague));
    }

    [Fact]
    public async Task AnOldRefresh_DoesNotOverwriteTheRowsOfANewQuestion()
    {
        using CustomerBookScreen screen = await this.ScreenAsync().ConfigureAwait(true);
        await screen.LoadAsync(new CustomerBookQuery()).ConfigureAwait(true);
        TaskCompletionSource<CustomerBookOutcome> held = new();
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(held.Task);
        this.PushConversation!(Conversation(this.Data.An.ConversationId, this.Lan.ContactId));
        this.Time.Advance(CustomerBookScreen.Gather);
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(Task.FromResult(Outcome(this.Entries)));
        await screen.LoadAsync(new CustomerBookQuery { Order = Contracts.Omnichannel.Customers.CustomerBookOrder.Name })
            .ConfigureAwait(true);

        held.SetResult(Outcome([this.Lan with { DisplayName = "Tên cũ" }]));
        await Task.Yield();

        Assert.Equal(["Khách Lan", "Khách Minh"], screen.Customers.Select(static c => c.DisplayName));
    }

    [Fact]
    public async Task PressingMoreTwice_ReadsOnce()
    {
        using CustomerBookScreen screen = await this.ScreenAsync().ConfigureAwait(true);
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(Outcome(this.Entries, new CustomerBookPageKey(this.Minh.ContactId, 1, string.Empty))));
        await screen.LoadAsync(new CustomerBookQuery()).ConfigureAwait(true);
        TaskCompletionSource<CustomerBookOutcome> held = new();
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(held.Task);
        this.Book.ClearReceivedCalls();

        Task first = screen.LoadMoreAsync();
        Task second = screen.LoadMoreAsync();
        held.SetResult(Outcome([]));
        await Task.WhenAll(first, second).ConfigureAwait(true);

        _ = await this.Book.ReceivedWithAnyArgs(1).ListAsync(default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ACustomerAddedAfterTheFormWasClosed_IsNotOpened()
    {
        await this.ArrangeBookAsync(Handler).ConfigureAwait(true);
        CustomerAddScreen screen = new(() => this.Book, static _ => true);
        TaskCompletionSource<CustomerCreateOutcome> held = new();
        _ = this.Book.CreateAsync(default!, default).ReturnsForAnyArgs(held.Task);
        screen.Open();
        screen.Name = "Hoa";
        Task<Guid> save = screen.SaveAsync();

        screen.Close();
        held.SetResult(new CustomerCreateOutcome(OpStatus.Ok, Guid.CreateVersion7()));

        Assert.Equal(Guid.Empty, await save.ConfigureAwait(true));
    }

    [Fact]
    public async Task DetailsReadAfterForgetting_AreNotKept()
    {
        await this.ArrangeBookAsync(Handler).ConfigureAwait(true);
        CustomerDetailsScreen screen = new(() => this.Book, static _ => true);
        TaskCompletionSource<CustomerDetailsOutcome> held = new();
        _ = this.Book.GetDetailsAsync(default, default).ReturnsForAnyArgs(held.Task);
        Task read = screen.LoadAsync(this.Data.An.ContactId);

        screen.Clear();
        held.SetResult(new CustomerDetailsOutcome(OpStatus.Ok, this.Details));
        await read.ConfigureAwait(true);

        Assert.Null(screen.Details);
    }

    [Fact]
    public async Task ASaveAnsweredAfterForgetting_BringsNothingBack()
    {
        await this.ArrangeBookAsync(Handler).ConfigureAwait(true);
        CustomerDetailsScreen screen = new(() => this.Book, static _ => true);
        await screen.LoadAsync(this.Data.An.ContactId).ConfigureAwait(true);
        TaskCompletionSource<CustomerDetailsOutcome> held = new();
        _ = this.Book.SetDetailsAsync(default, default!, default).ReturnsForAnyArgs(held.Task);
        screen.Edit();
        Task<bool> save = screen.SaveAsync();

        screen.Clear();
        held.SetResult(new CustomerDetailsOutcome(OpStatus.Ok, this.Details));

        Assert.False(await save.ConfigureAwait(true));
        Assert.Null(screen.Details);
    }

    private async Task<CustomerBookScreen> ScreenAsync()
    {
        await this.ArrangeBookAsync(Lead).ConfigureAwait(true);
        CustomerBookClients clients = new(
            this.Book, this.Session.Deals, this.Session.Tags, this.Session.ChannelAccounts, this.Session.ChannelContacts, this.Session.Conversations);
        return new CustomerBookScreen(() => clients, new MemberNames(() => this.Session.Members, this.Admin.Can), new DealPipelineCatalog(static () => Me), this.Admin.Can, this.Time);
    }
}
