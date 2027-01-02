// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>Adding a customer by hand, and birthday, e-mail and gender on a record.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomerBookRecordTests : CustomerBookHarness
{
    [Fact]
    public async Task AReader_HasNoAddButton()
    {
        DomRenderer page = await this.ShowBookAsync(Reader).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add").ConfigureAwait(true));
    }

    [Fact]
    public async Task ANewCustomer_IsSentWithWhatWasTyped_AndItsRecordIsOpened()
    {
        Guid added = Guid.CreateVersion7();
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        _ = this.Book.CreateAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(new CustomerCreateOutcome(OpStatus.Ok, added)));
        await ClickAsync(page, "book-add").ConfigureAwait(true);

        // The three details stand behind one button.
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add-email").ConfigureAwait(true));
        await TypeAsync(page, "book-add-name", "  Chị Hoa ").ConfigureAwait(true);
        await TypeAsync(page, "book-add-phone", "0912 345 123").ConfigureAwait(true);
        await ClickAsync(page, "book-add-more").ConfigureAwait(true);
        await TypeAsync(page, "book-add-day", "29").ConfigureAwait(true);
        await TypeAsync(page, "book-add-month", "2").ConfigureAwait(true);
        await TypeAsync(page, "book-add-email", "hoa@example.com").ConfigureAwait(true);
        await TypeAsync(page, "book-add-gender", nameof(MemberGender.Female)).ConfigureAwait(true);
        await SubmitAsync(page, "book-add-form").ConfigureAwait(true);

        _ = await this.Book.Received(1).CreateAsync(
            new NewCustomerDraft("Chị Hoa", "0912 345 123", 29, 2, 0, "hoa@example.com", MemberGender.Female), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.EndsWith($"customers/{added}", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Contains("Toast_CustomerAdded", this.Toasts);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add-form").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("", "", "", "", "Crm_Error_Name")]
    [InlineData("Hoa", "31", "4", "", "Crm_Error_Birthday")]
    [InlineData("Hoa", "1", "", "", "Crm_Error_Birthday")]
    [InlineData("Hoa", "1", "1", "1899", "Crm_Error_Birthday")]
    public async Task ACustomerThatCannotBeRight_IsNotSent(string name, string day, string month, string year, string error)
    {
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "book-add").ConfigureAwait(true);
        await ClickAsync(page, "book-add-more").ConfigureAwait(true);
        await TypeAsync(page, "book-add-name", name).ConfigureAwait(true);
        await TypeAsync(page, "book-add-day", day).ConfigureAwait(true);
        await TypeAsync(page, "book-add-month", month).ConfigureAwait(true);
        await TypeAsync(page, "book-add-year", year).ConfigureAwait(true);

        await SubmitAsync(page, "book-add-form").ConfigureAwait(true);

        // Each stands under the field it is about.
        string under = error == "Crm_Error_Name" ? "book-add-name-error" : "book-add-day-error";
        Assert.Equal(error, (await page.ByIdAsync(under).ConfigureAwait(true)).Text.Trim());
        _ = await this.Book.DidNotReceiveWithAnyArgs().CreateAsync(default!, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANumberInUse_IsSaid_WithALinkOnlyWhenTheHolderMayBeSeen(bool seen)
    {
        Guid holder = seen ? Guid.CreateVersion7() : Guid.Empty;
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        _ = this.Book.CreateAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(new CustomerCreateOutcome(OpStatus.Conflict, holder)));
        await ClickAsync(page, "book-add").ConfigureAwait(true);
        await TypeAsync(page, "book-add-name", "Hoa").ConfigureAwait(true);

        await SubmitAsync(page, "book-add-form").ConfigureAwait(true);

        DomNode error = await page.ByIdAsync("book-add-error").ConfigureAwait(true);
        Assert.StartsWith("Crm_Error_PhoneInUse", error.Text.Trim(), StringComparison.Ordinal);
        DomNode? link = error.All().SingleOrDefault(static n => n.Tag == "a");
        Assert.Equal(seen ? $"customers/{holder}" : null, link?.Attribute("href"));
        // It stands under the number, which is marked as the field at fault.
        Assert.Equal("true", (await page.ByIdAsync("book-add-phone").ConfigureAwait(true)).Attribute("aria-invalid"));
    }

    [Fact]
    public async Task Cancelling_DropsWhatWasTyped_AndSoDoesLosingTheRightToAdd()
    {
        DomRenderer page = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "book-add").ConfigureAwait(true);
        await TypeAsync(page, "book-add-name", "Hoa").ConfigureAwait(true);
        Assert.Equal("customer-add|True", this.LastBusy("customer-add"));

        await page.ClickAsync((await page.ByIdAsync("book-add-form").ConfigureAwait(true)).All().Single(static n => n.Has("data-dialog-cancel"))).ConfigureAwait(true);
        Assert.Equal("customer-add|False", this.LastBusy("customer-add"));
        await ClickAsync(page, "book-add").ConfigureAwait(true);
        Assert.Equal(string.Empty, (await page.ByIdAsync("book-add-name").ConfigureAwait(true)).Attribute("value"));
        await TypeAsync(page, "book-add-name", "Hoa").ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushPermissions!(Reader)).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "book-add").ConfigureAwait(true) is null).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add-form").ConfigureAwait(true));

        // Given back, the form does not come back with the old words.
        await PushAsync(page, () => this.Data.PushPermissions!(Handler)).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "book-add").ConfigureAwait(true) is not null).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "book-add-form").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheRecord_ShowsTheDetails_AndAReaderChangesNothing()
    {
        DomRenderer page = await this.ShowRecordAsync(Reader).ConfigureAwait(true);

        Assert.Equal("02/09", (await page.ByIdAsync("record-birthday").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("lan@example.com", (await page.ByIdAsync("record-email").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("Crm_Gender_Female", (await page.ByIdAsync("record-gender").ConfigureAwait(true)).Text.Trim());
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "record-details-edit").ConfigureAwait(true));
    }

    [Fact]
    public async Task OneEdit_SavesTheThree_AndTheYearMayStayEmpty()
    {
        DomRenderer page = await this.ShowRecordAsync(Handler).ConfigureAwait(true);
        _ = this.Book.SetDetailsAsync(default, default!, default).ReturnsForAnyArgs(
            call => Task.FromResult(new CustomerDetailsOutcome(OpStatus.Ok, call.ArgAt<CustomerDetailsSnapshot>(1) with { Version = 4 })));
        await ClickAsync(page, "record-details-edit").ConfigureAwait(true);
        Assert.Equal("2", (await page.ByIdAsync("record-details-day").ConfigureAwait(true)).Attribute("value"));
        Assert.Equal("customer-details|True", this.LastBusy("customer-details"));
        await TypeAsync(page, "record-details-day", "15").ConfigureAwait(true);
        await TypeAsync(page, "record-details-email", " moi@example.com ").ConfigureAwait(true);
        await TypeAsync(page, "record-details-gender", nameof(MemberGender.Other)).ConfigureAwait(true);

        await SubmitAsync(page, "record-details-form").ConfigureAwait(true);

        _ = await this.Book.Received(1).SetDetailsAsync(
            this.Data.An.ContactId,
            new CustomerDetailsSnapshot(3, 15, 9, 0, "moi@example.com", MemberGender.Other),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("15/09", (await page.ByIdAsync("record-birthday").ConfigureAwait(true)).Text.Trim());
        Assert.Contains("Toast_CustomerSaved", this.Toasts);
        Assert.Equal("customer-details|False", this.LastBusy("customer-details"));
    }

    [Fact]
    public async Task AStaleSave_SaysSo_AndShowsTheNewValues()
    {
        DomRenderer page = await this.ShowRecordAsync(Handler).ConfigureAwait(true);
        CustomerDetailsSnapshot theirs = new(9, 1, 1, 1990, "kia@example.com", MemberGender.Male);
        _ = this.Book.SetDetailsAsync(default, default!, default).ReturnsForAnyArgs(Task.FromResult(new CustomerDetailsOutcome(OpStatus.Stale, theirs)));
        await ClickAsync(page, "record-details-edit").ConfigureAwait(true);
        await TypeAsync(page, "record-details-day", "15").ConfigureAwait(true);

        await SubmitAsync(page, "record-details-form").ConfigureAwait(true);

        Assert.Equal("Crm_Error_Stale", (await page.ByIdAsync("record-details-error").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("1", (await page.ByIdAsync("record-details-day").ConfigureAwait(true)).Attribute("value"));
        Assert.Equal("1990", (await page.ByIdAsync("record-details-year").ConfigureAwait(true)).Attribute("value"));
        Assert.Equal("kia@example.com", (await page.ByIdAsync("record-details-email").ConfigureAwait(true)).Attribute("value"));

        // Saved again, the write names the version that is shown now.
        await SubmitAsync(page, "record-details-form").ConfigureAwait(true);
        _ = await this.Book.Received(1).SetDetailsAsync(this.Data.An.ContactId, theirs, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ABirthdayThatDoesNotExist_IsNotSent()
    {
        DomRenderer page = await this.ShowRecordAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "record-details-edit").ConfigureAwait(true);
        await TypeAsync(page, "record-details-day", "31").ConfigureAwait(true);

        await SubmitAsync(page, "record-details-form").ConfigureAwait(true);

        Assert.Equal("Crm_Error_Birthday", (await page.ByIdAsync("record-details-day-error").ConfigureAwait(true)).Text.Trim());
        _ = await this.Book.DidNotReceiveWithAnyArgs().SetDetailsAsync(default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task AGroup_HasNoDetails()
    {
        DomRenderer page = await this.ShowRecordAsync(
            Handler,
            () => _ = this.Book.GetDetailsAsync(default, default).ReturnsForAnyArgs(
                Task.FromResult(new CustomerDetailsOutcome(OpStatus.Invalid, this.Details)))).ConfigureAwait(true);

        _ = await page.ByIdAsync("record-name").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "record-details").ConfigureAwait(true));
    }

    [Fact]
    public async Task LosingTheRight_DropsTheDetailsAndTheForm()
    {
        DomRenderer page = await this.ShowRecordAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "record-details-edit").ConfigureAwait(true);

        await PushAsync(page, () => this.Data.PushPermissions!(Reader)).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "record-details-form").ConfigureAwait(true) is null).ConfigureAwait(true);

        // Given back, the form does not come back with the old words.
        await PushAsync(page, () => this.Data.PushPermissions!(Handler)).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "record-details-edit").ConfigureAwait(true) is not null).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "record-details-form").ConfigureAwait(true));

        await PushAsync(page, () => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "record-details").ConfigureAwait(true) is null).ConfigureAwait(true);
    }

    // The record removes the card when it forgets; the card forgets for itself as well.
    [Fact]
    public async Task TheDetailsCard_DropsWhatItHolds_WhenTheRightToReadIsGone()
    {
        await this.ArrangeBookAsync(Handler, "customers").ConfigureAwait(true);
        DomRenderer card = await this.RenderAsync<Nx.Web.Components.Crm.CustomerDetailsCard>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
        _ = await card.ByIdAsync("record-email").ConfigureAwait(true);

        await PushAsync(card, () => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);

        await PortalPageHarness.UntilAsync(async () => await card.FindAsync(static n => n.Attribute("id") == "record-details").ConfigureAwait(true) is null).ConfigureAwait(true);
    }

    [Fact]
    public async Task AfterAReconnect_TheDetailsAreReadAgain_AndTypedWordsStay()
    {
        DomRenderer page = await this.ShowRecordAsync(Handler).ConfigureAwait(true);
        await ClickAsync(page, "record-details-edit").ConfigureAwait(true);
        await TypeAsync(page, "record-details-email", "dang-go@example.com").ConfigureAwait(true);
        this.Book.ClearReceivedCalls();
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

        await PortalPageHarness.UntilAsync(async () =>
        {
            await this.PassAsync(page, TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            return lost && this.Book.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == "GetDetailsAsync");
        }).ConfigureAwait(true);

        Assert.Equal("dang-go@example.com", (await page.ByIdAsync("record-details-email").ConfigureAwait(true)).Attribute("value"));
    }

    [Fact]
    public async Task ARowOpenedFromTheTable_ShowsItsConversation_ForACustomerNotInCare()
    {
        DomRenderer table = await this.ShowBookAsync(Handler).ConfigureAwait(true);
        this.Data.OpenTask = null;
        this.Data.ContactDeals = [];
        DomNode link = (await RowsAsync(table).ConfigureAwait(true))[0].All().Single(static n => n.Tag == "a");
        await table.RaiseAsync(link, "onclick", new MouseEventArgs()).ConfigureAwait(true);

        DomRenderer record = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);

        _ = await this.Data.Conversations.Received(1).GetConversationAsync(this.Data.An.ConversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await record.ByIdAsync("record-start").ConfigureAwait(true);
        Assert.Equal("customers?view=all", (await record.ByIdAsync("record-back").ConfigureAwait(true)).Attribute("href"));
    }

    private async Task<DomRenderer> ShowRecordAsync(string[] permissions, Action? arrange = null)
    {
        await this.ArrangeBookAsync(permissions, "customers").ConfigureAwait(true);
        arrange?.Invoke();
        return await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
    }

    private string LastBusy(string key)
        => this.Js.Calls.Last(c => c.Identifier == "nxUpdate.setBusy" && c.Arguments.StartsWith(key + "|", StringComparison.Ordinal)).Arguments;
}
