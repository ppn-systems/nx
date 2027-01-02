// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Session;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>The table of all customers on the customers page: what it shows, asks and forgets.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomerBookPageTests : CustomerBookHarness
{
    private static readonly string[] s_fourTags = ["Một", "Hai", "Ba", "Bốn"];

    [Fact]
    public async Task TheSwitch_HasTwoViews_AndTheBookIsInTheAddress()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, "customers").ConfigureAwait(true);
        _ = await page.ByIdAsync("crm-board").ConfigureAwait(true);
        _ = await this.Book.DidNotReceiveWithAnyArgs().ListAsync(default!, default, default).ConfigureAwait(true);

        await ClickAsync(page, "crm-view-book").ConfigureAwait(true);

        Assert.EndsWith("customers?view=all", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal("true", (await page.ByIdAsync("crm-view-book").ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.Equal("false", (await page.ByIdAsync("crm-view-board").ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-board").ConfigureAwait(true));
        Assert.Equal(["Khách Lan", "Khách Minh"], await NamesAsync(page).ConfigureAwait(true));

        // The board holds nothing and reads nothing while it is not shown.
        this.Data.Customers.ClearReceivedCalls();
        this.Data.TaskSubscription.Received(1).Dispose();
        await PushAsync(page, () => this.Data.PushDeal!(this.Data.An.Deal!)).ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().ListCustomersAsync(default!, default, default).ConfigureAwait(true);

        await ClickAsync(page, "crm-view-board").ConfigureAwait(true);

        Assert.EndsWith("/customers", this.Navigation.Uri, StringComparison.Ordinal);
        _ = await page.ByIdAsync("crm-board").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-table").ConfigureAwait(true));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-view-list").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnOldAddressThatNamesTheList_OpensTheBook()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, "customers?view=list").ConfigureAwait(true);

        _ = await page.ByIdAsync("book-table").ConfigureAwait(true);
        Assert.Equal("true", (await page.ByIdAsync("crm-view-book").ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-list").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheCustomerCell_HasOneLink_AndTheChannelStandsOutsideIt()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);

        DomNode cell = (await RowsAsync(page).ConfigureAwait(true))[0].Children.First(static n => n.Tag == "td");

        DomNode link = Assert.Single(cell.All(), static n => n.Tag == "a");
        Assert.Equal("Khách Lan", link.Text.Trim());
        Assert.Equal("Channels_Kind_Zalo", Assert.Single(cell.All(), static n => n.HasClass("cell-sub")).Text.Trim());
    }

    [Theory]
    [InlineData(0, 0, "—")]
    [InlineData(1, 1772928000000L, "1 lần, gần nhất 08/03/2026")]
    [InlineData(3, 1772928000000L, "3 lần, gần nhất 08/03/2026")]
    [InlineData(2, 0, "2 lần")]
    public async Task TheBoughtCell_SaysHowOften_AndWhenLast(int times, long last, string said)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo format = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            DomRenderer page = await this.ShowBookAsync(
                Reader, arrange: () => this.Entries[0] = this.Entries[0] with { TimesBought = times, LastPurchaseAtUnixMs = last }).ConfigureAwait(true);

            DomNode cell = (await RowsAsync(page).ConfigureAwait(true))[0].All().Single(static n => n.HasClass("book__bought"));

            Assert.Equal(said, cell.Text.Trim());
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = format;
        }
    }

    [Fact]
    public async Task ARow_ShowsItsColumns_TheNumberAsTheServerSendsIt_AndNoAmount()
    {
        DomRenderer page = await this.ShowBookAsync(Lead).ConfigureAwait(true);

        IReadOnlyList<DomNode> rows = await RowsAsync(page).ConfigureAwait(true);
        DomNode[] cells = [.. rows[0].Children.Where(static n => n.Tag == "td")];

        Assert.Equal(
            ["•••123", "Mới", "Khách quen", "Đồng Nghiệp", "Book_TimesLast", "10/03/2026"],
            cells.Skip(1).Select(static c => c.Text.Trim()));
        DomNode link = cells[0].All().Single(static n => n.Tag == "a");
        Assert.Equal($"customers/{this.Lan.ContactId}", link.Attribute("href"));
        Assert.DoesNotContain(cells, static c => c.HasClass("cell-empty"));

        // What is not filled in is a dash in the table and is left out of the card of a narrow screen.
        DomNode[] bare = [.. rows[1].Children.Where(static n => n.Tag == "td")];
        Assert.Equal(["Khách Minh", "—", "—", "—", "—", "—", "—"], bare.Select(static c => c.Text.Trim()));
        Assert.All(bare.Skip(1), static c => Assert.True(c.HasClass("cell-empty"), c.Text));
        Assert.DoesNotContain("₫", (await page.ByIdAsync("book-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal("Book_Count", (await page.ByIdAsync("book-count").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task ARowShowsTwoTagsWithTheirNames_AndCountsTheRest()
    {
        TagSnapshot[] tags = [.. s_fourTags.Select((name, i) => new TagSnapshot(Guid.CreateVersion7(), name, 0xFF1E88E5, i, false))];
        DomRenderer page = await this.ShowBookAsync(Reader, arrange: () =>
        {
            _ = this.Data.Tags.ListTagsAsync(default, default).ReturnsForAnyArgs(Task.FromResult(new ListTagsOutcome(OpStatus.Ok, tags)));
            this.Entries[0] = this.Entries[0] with { TagIds = [.. tags.Select(static t => t.TagId)] };
        }).ConfigureAwait(true);

        DomNode cell = (await RowsAsync(page).ConfigureAwait(true))[0].All().Single(static n => n.HasClass("book__tags"));

        Assert.Equal(["Một", "Hai"], cell.All().Where(static n => n.HasClass("tag-chip")).Select(static n => n.Text.Trim()));
        DomNode more = cell.All().Single(static n => n.HasClass("book__more"));
        Assert.StartsWith("+2", more.Text.Trim(), StringComparison.Ordinal);
        Assert.Equal("Ba, Bốn", more.Attribute("title"));
    }

    [Fact]
    public void ASmallNumberFound_IsWrittenAsIs()
        => Assert.Equal("7", CrmText.Amount(7));

    [Fact]
    public async Task OnlyTheHeadsTheServerCanOrderBy_AreButtons_AndShowTheDirection()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);
        DomNode table = await page.ByIdAsync("book-table").ConfigureAwait(true);
        Assert.Equal(
            ["book-sort-Name", "book-sort-TimesBought", "book-sort-LastMessage"],
            table.All().Where(static n => n.HasClass("grid__sort")).Select(static n => n.Attribute("id")));
        Assert.Equal("descending", await SortOfAsync(page, "book-sort-LastMessage").ConfigureAwait(true));

        await ClickAsync(page, "book-sort-Name").ConfigureAwait(true);

        Assert.EndsWith("customers?view=all&order=name&dir=asc", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal((CustomerBookOrder.Name, true), (this.LastAsked.Order, this.LastAsked.Ascending));
        Assert.Equal("ascending", await SortOfAsync(page, "book-sort-Name").ConfigureAwait(true));
        Assert.Null(await SortOfAsync(page, "book-sort-LastMessage").ConfigureAwait(true));

        await ClickAsync(page, "book-sort-Name").ConfigureAwait(true);

        Assert.Equal((CustomerBookOrder.Name, false), (this.LastAsked.Order, this.LastAsked.Ascending));
        Assert.Equal("descending", await SortOfAsync(page, "book-sort-Name").ConfigureAwait(true));

        await ClickAsync(page, "book-sort-TimesBought").ConfigureAwait(true);
        Assert.Equal((CustomerBookOrder.TimesBought, false), (this.LastAsked.Order, this.LastAsked.Ascending));

        // The last message is newest first only.
        await ClickAsync(page, "book-sort-LastMessage").ConfigureAwait(true);
        await ClickAsync(page, "book-sort-LastMessage").ConfigureAwait(true);
        Assert.Equal((CustomerBookOrder.LastMessage, false), (this.LastAsked.Order, this.LastAsked.Ascending));
        Assert.EndsWith("customers?view=all", this.Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOrder_FlipsOnlyWhereTheServerKnowsBothDirections_AndOutlivesTheFilters()
    {
        CustomerBookQuery named = new CustomerBookQuery { Bought = CustomerBoughtFilter.Bought }.OrderedBy(CustomerBookOrder.Name);

        Assert.False(new CustomerBookQuery().OrderedBy(CustomerBookOrder.LastMessage).Ascending);
        Assert.Equal(new CustomerBookQuery { Order = CustomerBookOrder.Name, Ascending = true }.ToAddress(), named.WithoutFilters().ToAddress());
    }

    [Fact]
    public async Task TheFilterButton_OpensThePanelThatHoldsTheFilters()
    {
        DomRenderer page = await this.ShowBookAsync(Lead).ConfigureAwait(true);

        string? target = (await page.ByIdAsync("book-filter").ConfigureAwait(true)).Attribute("popovertarget");
        DomNode? panel = await page.FindAsync(n => n.Attribute("popover") == "auto" && n.Attribute("id") == target).ConfigureAwait(true);

        Assert.NotNull(panel);
        Assert.Contains(panel.All(), static n => n.Attribute("id") == "book-step-panel");
        Assert.Contains(panel.All(), static n => n.Attribute("id") == "book-bought");
    }

    [Fact]
    public async Task EachFilter_GoesToTheAddressAndTheServer_IsCounted_AndIsCleared()
    {
        DomRenderer page = await this.ShowBookAsync(Lead).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-filter-count").ConfigureAwait(true));

        await TypeAsync(page, "book-step", Advise.StageId.ToString()).ConfigureAwait(true);
        await this.CheckAsync(page, this.Data.Tag.TagId).ConfigureAwait(true);
        await TypeAsync(page, "book-person", "none").ConfigureAwait(true);
        Assert.True(this.LastAsked.Unassigned);
        await TypeAsync(page, "book-person", Me.ToString()).ConfigureAwait(true);
        await TypeAsync(page, "book-phone", nameof(InboxPhoneFilter.WithoutPhone)).ConfigureAwait(true);
        await this.CheckAsync(page, this.Account.ChannelAccountId).ConfigureAwait(true);
        await TypeAsync(page, "book-bought", nameof(CustomerBoughtFilter.Bought)).ConfigureAwait(true);
        await TypeAsync(page, "book-from", "2026-03-01").ConfigureAwait(true);
        await TypeAsync(page, "book-to", "2026-03-05").ConfigureAwait(true);
        await TypeAsync(page, "book-order", nameof(CustomerBookOrder.Added)).ConfigureAwait(true);

        CustomerBookFilter asked = this.LastAsked;
        Assert.Equal(Advise.StageId, asked.StageId);
        Assert.Equal([this.Data.Tag.TagId], asked.TagIds!);
        Assert.Equal(Me, asked.AssigneeMemberId);
        Assert.False(asked.Unassigned);
        Assert.Equal(InboxPhoneFilter.WithoutPhone, asked.Phone);
        Assert.Equal([this.Account.ChannelAccountId], asked.ChannelAccountIds!);
        Assert.Equal(CustomerBoughtFilter.Bought, asked.Bought);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), asked.AddedFromUnixMs);

        // The last day is part of what is asked.
        Assert.Equal(new DateTimeOffset(2026, 3, 6, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), asked.AddedToUnixMs);
        Assert.Equal((CustomerBookOrder.Added, false), (asked.Order, asked.Ascending));
        Assert.EndsWith(
            $"customers?view=all&step={Advise.StageId}&tags={this.Data.Tag.TagId}&person={Me}&phone=no&channel={this.Account.ChannelAccountId}"
                + "&bought=yes&from=2026-03-01&to=2026-03-05&order=added",
            this.Navigation.Uri,
            StringComparison.Ordinal);
        Assert.Equal("7", (await page.ByIdAsync("book-filter-count").ConfigureAwait(true)).Text.Trim());

        await ClickAsync(page, "book-clear").ConfigureAwait(true);

        Assert.EndsWith("customers?view=all&order=added", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal(0, this.LastAsked.AddedFromUnixMs);
        Assert.Equal(Guid.Empty, this.LastAsked.StageId);
        Assert.Empty(this.LastAsked.TagIds!);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-filter-count").ConfigureAwait(true));
    }

    [Fact]
    public async Task AColleagueFoundByName_IsAskedFor()
    {
        DomRenderer page = await this.ShowBookAsync(Lead).ConfigureAwait(true);
        await TypeAsync(page, "book-member", "Đồng", "oninput").ConfigureAwait(true);
        DomNode? colleague = null;
        for (int i = 0; i < 100 && colleague is null; i++)
        {
            await this.PassAsync(page, TimeSpan.FromMilliseconds(500)).ConfigureAwait(true);
            colleague = await page.FindAsync(static n => n.HasClass("menu__item") && n.Text.Trim() == "Đồng Nghiệp").ConfigureAwait(true);
        }

        await page.ClickAsync(colleague!).ConfigureAwait(true);

        Assert.Equal(Colleague, this.LastAsked.AssigneeMemberId);
        Assert.Contains((await page.ByIdAsync("book-person").ConfigureAwait(true)).All(), n => n.Tag == "option" && n.Text.Trim() == "Đồng Nghiệp");
    }

    [Fact]
    public async Task APersonInTheAddress_IsNamed_AlsoWhenNoRowNamesThem()
    {
        DomRenderer page = await this.ShowBookAsync(Lead, $"{Address}&person={Me}", () => this.Entries.RemoveAt(0)).ConfigureAwait(true);
        await TypeAsync(page, "book-person", Colleague.ToString()).ConfigureAwait(true);

        DomNode select = await page.ByIdAsync("book-person").ConfigureAwait(true);

        Assert.Contains(select.All(), static n => n.Tag == "option" && n.Text.Trim() == "Đồng Nghiệp");
    }

    [Fact]
    public async Task AReload_ReadsTheViewAndTheFiltersFromTheAddress()
    {
        string address = $"customers?view=all&step={New.StageId}&person=none&phone=yes&bought=no&order=times&dir=asc";

        DomRenderer page = await this.ShowBookAsync(Reader, address).ConfigureAwait(true);

        CustomerBookFilter asked = Assert.Single(this.Asked);
        Assert.Equal((New.StageId, true, InboxPhoneFilter.WithPhone, CustomerBoughtFilter.NotBought), (asked.StageId, asked.Unassigned, asked.Phone, asked.Bought));
        Assert.Equal((CustomerBookOrder.TimesBought, true), (asked.Order, asked.Ascending));
        Assert.Equal("4", (await page.ByIdAsync("book-filter-count").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("ascending", await SortOfAsync(page, "book-sort-TimesBought").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheSearch_IsSentWhenTypingPauses_AndIsInNoAddressNoStoreAndNoScriptCall()
    {
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);

        await TypeAsync(page, "book-search", "Khách L", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(299)).ConfigureAwait(true);
        _ = Assert.Single(this.Asked);
        await TypeAsync(page, "book-search", " 0912345123 ", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);

        Assert.Equal(2, this.Asked.Count);
        Assert.Equal("0912345123", this.LastAsked.Text);
        string sent = string.Join('\n', this.Js.Calls.Select(static c => c.Identifier + " " + c.Arguments))
            + string.Join('\n', this.Navigation.Visited) + this.Navigation.Uri
            + JsonSerializer.Serialize(new[] { this.Vault.Local, this.Vault.SessionStore });
        Assert.All(["Khách", "0912345123", "Lan"], secret => Assert.DoesNotContain(secret, sent, StringComparison.Ordinal));

        // A filter keeps the text; leaving the page drops it.
        await ClickAsync(page, "book-sort-Name").ConfigureAwait(true);
        Assert.Equal("0912345123", this.LastAsked.Text);
        await ClickAsync(page, "crm-view-board").ConfigureAwait(true);
        await ClickAsync(page, "crm-view-book").ConfigureAwait(true);
        Assert.Equal(string.Empty, this.LastAsked.Text);
        Assert.Equal(string.Empty, (await page.ByIdAsync("book-search").ConfigureAwait(true)).Attribute("value"));
    }

    [Fact]
    public async Task AnAnswerToAnOlderQuestion_NeverLands()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);
        TaskCompletionSource<CustomerBookOutcome> first = new();
        TaskCompletionSource<CustomerBookOutcome> second = new();
        Queue<TaskCompletionSource<CustomerBookOutcome>> answers = new([first, second]);
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(_ => answers.Dequeue().Task);

        await TypeAsync(page, "book-search", "La", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);

        // More is typed while the first is on its way: its answer no longer fits the box.
        await TypeAsync(page, "book-search", "Minh", "oninput").ConfigureAwait(true);
        // Set from a thread of the pool, so that what waits for it has run when this returns.
        await Task.Run(() => first.SetResult(Outcome([this.Lan with { DisplayName = "Cũ" }]))).ConfigureAwait(true);
        Assert.DoesNotContain("Cũ", await NamesAsync(page).ConfigureAwait(true));

        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
        await PushAsync(page, () => second.SetResult(Outcome([this.Minh]))).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => (await NamesAsync(page).ConfigureAwait(true)).SequenceEqual(["Khách Minh"])).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheAddressNamesThePage_AndTheServerIsAskedForFiftyOfIt()
    {
        DomRenderer page = await this.ShowBookAsync(
            Reader, Address + "&page=2", () => _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(call =>
            {
                if (call.ArgAt<CustomerBookFilter>(0) is { } filter)
                {
                    this.Asked.Add(filter);
                }

                return Task.FromResult(Outcome(this.Entries, total: 120));
            })).ConfigureAwait(true);

        Assert.Equal((2, 50), (this.LastAsked.Page, this.LastAsked.Limit));
        Assert.Contains("page=2", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("pager__page") && n.Attribute("aria-current") == "page" && n.Text.Trim() == "2");
    }

    [Fact]
    public async Task WhileSearching_APageIsTurnedWithoutEnteringTheAddress()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, arrange: () => _ = this.Book.ListAsync(default!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                if (call.ArgAt<CustomerBookFilter>(0) is { } filter)
                {
                    this.Asked.Add(filter);
                }

                return Task.FromResult(Outcome(this.Entries, total: 120));
            })).ConfigureAwait(true);

        await TypeAsync(page, "book-search", "Khách", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("pager__page") && n.Text.Trim() == "2").ConfigureAwait(true))!).ConfigureAwait(true);

        Assert.Equal(("Khách", 2), (this.LastAsked.Text, this.LastAsked.Page));
        Assert.DoesNotContain("page=", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.DoesNotContain(this.Navigation.Visited, static uri => uri.Contains("page=", StringComparison.Ordinal) || uri.Contains("Kh", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APageTurn_ReadsOncePerPress()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, arrange: () => _ = this.Book.ListAsync(default!, default, default)
            .ReturnsForAnyArgs(call => Task.FromResult(Outcome(this.Entries, total: 120)))).ConfigureAwait(true);
        await TypeAsync(page, "book-search", "Khách", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);

        foreach (string number in new[] { "2", "3" })
        {
            this.Book.ClearReceivedCalls();
            await page.ClickAsync((await page.FindAsync(n => n.HasClass("pager__page") && n.Text.Trim() == number).ConfigureAwait(true))!).ConfigureAwait(true);

            _ = await this.Book.ReceivedWithAnyArgs(1).ListAsync(default!, default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ALiveChange_ReadsThePageShown_AndStaysOnIt()
    {
        DomRenderer page = await this.ShowBookAsync(
            Reader, Address + "&page=2", () => _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(call =>
            {
                if (call.ArgAt<CustomerBookFilter>(0) is { } filter)
                {
                    this.Asked.Add(filter);
                }

                return Task.FromResult(Outcome(this.Entries, total: 120));
            })).ConfigureAwait(true);
        int asked = this.Asked.Count;

        await PushAsync(page, () => this.Data.PushDeal!(this.Data.DealOf(this.Minh.ContactId, Quote.StageId))).ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

        Assert.Equal(asked + 1, this.Asked.Count);
        Assert.Equal(2, this.LastAsked.Page);
        Assert.Contains("page=2", this.Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASearchOnTheBoard_ShowsTheHitsAsTheList_AndClearingItBringsTheBoardBack_WithItsFilters()
    {
        DomRenderer page = await this.ShowBookAsync(Lead, "customers?mine=1").ConfigureAwait(true);
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "crm-board").ConfigureAwait(true));

        await TypeAsync(page, "book-search", "Lan", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => (await RowsAsync(page).ConfigureAwait(true)).Count > 0).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-board").ConfigureAwait(true));
        Assert.Equal("Lan", this.LastAsked.Text);
        Assert.DoesNotContain(this.Navigation.Visited, static uri => uri.Contains("Lan", StringComparison.Ordinal));

        await TypeAsync(page, "book-search", string.Empty, "oninput").ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "crm-board").ConfigureAwait(true) is not null).ConfigureAwait(true);

        Assert.EndsWith("customers?mine=1", this.Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChangedCustomer_IsUpdatedWhereItStands_AndNoRowMovesOrComes()
    {
        DomRenderer page = await this.ShowBookAsync(Lead).ConfigureAwait(true);
        _ = Assert.Single(this.Asked);

        // Another customer is not read for.
        await PushAsync(page, () => this.Data.PushDeal!(this.Data.DealOf(Guid.CreateVersion7(), Quote.StageId))).ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        _ = Assert.Single(this.Asked);

        // The step is shown at once; the rest is read again, and the server's other order is not taken over.
        CustomerBookEntry newcomer = this.Minh with { ContactId = Guid.CreateVersion7(), DisplayName = "Khách Mới Đến" };
        await PushAsync(page, () => this.Data.PushDeal!(this.Data.DealOf(this.Minh.ContactId, Quote.StageId))).ConfigureAwait(true);
        Assert.Contains("Báo giá", (await RowsAsync(page).ConfigureAwait(true))[1].Text, StringComparison.Ordinal);
        this.Entries.Clear();
        this.Entries.Add(newcomer);
        this.Entries.Add(new(
            this.Data.An.ContactId,
            "Khách Lan", "•••123", [ChannelKind.ZaloPersonal], Advise.StageId, [], [Me], 3, 0, 0, 0, this.Data.An.ConversationId));
        await this.PassAsync(page, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

        Assert.Equal(2, this.Asked.Count);
        Assert.Equal(["Khách Lan", "Khách Minh"], await NamesAsync(page).ConfigureAwait(true));
        DomNode lan = (await RowsAsync(page).ConfigureAwait(true))[0];
        Assert.Contains("Tư vấn", lan.Text, StringComparison.Ordinal);
        Assert.Contains("Tôi Nguyễn", lan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANewName_AnAssignment_AndALostConversation_ReachTheRow()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushContact!(new ChannelContactSnapshot(this.Lan.ContactId, "Chị Lan", CrmData.Phone))).ConfigureAwait(true);
        Assert.Equal(["Chị Lan", "Khách Minh"], await NamesAsync(page).ConfigureAwait(true));

        // The number is never taken from a push: the table shows what the server masked.
        Assert.DoesNotContain(CrmData.Phone, (await page.ByIdAsync("book-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        await this.PassAsync(page, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        this.Asked.Clear();

        await PushAsync(page, () => this.PushConversation!(Conversation(this.Data.An.ConversationId, this.Lan.ContactId))).ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        _ = Assert.Single(this.Asked);

        this.Entries.RemoveAt(0);
        await PushAsync(page, () => this.PushRemoval!(this.Data.An.ConversationId)).ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        Assert.Equal(["Khách Minh"], await NamesAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task ARenamedTag_ShowsItsNewName()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);

        await PushAsync(page, () => this.PushTags!([this.Data.Tag with { Name = "Khách sỉ" }])).ConfigureAwait(true);

        Assert.Contains("Khách sỉ", (await RowsAsync(page).ConfigureAwait(true))[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LosingTheRightToRead_DropsTheCustomers_TheSearch_AndTheForm()
    {
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        await TypeAsync(page, "book-search", "Lan", "oninput").ConfigureAwait(true);
        await this.PassAsync(page, TimeSpan.FromMilliseconds(300)).ConfigureAwait(true);
        await ClickAsync(page, "book-add").ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);

        await PortalPageHarness.UntilAsync(async () => (await RowsAsync(page).ConfigureAwait(true)).Count == 0).ConfigureAwait(true);
        Assert.Equal(string.Empty, (await page.ByIdAsync("book-search").ConfigureAwait(true)).Attribute("value"));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add-form").ConfigureAwait(true));
    }

    [Fact]
    public async Task SigningOut_DropsTheCustomers_AndLeavingEndsTheSubscriptions()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);

        await PortalPageHarness.UntilAsync(async () => (await RowsAsync(page).ConfigureAwait(true)).Count == 0).ConfigureAwait(true);
        await ClickAsync(page, "crm-view-board").ConfigureAwait(true);
        this.ConversationSubscription.Received(1).Dispose();
    }

    [Fact]
    public async Task AfterAReconnect_TheTableReadsAgain()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);
        _ = Assert.Single(this.Asked);
        bool lost = false;
        this.Admin.Changed += () =>
        {
            if (this.Admin.IsOffline)
            {
                lost = true;
                _ = this.Session.IsNegotiated.Returns(true);
            }
        };
        _ = this.Session.IsNegotiated.Returns(false);
        await PortalPageHarness.UntilAsync(
            async () =>
            {
                await this.PassAsync(page, TimeSpan.FromSeconds(3)).ConfigureAwait(true);
                return lost && !this.Admin.IsOffline && this.Asked.Count >= 2;
            }).ConfigureAwait(true);

        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().ListCustomersAsync(default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public void AnAddress_AsksForNoMoreTagsOrAccountsThanTheWireTakes()
    {
        string ids = string.Join(',', Enumerable.Range(0, 30).Select(static _ => Guid.CreateVersion7()));

        CustomerBookQuery read = CustomerBookQuery.Parse($"customers?view=all&tags={ids}&channel={ids}");

        Assert.Equal((ListCustomerBook.MaxTagIds, ListCustomerBook.MaxChannelAccountIds), (read.TagIds.Count, read.ChannelAccountIds.Count));
    }

    [Theory]
    [InlineData("tags", ListCustomerBook.MaxTagIds)]
    [InlineData("channel", ListCustomerBook.MaxChannelAccountIds)]
    public async Task AFullList_TakesNoFurtherTick_AndATickedBoxCanBeCleared(string list, int most)
    {
        Guid[] all = [.. Enumerable.Range(0, most + 1).Select(static _ => Guid.CreateVersion7())];
        DomRenderer page = await this.ShowBookAsync(
            Reader,
            $"{Address}&{list}={string.Join(',', all.Take(most - 1))}",
            () =>
            {
                // The boxes are found by id, so the other list must not hold the same ones.
                TagSnapshot[] tags = list == "tags" ? [.. all.Select((id, i) => this.Data.Tag with { TagId = id, Name = "Nhãn " + i })] : [];
                ChannelAccountSnapshot[] accounts = list == "tags" ? [] : [.. all.Select(id => this.Account with { ChannelAccountId = id })];
                _ = this.Data.Tags.ListTagsAsync(default, default).ReturnsForAnyArgs(Task.FromResult(new ListTagsOutcome(OpStatus.Ok, tags)));
                _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(default)
                    .ReturnsForAnyArgs(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, accounts, false)));
            }).ConfigureAwait(true);
        Assert.False(await BoxDisabledAsync(page, all[most]).ConfigureAwait(true));

        await this.CheckAsync(page, all[most - 1]).ConfigureAwait(true);

        Assert.True(await BoxDisabledAsync(page, all[most]).ConfigureAwait(true));
        Assert.False(await BoxDisabledAsync(page, all[0]).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheDirection_CanBeChangedInTheFilters_WhereTheServerKnowsBoth()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-direction").ConfigureAwait(true));

        await TypeAsync(page, "book-order", nameof(CustomerBookOrder.Name)).ConfigureAwait(true);
        await TypeAsync(page, "book-direction", "desc").ConfigureAwait(true);
        Assert.Equal((CustomerBookOrder.Name, false), (this.LastAsked.Order, this.LastAsked.Ascending));

        await TypeAsync(page, "book-direction", "asc").ConfigureAwait(true);
        Assert.True(this.LastAsked.Ascending);
    }

    [Fact]
    public async Task TheNameOfANewCustomer_IsNoLongerThanTheServerKeeps()
    {
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "book-add").ConfigureAwait(true);

        Assert.Equal("100", (await page.ByIdAsync("book-add-name").ConfigureAwait(true)).Attribute("maxlength"));
    }

    [Fact]
    public void TheLastMessage_IsNeverAskedOldestFirst()
        => Assert.False(CustomerBookQuery.Parse("customers?view=all&dir=asc").Ascending);

    [Fact]
    public async Task SigningOut_ForgetsHowTheCustomersWereLookedAt()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, $"{Address}&step={Advise.StageId}").ConfigureAwait(true);
        CrmViewState view = (CrmViewState)this.Provider.GetService(typeof(CrmViewState))!;
        view.Opened = (this.Lan.ContactId, this.Lan.ConversationId);
        view.Query = new CrmQuery { StageId = Advise.StageId };
        view.ShowsList = true;
        view.ShownStageId = Advise.StageId;
        Assert.Equal(Advise.StageId, view.Book.StageId);

        await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);

        Assert.Equal(new CustomerBookQuery().ToAddress(), view.Book.ToAddress());
        Assert.Equal(new CrmQuery(), view.Query);
        Assert.Equal((false, false, Guid.Empty), (view.ShowsBook, view.ShowsList, view.ShownStageId));
        Assert.Equal(default, view.Opened);
    }

    [Fact]
    public async Task AReadThatFails_SaysSo_AndShowsNoRows()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(new CustomerBookOutcome(OpStatus.Unavailable, [], null, 0, false)));

        await ClickAsync(page, "book-sort-Name").ConfigureAwait(true);

        Assert.Empty(await RowsAsync(page).ConfigureAwait(true));
        Assert.Contains("Error_Unavailable", string.Concat((await page.NodesAsync().ConfigureAwait(true))[0].Text), StringComparison.Ordinal);
    }

    private static async Task<string?> SortOfAsync(DomRenderer page, string button)
        => (await page.NodesAsync().ConfigureAwait(true)).Single(n => n.Tag == "th" && n.All().Any(c => c.Attribute("id") == button)).Attribute("aria-sort");

    private static async Task<bool> BoxDisabledAsync(DomRenderer page, Guid id)
        => (await page.FindAsync(n => n.Attribute("data-id") == id.ToString()).ConfigureAwait(true))!.Has("disabled");

    private async Task CheckAsync(DomRenderer page, Guid id)
        => await page.RaiseAsync(
            (await page.FindAsync(n => n.Attribute("data-id") == id.ToString()).ConfigureAwait(true))!,
            "onchange",
            new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(true);
}
