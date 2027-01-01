// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Xunit;

namespace Nx.Web.Tests.Crm;

/// <summary>The CRM over a connection that drops, and while a form holds typed text.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CrmLiveTests : CrmHarness
{
    [Fact]
    public async Task AfterAReconnect_EveryCrmPageReadsAgain()
    {
        await this.SignInAsync(Handler).ConfigureAwait(true);
        _ = await this.RenderAsync<Customers>().ConfigureAwait(true);
        _ = await this.RenderAsync<Tasks>().ConfigureAwait(true);
        _ = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
        this.Data.Customers.ClearReceivedCalls();
        this.Data.Contacts.ClearReceivedCalls();

        // The connection is there again as soon as its loss is noticed.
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
        await this.UntilAsync(() => lost && !this.Admin.IsOffline, TimeSpan.FromSeconds(3)).ConfigureAwait(true);

        // The board and the tasks each read the list, the record reads its contact.
        await this.UntilAsync(
            () => this.Data.Customers.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(ICustomerSocketClient.ListCustomersAsync)) >= 2
                && this.Data.Contacts.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IChannelContactSocketClient.GetChannelContactAsync)),
            TimeSpan.Zero).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFormWithTypedText_HoldsBackASilentUpdate()
    {
        await this.SignInAsync(Handler, arrange: static data => data.OpenTask = null).ConfigureAwait(true);
        DomRenderer record = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);

        await record.ClickAsync(await record.ByIdAsync("record-edit").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("customer-record|True", this.LastBusy());
        await record.ClickAsync((await record.FindAsync(static n => n.HasClass("act-cancel-editor")).ConfigureAwait(true))!).ConfigureAwait(true);
        Assert.Equal("customer-record|False", this.LastBusy());
        await record.ClickAsync(await record.ByIdAsync("record-task-new").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("customer-record|True", this.LastBusy());
    }

    [Fact]
    public async Task AColleagueChosenForATask_IsSentAsItsMember()
    {
        await this.SignInAsync(Lead, arrange: static data => data.OpenTask = null).ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("record-task-new").ConfigureAwait(true)).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("task-member").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "Đồng" }).ConfigureAwait(true);
        DomNode? colleague = null;
        for (int i = 0; i < 100 && colleague is null; i++)
        {
            await page.Dispatcher.InvokeAsync(() => this.Time.Advance(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
            colleague = await page.FindAsync(static n => n.HasClass("menu__item") && n.Text.Trim() == "Đồng Nghiệp").ConfigureAwait(true);
        }

        await page.ClickAsync(colleague!).ConfigureAwait(true);
        await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        _ = await this.Data.FollowUps.Received(1).SetFollowUpAsync(
            Arg.Any<Guid>(), Arg.Is<FollowUpDraft>(d => d.MemberId == Colleague), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private string LastBusy() => this.Js.Calls.Last(static c => c.Identifier == "nxUpdate.setBusy" && c.Arguments.StartsWith("customer-record|", StringComparison.Ordinal)).Arguments;

    // The monitor and the back-off run on the fake clock; their continuations run on the pool.
    private async Task UntilAsync(Func<bool> condition, TimeSpan step)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "timed out");
            if (step > TimeSpan.Zero)
            {
                this.Time.Advance(step);
            }

            await Task.Delay(1).ConfigureAwait(true);
        }
    }
}
