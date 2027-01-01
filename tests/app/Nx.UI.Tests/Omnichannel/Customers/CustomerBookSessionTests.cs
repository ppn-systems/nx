// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Customers;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>The book's client on a real session over a socket double: what is sent, what comes back, and what a push does.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CustomerBookSessionTests
{
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000d401");
    private static readonly Guid s_id = Guid.Parse("01930000-0000-7000-8000-00000000d402");

    [Fact]
    public async Task AQuestion_IsSentAsAsked_AndTheAnswerComesBack()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            CustomerBookFilter? sent = null;
            CustomerBookPageKey? from = null;
            CustomerBookEntry entry = new(
                s_contact, "Lan", "•••567", [ChannelKind.ZaloPersonal], s_id, [s_id], [s_id], 3, 1_800_000_000_000, 0, 1_700_000_000_000, s_id);
            _ = f.Socket.CustomerBook.ListAsync(
                    Arg.Do<CustomerBookFilter>(q => sent = q), Arg.Do<CustomerBookPageKey?>(k => from = k), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerBookOutcome(OpStatus.Ok, [entry], new CustomerBookPageKey(s_contact, 7, "lan"), 12, true)));
            CustomerBookRequest request = new()
            {
                Text = "lan",
                StageId = s_id,
                TagIds = [s_contact],
                AssigneeMemberId = s_contact,
                Unassigned = true,
                Phone = InboxPhoneFilter.WithPhone,
                ChannelAccountIds = [s_id],
                Bought = CustomerBoughtFilter.NotBought,
                AddedFromUnixMs = 5,
                AddedToUnixMs = 9,
                Order = CustomerBookOrder.Name,
                Ascending = true,
            };

            CustomerBookPage page = await Book(f).LoadPageAsync(request, new CustomerBookKey(s_id, 4, "a")).ConfigureAwait(true);

            Assert.Equal(("lan", s_id, s_contact, true), (sent!.Text, sent.StageId, sent.AssigneeMemberId, sent.Unassigned));
            Assert.Equal((InboxPhoneFilter.WithPhone, CustomerBoughtFilter.NotBought, 5L, 9L), (sent.Phone, sent.Bought, sent.AddedFromUnixMs, sent.AddedToUnixMs));
            Assert.Equal((CustomerBookOrder.Name, true), (sent.Order, sent.Ascending));
            Assert.Equal([s_contact], sent.TagIds!);
            Assert.Equal([s_id], sent.ChannelAccountIds!);
            Assert.Equal(new CustomerBookPageKey(s_id, 4, "a"), from);
            Assert.Equal((OpStatus.Ok, 12, true), (page.Status, page.Total, page.TotalIsMore));
            Assert.Equal(new CustomerBookKey(s_contact, 7, "lan"), page.Next);
            CustomerBookRow row = Assert.Single(page.Customers);
            Assert.Equal((s_contact, "Lan", "•••567", s_id, 3, s_id), (row.ContactId, row.Name, row.MaskedPhone, row.StageId, row.TimesBought, row.ConversationId));
            Assert.Equal([ChannelKind.ZaloPersonal], row.Channels);
            Assert.Equal([s_id], row.TagIds);
            Assert.Equal([s_id], row.AssigneeIds);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000), row.LastPurchaseAtUtc);
            Assert.Null(row.LastMessageAtUtc);
        }
    }

    [Fact]
    public async Task AnAdd_SendsEveryField_AndSaysWhoHoldsANumber()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.CustomerBook.CreateAsync(Arg.Any<NewCustomerDraft>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerCreateOutcome(OpStatus.Conflict, s_contact)));

            CustomerAddOutcome added = await Book(f).AddAsync(new NewCustomer("Mai", "0900000321", 2, 3, 1990, "m@example.com", MemberGender.Female))
                .ConfigureAwait(true);

            Assert.Equal(new CustomerAddOutcome(OpStatus.Conflict, s_contact), added);
            _ = await f.Socket.CustomerBook.Received(1).CreateAsync(
                new NewCustomerDraft("Mai", "0900000321", 2, 3, 1990, "m@example.com", MemberGender.Female), Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.Ok, true)]
    [InlineData(OpStatus.Stale, true)]
    [InlineData(OpStatus.NotFound, false)]
    public async Task Details_ComeOnlyWithAnAnswerAboutThem(OpStatus status, bool carried)
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            CustomerDetailsSnapshot held = new(7, 2, 3, 1990, "m@example.com", MemberGender.Male);
            _ = f.Socket.CustomerBook.GetDetailsAsync(s_contact, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerDetailsOutcome(status, held)));
            _ = f.Socket.CustomerBook.SetDetailsAsync(s_contact, Arg.Any<CustomerDetailsSnapshot>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerDetailsOutcome(status, held)));
            CustomerDetails expected = new(7, 2, 3, 1990, "m@example.com", MemberGender.Male);

            CustomerDetailsAnswer read = await Book(f).LoadDetailsAsync(s_contact).ConfigureAwait(true);
            CustomerDetailsAnswer written = await Book(f).SaveDetailsAsync(s_contact, expected with { Version = 6 }).ConfigureAwait(true);

            Assert.Equal(new CustomerDetailsAnswer(status, carried ? expected : null), read);
            Assert.Equal(new CustomerDetailsAnswer(status, carried ? expected : null), written);
            _ = await f.Socket.CustomerBook.Received(1).SetDetailsAsync(s_contact, held with { Version = 6 }, Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheContactOfOneCustomer_IsReadWithTheFullNumber()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.ChannelContacts.GetChannelContactAsync(s_contact, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new GetChannelContactOutcome(OpStatus.Ok, new ChannelContactSnapshot(s_contact, "Lan", "0900000123"))));

            CustomerContact contact = await Book(f).LoadContactAsync(s_contact).ConfigureAwait(true);

            Assert.Equal(new CustomerContact(OpStatus.Ok, "Lan", "0900000123"), contact);
        }
    }

    [Fact]
    public async Task ACallThatThrows_IsAnOutcome()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.CustomerBook.ListAsync(Arg.Any<CustomerBookFilter>(), Arg.Any<CustomerBookPageKey?>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new TimeoutException());

            CustomerBookPage page = await Book(f).LoadPageAsync(new CustomerBookRequest(), null).ConfigureAwait(true);

            Assert.NotEqual(OpStatus.Ok, page.Status);
            Assert.Empty(page.Customers);
        }
    }

    [Fact]
    public async Task WithoutTheRights_NothingIsSent()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            ICustomerBook book = Book(f);

            Assert.Equal(OpStatus.Forbidden, (await book.AddAsync(new NewCustomer("Mai", "", 0, 0, 0, "", default)).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await book.SaveDetailsAsync(s_contact, new CustomerDetails(1, 0, 0, 0, "", default)).ConfigureAwait(true)).Status);
            f.PushPermissions();
            Assert.Equal(OpStatus.Forbidden, (await book.LoadPageAsync(new CustomerBookRequest(), null).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await book.LoadDetailsAsync(s_contact).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await book.LoadContactAsync(s_contact).ConfigureAwait(true)).Status);
            Assert.Empty(book.ChannelAccounts);
            Assert.DoesNotContain(f.Socket.CustomerBook.ReceivedCalls(), static _ => true);
            Assert.DoesNotContain(f.Socket.ChannelContacts.ReceivedCalls(), static c => c.GetMethodInfo().Name == "GetChannelContactAsync");
        }
    }

    [Fact]
    public async Task APushedContact_IsSaid_UntilTheSubscriptionEndsOrTheRightGoes()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            List<(Guid, string, string)> said = [];
            IDisposable subscription = Book(f).SubscribeContactChanged((id, name, phone) => said.Add((id, name, phone)));

            f.PushContact(new ChannelContactSnapshot(s_contact, "Lan", "0900000123"));

            Assert.Equal((s_contact, "Lan", "0900000123"), Assert.Single(said));
            f.PushPermissions();
            f.PushContact(new ChannelContactSnapshot(s_contact, "Lan 2", "0900000123"));
            f.PushPermissions(OmnichannelPermissions.Read);
            subscription.Dispose();
            f.PushContact(new ChannelContactSnapshot(s_contact, "Lan 3", "0900000123"));
            _ = Assert.Single(said);
        }
    }

    private static ChannelSessionFixture Create()
        => ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

    private static ICustomerBook Book(ChannelSessionFixture f) => f.Session.CustomerBook;
}
