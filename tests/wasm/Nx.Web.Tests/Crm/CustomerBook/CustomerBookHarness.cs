// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>The CRM harness with a book of customers behind it, and the customers page shown on the table.</summary>
public abstract class CustomerBookHarness : CrmHarness
{
    internal const string Address = "customers?view=all";

    internal ICustomerBookSocketClient Book { get; private set; } = default!;

    internal List<CustomerBookFilter> Asked { get; } = [];

    internal List<CustomerBookEntry> Entries { get; private set; } = [];

    internal ChannelAccountSnapshot Account { get; } = new(
        Guid.CreateVersion7(), ChannelKind.ZaloPersonal, "Trang bán hàng", ChannelAccountState.Active, string.Empty, 0);

    /// <summary>The customer with everything filled in.</summary>
    internal CustomerBookEntry Lan => this.Entries[0];

    /// <summary>The customer added by hand: a name and nothing else.</summary>
    internal CustomerBookEntry Minh => this.Entries[1];

    internal Action<ConversationSnapshot>? PushConversation { get; private set; }

    internal Action<Guid>? PushRemoval { get; private set; }

    internal Action<IReadOnlyList<TagSnapshot>>? PushTags { get; private set; }

    internal IDisposable ConversationSubscription { get; } = Substitute.For<IDisposable>();

    internal CustomerDetailsSnapshot Details { get; set; } = new(3, 2, 9, 0, "lan@example.com", MemberGender.Female);

    internal async Task<DomRenderer> ShowBookAsync(string[] permissions, string address = Address, Action? arrange = null)
    {
        await this.ArrangeBookAsync(permissions, address).ConfigureAwait(true);
        arrange?.Invoke();
        return await this.RenderAsync<Customers>().ConfigureAwait(true);
    }

    internal async Task ArrangeBookAsync(string[] permissions, string address = Address)
    {
        await this.SignInAsync(permissions, address).ConfigureAwait(true);
        long now = this.Data.Now;
        this.Entries =
        [
            new(this.Data.An.ContactId, "Khách Lan", "•••123", [ChannelKind.ZaloPersonal], New.StageId, [this.Data.Tag.TagId], [Colleague],
                2, now - 172_800_000, now - 3_600_000, now - 900_000_000, this.Data.An.ConversationId),
            new(Guid.CreateVersion7(), "Khách Minh", string.Empty, [], Guid.Empty, [], [], 0, 0, 0, now - 1_000, Guid.Empty),
        ];
        this.Book = this.Session.CustomerBook;
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            if (call.ArgAt<CustomerBookFilter>(0) is { } filter)
            {
                this.Asked.Add(filter);
            }

            return Task.FromResult(Outcome(this.Entries));
        });
        _ = this.Book.GetDetailsAsync(default, default).ReturnsForAnyArgs(_ => Task.FromResult(new CustomerDetailsOutcome(OpStatus.Ok, this.Details)));
        _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(default)
            .ReturnsForAnyArgs(_ => Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [this.Account], false)));
        _ = this.Data.Conversations.SubscribeConversationChanged(Arg.Do<Action<ConversationSnapshot>>(cb => this.PushConversation = cb))
            .Returns(this.ConversationSubscription);
        _ = this.Data.Conversations.SubscribeConversationRemoved(Arg.Do<Action<Guid>>(cb => this.PushRemoval = cb))
            .Returns(Substitute.For<IDisposable>());
        _ = this.Data.Tags.SubscribeTagsChanged(Arg.Do<Action<IReadOnlyList<TagSnapshot>>>(cb => this.PushTags = cb))
            .Returns(Substitute.For<IDisposable>());
    }

    internal static CustomerBookOutcome Outcome(
        IReadOnlyList<CustomerBookEntry> rows, CustomerBookPageKey? next = null, int? total = null, bool more = false)
        => new(OpStatus.Ok, [.. rows], next, total ?? rows.Count, more);

    internal CustomerBookFilter LastAsked => this.Asked[^1];

    internal static async Task<IReadOnlyList<DomNode>> RowsAsync(DomRenderer page)
    {
        DomNode? table = await page.FindAsync(static n => n.Attribute("id") == "book-table").ConfigureAwait(true);
        return table is null ? [] : [.. table.All().Where(static n => n.Tag == "tbody").SelectMany(static b => b.All()).Where(static n => n.Tag == "tr")];
    }

    internal static async Task<string[]> NamesAsync(DomRenderer page)
        => [.. (await RowsAsync(page).ConfigureAwait(true)).Select(static r => r.All().Single(static n => n.Tag == "a").Text.Trim())];

    internal static async Task ClickAsync(DomRenderer page, string id)
        => await page.ClickAsync(await page.ByIdAsync(id).ConfigureAwait(true)).ConfigureAwait(true);

    internal static async Task TypeAsync(DomRenderer page, string id, string value, string handler = "onchange")
        => await page.RaiseAsync(await page.ByIdAsync(id).ConfigureAwait(true), handler, new ChangeEventArgs { Value = value }).ConfigureAwait(true);

    internal static async Task SubmitAsync(DomRenderer page, string formId)
        => await page.RaiseAsync(await page.ByIdAsync(formId).ConfigureAwait(true), "onsubmit", EventArgs.Empty).ConfigureAwait(true);

    /// <summary>Moves the clock on the renderer, so that what a timer starts renders there.</summary>
    internal async Task PassAsync(DomRenderer page, TimeSpan time)
        => await page.Dispatcher.InvokeAsync(() => this.Time.Advance(time)).ConfigureAwait(true);

    /// <summary>Sends a push on the renderer's thread, as the portal has only one.</summary>
    internal static Task PushAsync(DomRenderer page, Action push) => page.Dispatcher.InvokeAsync(push);

    internal static ConversationSnapshot Conversation(Guid id, Guid contact)
        => new(id, Guid.CreateVersion7(), ChannelKind.ZaloPersonal, contact, "Khách Lan", Guid.Empty, 1, 1, 0, 0, string.Empty, [], []);
}
