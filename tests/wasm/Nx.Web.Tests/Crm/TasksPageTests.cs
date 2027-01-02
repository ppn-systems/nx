// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Xunit;

namespace Nx.Web.Tests.Crm;

/// <summary>The member's own tasks.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class TasksPageTests : CrmHarness
{
    [Fact]
    public async Task OnlyMyTasks_ByDay()
    {
        // Binh's task is a colleague's; make a copy of it that is mine and due later today.
        DomRenderer page = await this.ShowAsync<Tasks>(Reader, "tasks", static data =>
        {
            CustomerSnapshot today = data.Binh with
            {
                ContactId = Guid.CreateVersion7(),
                DisplayName = "Khách Dũng",
                FollowUp = data.Binh.FollowUp! with { MemberId = Me },
            };
            data.Rows = [.. data.Rows, today];
        }).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(["tasks-Overdue", "tasks-Today", "tasks-Later"], nodes.Where(static n => n.Tag == "tbody").Select(static n => n.Attribute("id")));
        Assert.Equal(["Khách An", "Khách Dũng", "Khách Chi"], nodes.Where(static n => n.HasClass("task-row__name")).Select(static n => n.Text.Trim()));
        Assert.Contains("gọi lại buổi sáng", nodes[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách Bình", nodes[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(nodes, static n => n.Tag == "button");
    }

    [Fact]
    public async Task Done_FinishesTheTask_AndTheRowGoes()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks").ConfigureAwait(true);
        DomNode done = (await RowAsync(page, "Khách Chi").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-done"));

        await page.ClickAsync(done).ConfigureAwait(true);

        _ = await this.Data.FollowUps.Received(1).FinishFollowUpAsync(this.Data.Chi.FollowUp!.FollowUpId, 1, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.DoesNotContain("Khách Chi", (await page.NodesAsync().ConfigureAwait(true))[0].Text, StringComparison.Ordinal);
        Assert.Equal(["Toast_TaskDone"], this.Toasts);
    }

    // The row and its buttons are gone: the focus goes on to the next task instead of being lost.
    [Fact]
    public async Task Done_LeavesTheFocusOnThePage()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks").ConfigureAwait(true);
        int focused = this.Js.Focused.Count;
        DomNode done = (await RowAsync(page, "Khách An").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-done"));

        await page.ClickAsync(done).ConfigureAwait(true);

        Assert.True(this.Js.Focused.Count > focused);
    }

    [Fact]
    public async Task Move_GivesTheSameTaskAnotherTime()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks").ConfigureAwait(true);
        DomNode move = (await RowAsync(page, "Khách An").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-reschedule"));
        await page.ClickAsync(move).ConfigureAwait(true);
        Assert.Equal("2026-03-11T09:00", (await page.ByIdAsync("move-due").ConfigureAwait(true)).Attribute("value"));

        await page.RaiseAsync(await page.ByIdAsync("move-due").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-01T09:00" }).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);
        Assert.Contains("Crm_Error_Due", (await page.NodesAsync().ConfigureAwait(true))[0].Text, StringComparison.Ordinal);
        _ = await this.Data.FollowUps.DidNotReceiveWithAnyArgs().SetFollowUpAsync(default, default!, default).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("move-due").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-13T08:15" }).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        FollowUpSnapshot task = this.Data.An.FollowUp!;
        long due = new DateTimeOffset(2026, 3, 13, 8, 15, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        _ = await this.Data.FollowUps.Received(1).SetFollowUpAsync(
            task.ConversationId, new FollowUpDraft(task.Kind, task.Note, due, task.MemberId), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "move-due").ConfigureAwait(true));
        Assert.Equal(["Toast_TaskMoved"], this.Toasts);
    }

    [Fact]
    public async Task Move_OfATaskWithoutAConversation_NamesTheCustomer()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks", static data =>
        {
            data.Rows = [data.An with { FollowUp = data.An.FollowUp! with { ConversationId = Guid.Empty } }];
            _ = data.FollowUps.SetContactFollowUpAsync(default, default!, default)
                .ReturnsForAnyArgs(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, data.Rows[0].FollowUp)));
        }).ConfigureAwait(true);
        DomNode move = (await RowAsync(page, "Khách An").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-reschedule"));
        await page.ClickAsync(move).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("move-due").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-13T08:15" }).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        FollowUpSnapshot task = this.Data.An.FollowUp!;
        long due = new DateTimeOffset(2026, 3, 13, 8, 15, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        _ = await this.Data.FollowUps.Received(1).SetContactFollowUpAsync(
            this.Data.An.ContactId, new FollowUpDraft(task.Kind, task.Note, due, task.MemberId), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.FollowUps.DidNotReceiveWithAnyArgs().SetFollowUpAsync(default, default!, default).ConfigureAwait(true);
        Assert.Equal(["Toast_TaskMoved"], this.Toasts);
    }

    [Fact]
    public async Task ATaskGivenToAColleagueElsewhere_LeavesTheList()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks").ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(
            new FollowUpChange(this.Data.Chi.ContactId, this.Data.Chi.FollowUp! with { MemberId = Colleague, Version = 2 }))).ConfigureAwait(true);

        Assert.DoesNotContain("Khách Chi", (await page.NodesAsync().ConfigureAwait(true))[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LosingTheReadRight_DropsEveryTask()
    {
        DomRenderer page = await this.ShowAsync<Tasks>(Handler, "tasks").ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([])).ConfigureAwait(true);

        Assert.DoesNotContain("Khách", (await page.NodesAsync().ConfigureAwait(true))[0].Text, StringComparison.Ordinal);
    }

    private static async Task<DomNode> RowAsync(DomRenderer page, string name)
        => (await page.NodesAsync().ConfigureAwait(false)).Single(n => n.HasClass("tasks__row") && n.Text.Contains(name, StringComparison.Ordinal));

    private static async Task SubmitAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(false))!, "onsubmit", EventArgs.Empty).ConfigureAwait(false);
}
