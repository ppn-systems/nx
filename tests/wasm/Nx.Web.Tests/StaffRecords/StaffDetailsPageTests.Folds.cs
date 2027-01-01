// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Components;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>Parts that fold: what folding may and may not do.</summary>
public sealed partial class StaffDetailsPageTests
{
    [Fact]
    public async Task Folding_AsksTheServerNothing_AndOpeningShowsNoSecretAgain()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("reveal-IdNumber").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "secret-IdNumber").ConfigureAwait(true));
        int asked = this.Session.StaffRecords.ReceivedCalls().Count();

        await ToggleAsync(page, "staff-papers").ConfigureAwait(true);

        Assert.True(await FoldedAsync(page, "staff-papers").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "secret-IdNumber").ConfigureAwait(true));
        await ToggleAsync(page, "staff-papers").ConfigureAwait(true);
        Assert.False(await FoldedAsync(page, "staff-papers").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "secret-IdNumber").ConfigureAwait(true));
        Assert.Equal(asked, this.Session.StaffRecords.ReceivedCalls().Count());
    }

    [Fact]
    public async Task WhatWasFolded_StaysFoldedForTheNextPerson()
    {
        DomRenderer page = await this.OpenAsync([Read], "personal", arrange: () => this.GivePhone(this._person)).ConfigureAwait(true);
        await ToggleAsync(page, "staff-personal").ConfigureAwait(true);
        Guid other = this._staff.Add("Hoa Tran", default, string.Empty).RecordId;
        this.GivePhone(other);

        await page.SetAsync(Parameters("personal", Guid.Empty, other)).ConfigureAwait(true);

        Assert.True(await FoldedAsync(page, "staff-personal").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnActionOnAFoldedPart_OpensItFirst()
    {
        this.Folds.Set(true, "staff.personal");
        DomRenderer page = await this.OpenAsync([Read, Manage], "personal", arrange: () => this.GivePhone(this._person)).ConfigureAwait(true);
        Assert.True(await FoldedAsync(page, "staff-personal").ConfigureAwait(true));

        DomNode edit = await page.ByIdAsync("staff-edit").ConfigureAwait(true);
        DomNode actions = (await page.FindAsync(n => n.HasClass("fold__actions") && n.All().Any(a => a.Attribute("id") == "staff-edit")).ConfigureAwait(true))!;
        await page.ClickAsync(actions).ConfigureAwait(true);
        Assert.False(this.Folds.IsFolded("staff.personal"));
        await page.ClickAsync(edit).ConfigureAwait(true);

        Assert.True(await HasAsync(page, "sp-phone").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("personal")]
    [InlineData("work")]
    [InlineData("contracts")]
    [InlineData("pay")]
    [InlineData("history")]
    public async Task ActionsStandOutsideTheToggle_AndAReaderSeesNone(string tab)
    {
        DomRenderer manager = await this.OpenAsync([Read, Manage, Reveal], tab).ConfigureAwait(true);
        foreach (DomNode toggle in (await manager.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("fold__toggle")))
        {
            Assert.DoesNotContain(toggle.All().Skip(1), static n => n.Tag is "button" or "a" or "input");
        }
    }

    [Theory]
    [InlineData("personal")]
    [InlineData("work")]
    [InlineData("contracts")]
    [InlineData("pay")]
    [InlineData("history")]
    public async Task AReader_SeesNoActionBesideATitle(string tab)
    {
        DomRenderer page = await this.OpenAsync([Read], tab).ConfigureAwait(true);

        IEnumerable<DomNode> beside = (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("fold__actions")).SelectMany(static n => n.All());
        Assert.DoesNotContain(beside, static n => n.Tag is "button" or "a");
    }

    [Fact]
    public async Task WithThreeParts_OneButtonFoldsAll_AndWithFewerThereIsNone()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], "history", arrange: () => this._staff[this._person] = this._staff[this._person] with
        {
            Events = [new StaffEvent(Guid.CreateVersion7(), StaffEventKind.Training, 20250102, "Thử")],
            Years = [new StaffYear(Guid.CreateVersion7(), 2025, 10, 0)],
            Leaving = new StaffLeaving(20260101),
        }).ConfigureAwait(true);
        DomNode all = (await page.FindAsync(static n => n.HasClass("act-fold-all")).ConfigureAwait(true))!;

        await page.ClickAsync(all).ConfigureAwait(true);

        Assert.True(await FoldedAsync(page, "staff-leaving").ConfigureAwait(true));
        Assert.True(this.Folds.IsFolded("staff.events") && this.Folds.IsFolded("staff.years"));
        await this.GoAsync(page, "pay").ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("act-fold-all")).ConfigureAwait(true));
    }

    [Fact]
    public async Task APartThatNeedsTheReader_IsOpenWhateverWasFolded()
    {
        await this.SignInAsync([Read], "members").ConfigureAwait(true);
        this.Folds.Set(true, "test.part");
        DomRenderer page = await this.RenderAsync<Fold>(FoldOf(needs: true)).ConfigureAwait(true);

        Assert.False(await FoldedAsync(page, "part").ConfigureAwait(true));
        await ToggleAsync(page, "part").ConfigureAwait(true);
        Assert.False(await FoldedAsync(page, "part").ConfigureAwait(true));

        await page.SetAsync(FoldOf(needs: false)).ConfigureAwait(true);
        Assert.True(await FoldedAsync(page, "part").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("personal", "reveal-IdNumber", "staff.papers", "fold-staff-papers")]
    [InlineData("pay", "reveal-Salary", "staff.pay", "fold-staff-pay")]
    public async Task ARefusedReveal_OpensItsFoldedPart(string tab, string button, string kind, string heading)
    {
        this.Folds.Set(true, kind);
        DomRenderer page = await this.OpenAsync(
            [Read, Reveal], tab, arrange: () => _ = this._staff.EnterSalary(this._person, 8_000_000, 20250101)).ConfigureAwait(true);
        _ = this.Session.StaffRecords.RevealAsync(default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new StaffRevealOutcome(OpStatus.Unavailable, string.Empty, [])));
        Assert.True((await page.ByIdAsync(heading + "-body").ConfigureAwait(true)).Has("hidden"));

        await page.ClickAsync(await page.ByIdAsync(button).ConfigureAwait(true)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.False((await page.ByIdAsync(heading + "-body").ConfigureAwait(true)).Has("hidden"));
    }

    [Fact]
    public async Task SigningOut_EmptiesTheMemoryOfFolds()
    {
        await this.SignInAsync([Read], "members").ConfigureAwait(true);
        this.Folds.Set(true, "staff.personal");

        await this.Admin.SignOutAsync().ConfigureAwait(true);

        Assert.False(this.Folds.IsFolded("staff.personal"));
    }

    [Fact]
    public async Task ALongList_ShowsTheNewestFive_ThenTheRest()
    {
        await this.SignInAsync([Read], "members").ConfigureAwait(true);
        int drawn = 0;
        Dictionary<string, object?> parameters = FoldOf(needs: false);
        parameters[nameof(Fold.Rows)] = 8;
        parameters[nameof(Fold.Newest)] = (RenderFragment<int>)(shown => _ => drawn = Math.Min(shown, 8));
        DomRenderer page = await this.RenderAsync<Fold>(parameters).ConfigureAwait(true);
        Assert.Equal(5, drawn);

        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-more")).ConfigureAwait(true))!).ConfigureAwait(true);

        Assert.Equal(8, drawn);
        Assert.Null(await page.FindAsync(static n => n.HasClass("act-more")).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(AdminState.SignedOut)]
    [InlineData(AdminState.ChoosingServer)]
    [InlineData(AdminState.ServerTrustRequired)]
    public void TheMemoryOfFolds_IsEmptyAfterSignOut(AdminState state)
    {
        PageFolds folds = new();
        folds.Set(true, "staff.personal", "staff.work");
        folds.Follow(AdminState.SignedIn);
        Assert.True(folds.IsFolded("staff.personal"));

        folds.Follow(state);

        Assert.False(folds.IsFolded("staff.personal") || folds.IsFolded("staff.work"));
    }

    [Fact]
    public void ALinkToAPart_OpensIt_WithoutChangingWhatIsRemembered()
    {
        PageFolds folds = new();
        folds.Set(true, "staff.work");

        folds.Lead("staff.work");
        Assert.False(folds.IsFolded("staff.work"));
        folds.Unlead();

        Assert.True(folds.IsFolded("staff.work"));
    }

    private static Dictionary<string, object?> FoldOf(bool needs)
        => new()
        {
            [nameof(Fold.Kind)] = "test.part",
            [nameof(Fold.Title)] = "Part",
            [nameof(Fold.Id)] = "part",
            [nameof(Fold.Needs)] = needs,
        };

    private static async Task<DomNode> BodyAsync(DomRenderer page, string part)
    {
        DomNode section = await page.ByIdAsync(part).ConfigureAwait(true);
        return section.All().First(static n => n.HasClass("fold__body"));
    }

    private static async Task<bool> FoldedAsync(DomRenderer page, string part)
        => (await BodyAsync(page, part).ConfigureAwait(true)).Has("hidden");

    private static async Task ToggleAsync(DomRenderer page, string part)
    {
        DomNode section = await page.ByIdAsync(part).ConfigureAwait(true);
        await page.ClickAsync(section.All().First(static n => n.HasClass("fold__toggle"))).ConfigureAwait(true);
    }

    private void GivePhone(Guid person)
        => this._staff[person] = this._staff[person] with { Personal = this._staff[person].Personal with { Phone = "0900000000" } };
}
