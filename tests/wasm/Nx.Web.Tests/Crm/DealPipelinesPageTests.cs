// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>The pipelines of the "deal-stages" page: who sees what, and each change sent.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class DealPipelinesPageTests : CrmHarness
{
    private static readonly Guid s_support = Guid.CreateVersion7();
    private static readonly Guid s_mine = Guid.CreateVersion7();
    private static readonly Guid s_theirs = Guid.CreateVersion7();
    private static readonly Guid s_old = Guid.CreateVersion7();

    private static DealStageSnapshot StepOf(Guid pipeline, string name) => New with { StageId = Guid.CreateVersion7(), Name = name, PipelineId = pipeline };

    private static DealPipelineSnapshot Pipeline(
        Guid id, string name, int order, Guid owner = default, bool everybody = true, IReadOnlyList<Guid>? members = null,
        bool canChange = true, bool archived = false)
        => new(id, name, order, archived, owner, everybody, members ?? [], false, true, canChange, [StepOf(id, "Mới"), StepOf(id, "Tư vấn")]);

    private static DealPipelineSnapshot Support(bool everybody = true, IReadOnlyList<Guid>? members = null)
        => Pipeline(s_support, "Chăm sóc lại", 1, everybody: everybody, members: members);

    private static DealPipelineSnapshot[] All()
        => [
            Sales([New, Advise]), Support(), Pipeline(s_mine, "Bán hàng", 0, owner: Me, everybody: false),
            Pipeline(s_theirs, "Bán hàng", 0, owner: Colleague, everybody: false),
            Pipeline(s_old, "Cũ", 2, archived: true),
        ];

    private Task<DomRenderer> PageAsync(string[]? permissions = null, params DealPipelineSnapshot[] pipelines)
        => this.ShowAsync<DealStages>(
            permissions ?? [.. Lead, AdminPermissions.PipelineOwn], "deal-stages",
            data => data.Use(pipelines.Length == 0 ? All() : pipelines));

    [Fact]
    public async Task TheList_NamesEachPipeline_WithoutMistakingOneForAnother()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);

        DomNode tabs = await page.ByIdAsync("pipeline-tabs").ConfigureAwait(true);

        Assert.Equal(
            ["Bán hàng", "Chăm sóc lại", "Bán hàng (Pipeline_Mine)", "Bán hàng (Đồng Nghiệp)"],
            tabs.All().Where(static n => n.Tag == "button").Select(static n => n.Text.Trim()));
        _ = Assert.Single((await page.ByIdAsync("pipeline-head").ConfigureAwait(true)).All(), static n => n.HasClass("badge"));
        Assert.Contains("Cũ (Pipeline_Archived)", (await page.ByIdAsync("pipelines-archived-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutTheDirectory_SomebodysPipelineIsStillToldApart()
    {
        DomRenderer page = await this.PageAsync([AdminPermissions.ConversationRead, AdminPermissions.ConversationAssign]).ConfigureAwait(true);

        Assert.Contains("Bán hàng (Pipeline_AMember)", (await page.ByIdAsync("pipeline-tabs").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARowOffers_OnlyWhatItsPipelineAllows()
    {
        DomRenderer page = await this.PageAsync(
            null, Sales([New]), Support(), Pipeline(s_theirs, "Riêng", 0, owner: Colleague, everybody: false),
            Pipeline(s_mine, "Khóa", 3, canChange: false)).ConfigureAwait(true);

        Assert.Equal(["act-pipeline-down", "act-pipeline-edit"], await ActionsAsync(page, PipelineId).ConfigureAwait(true));
        Assert.Equal(["act-pipeline-archive", "act-pipeline-default", "act-pipeline-down", "act-pipeline-edit", "act-pipeline-up"], await ActionsAsync(page, s_support).ConfigureAwait(true));
        Assert.Equal(["act-pipeline-archive", "act-pipeline-edit"], await ActionsAsync(page, s_theirs).ConfigureAwait(true));
        Assert.Empty(await ActionsAsync(page, s_mine).ConfigureAwait(true));
        Assert.Contains("Pipelines_DefaultStays", (await HeadAsync(page, PipelineId).ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReader_ChangesNothing()
    {
        DomRenderer page = await this.PageAsync(
            Reader, Sales([New, Advise]) with { CanChange = false }, Support() with { CanChange = false }).ConfigureAwait(true);

        // The tabs only choose what is looked at.
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Tag == "button" && !n.Has("data-pipeline"));
    }

    [Fact]
    public async Task TheAddress_ChoosesWhoseStepsAreShown_AndANewStepNamesThatPipeline()
    {
        await this.SignInAsync(Lead, $"deal-stages?pipeline={s_support}", data => data.Use(All())).ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<DealStages>().ConfigureAwait(true);
        Assert.Contains("Chăm sóc lại", (await page.ByIdAsync("stages-of").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await page.ClickAsync(await page.ByIdAsync("deal-stages-new").ConfigureAwait(true)).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("stage-name").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "Gọi" }).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).UpsertDealStageAsync(Guid.Empty, "Gọi", Arg.Any<uint>(), s_support, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Navigation.Go($"deal-stages?pipeline={s_old}")).ConfigureAwait(true);
        Assert.Contains("Cũ", (await page.ByIdAsync("stages-of").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "deal-stages-new" || n.HasClass("act-edit")).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Creating_SendsTheKind_AndOpensTheNewOne(bool own)
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        Guid made = Guid.CreateVersion7();
        DealPipelineDraft? sent = null;
        _ = this.Data.Deals.UpsertDealPipelineAsync(Arg.Do<DealPipelineDraft>(d => sent = d), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Ok, made)));

        await page.ClickAsync(await page.ByIdAsync("pipelines-new").ConfigureAwait(true)).ConfigureAwait(true);
        if (own)
        {
            await CheckAsync(page, "pipeline-own").ConfigureAwait(true);
        }

        await NameAsync(page, "  Mới tạo ").ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal((Guid.Empty, "Mới tạo", own, !own), (sent!.PipelineId, sent.Name, sent.Personal, sent.ForEverybody));
        Assert.Empty(sent.MemberIds);
        Assert.EndsWith($"deal-stages?pipeline={made}", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal(["Toast_PipelineSaved"], this.Toasts);
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationHandle)]
    [InlineData(AdminPermissions.PipelineOwn)]
    public async Task APersonalOne_IsOfferedOnlyWithBothRights(string only)
    {
        DomRenderer page = await this.PageAsync([AdminPermissions.ConversationRead, AdminPermissions.ConversationAssign, only]).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("pipelines-new").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "pipeline-own").ConfigureAwait(true));
    }

    [Fact]
    public async Task EverybodyToMembers_AndNobody_AreSaidAndSent()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        DealPipelineDraft? sent = null;
        _ = this.Data.Deals.UpsertDealPipelineAsync(Arg.Do<DealPipelineDraft>(d => sent = d), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Ok, s_support)));
        await EditAsync(page, s_support).ConfigureAwait(true);

        await CheckAsync(page, "pipeline-members").ConfigureAwait(true);
        string form = (await page.ByIdAsync("pipeline-form").ConfigureAwait(true)).Text;
        Assert.Contains("Pipelines_CustomersStay", form, StringComparison.Ordinal);
        Assert.Contains("Pipelines_OnlyManagers", form, StringComparison.Ordinal);
        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal((s_support, false, false), (sent!.PipelineId, sent.ForEverybody, sent.Personal));
        Assert.Empty(sent.MemberIds);
    }

    [Fact]
    public async Task TheDefault_CannotBeGivenToChosenPeople()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);

        await EditAsync(page, PipelineId).ConfigureAwait(true);

        Assert.True((await page.ByIdAsync("pipeline-members").ConfigureAwait(true)).Has("disabled"));
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(199, false)]
    public async Task APipeline_TakesTwoHundredMembersAndNoMore(int already, bool refused)
    {
        await this.SignInAsync(Lead).ConfigureAwait(true);
        using DealStagesScreen screen = new(
            () => this.Session.Deals, this.Admin.Can, () => this.Session.Members, new MemberNames(() => this.Session.Members, this.Admin.Can),
            static () => Me, this.Time);
        screen.OpenEditPipeline(Support(false, [.. Enumerable.Range(0, already).Select(static _ => Guid.CreateVersion7())]));

        screen.AddMember(Guid.CreateVersion7(), "Thêm");

        Assert.Equal(200, screen.PipelineForm!.MemberIds.Count);
        Assert.Equal(refused ? "Pipelines_Error_Members" : null, screen.PipelineErrorKey);
    }

    [Fact]
    public async Task AMemberWhoseNameIsNotRead_StaysAndIsSent()
    {
        Guid gone = Guid.CreateVersion7();
        DomRenderer page = await this.PageAsync(null, Sales([New]), Support(false, [Colleague, gone])).ConfigureAwait(true);
        DealPipelineDraft? sent = null;
        _ = this.Data.Deals.UpsertDealPipelineAsync(Arg.Do<DealPipelineDraft>(d => sent = d), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Ok, s_support)));
        await EditAsync(page, s_support).ConfigureAwait(true);

        DomNode chosen = await page.ByIdAsync("pipeline-chosen").ConfigureAwait(true);
        DomNode unread = chosen.All().Single(n => n.Attribute("data-member") == gone.ToString());
        Assert.Contains("Pipelines_UnreadName", unread.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(unread.All(), static n => n.HasClass("act-remove-member"));
        await page.ClickAsync(chosen.All().Single(static n => n.HasClass("act-remove-member"))).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal([gone], sent!.MemberIds);
    }

    [Fact]
    public async Task MoreThanTenMembersBeyondTheFirstPage_AreNamedInLaterRounds()
    {
        Guid[] far = [.. Enumerable.Range(0, 14).Select(static _ => Guid.CreateVersion7())];
        DomRenderer page = await this.PageAsync(null, Sales([New]), Support(false, far)).ConfigureAwait(true);
        // A directory with more members than its first page holds: the others are asked for one by one.
        _ = this.Data.Members.SearchOrganizationMembersAsync(default!, default, default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(new MemberSearchSnapshot(OpStatus.Ok, [], true, string.Empty, Guid.Empty)));
        _ = this.Data.Members.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((
                OpStatus.Ok,
                new MemberProfileSnapshot(call.ArgAt<Guid>(0), "Người ở xa", "far@example.com", string.Empty, string.Empty, MemberGender.Unspecified, 0, 0, 0, Guid.Empty, Guid.Empty))));
        await EditAsync(page, s_support).ConfigureAwait(true);

        static int Named(DomNode list) => list.All().Count(static n => n.HasClass("act-remove-member"));

        // The next round goes on from the clock, away from this thread.
        for (int round = 0; round < 100 && Named(await page.ByIdAsync("pipeline-chosen").ConfigureAwait(true)) < 14; round++)
        {
            this.Time.Advance(DealStagesScreen.NameRound);
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.Equal(14, Named(await page.ByIdAsync("pipeline-chosen").ConfigureAwait(true)));
    }

    [Fact]
    public async Task AMemberErasedWhileTheDialogIsOpen_LeavesTheDraftOnceItIsReadAgain()
    {
        Guid erased = Guid.CreateVersion7();
        DomRenderer page = await this.PageAsync(null, Sales([New]), Support(false, [Colleague, erased])).ConfigureAwait(true);
        List<DealPipelineDraft> sent = [];
        _ = this.Data.Deals.UpsertDealPipelineAsync(Arg.Do<DealPipelineDraft>(sent.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Invalid, Guid.Empty)), Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Ok, s_support)));
        await EditAsync(page, s_support).ConfigureAwait(true);
        await NameAsync(page, "Của tôi").ConfigureAwait(true);
        this.Data.Use(Sales([New]), Support(false, [Colleague]));

        await SubmitAsync(page).ConfigureAwait(true);
        _ = await page.ByIdAsync("pipeline-changed").ConfigureAwait(true);
        Assert.Equal("Của tôi", (await page.ByIdAsync("pipeline-name").ConfigureAwait(true)).Attribute("value"));
        await page.ClickAsync(await page.ByIdAsync("pipeline-keep-mine").ConfigureAwait(true)).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal([Colleague], sent[^1].MemberIds);
    }

    [Theory]
    [InlineData("name", true)]
    [InlineData("members", true)]
    [InlineData("order", false)]
    public async Task AChangeFromOutside_IsSaidForTheNameAndTheMembers_NotTheOrder(string what, bool said)
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        await EditAsync(page, s_support).ConfigureAwait(true);
        await NameAsync(page, "Của tôi").ConfigureAwait(true);
        DealPipelineSnapshot changed = what == "name" ? Support() with { Name = "Khác" }
            : what == "members" ? Support(false, [Colleague])
            : Support() with { SortOrder = 7 };

        await page.Dispatcher.InvokeAsync(() =>
        {
            this.Data.Use(Sales([New, Advise]), changed);
            this.Data.Stages.Announce();
        }).ConfigureAwait(true);

        Assert.Equal(said, await page.FindAsync(static n => n.Attribute("id") == "pipeline-changed").ConfigureAwait(true) is not null);
        Assert.Equal("Của tôi", (await page.ByIdAsync("pipeline-name").ConfigureAwait(true)).Attribute("value"));
        if (said)
        {
            await page.ClickAsync(await page.ByIdAsync("pipeline-take-theirs").ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Equal(changed.Name, (await page.ByIdAsync("pipeline-name").ConfigureAwait(true)).Attribute("value"));
        }
    }

    [Fact]
    public async Task ADroppedConnection_KeepsTheDialogAndTheText()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.UpsertDealPipelineAsync(default!, default)
            .ReturnsForAnyArgs<Task<UpsertDealPipelineOutcome>>(static _ => throw new IOException("gone"));
        await EditAsync(page, s_support).ConfigureAwait(true);
        await NameAsync(page, "Của tôi").ConfigureAwait(true);

        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Contains("Error_Network", (await page.ByIdAsync("pipeline-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal("Của tôi", (await page.ByIdAsync("pipeline-name").ConfigureAwait(true)).Attribute("value"));
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Pipelines_Error_Duplicate")]
    [InlineData(OpStatus.Invalid, "Pipelines_Error_Invalid")]
    [InlineData(OpStatus.NotFound, "Pipelines_Error_Gone")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task ARefusedSave_SaysWhy(OpStatus status, string key)
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.UpsertDealPipelineAsync(default!, default)
            .ReturnsForAnyArgs(Task.FromResult(new UpsertDealPipelineOutcome(status, Guid.Empty)));
        await EditAsync(page, s_support).ConfigureAwait(true);

        await SubmitAsync(page).ConfigureAwait(true);

        // A name already taken stands under the name.
        string under = status == OpStatus.Conflict ? "pipeline-name-error" : "pipeline-error";
        Assert.Contains(key, (await page.ByIdAsync(under).ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ordering_SendsEveryOneOfTheGroup_AndNoneOfTheOther(bool own)
    {
        Guid second = Guid.CreateVersion7();
        DomRenderer page = await this.PageAsync(
            null, Sales([New]), Support(), Pipeline(s_mine, "A", 0, owner: Me, everybody: false),
            Pipeline(second, "B", 1, owner: Me, everybody: false), Pipeline(s_theirs, "C", 0, owner: Colleague, everybody: false)).ConfigureAwait(true);
        IReadOnlyList<Guid>? sent = null;
        _ = this.Data.Deals.ReorderDealPipelinesAsync(Arg.Do<IReadOnlyList<Guid>>(ids => sent = ids), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));

        await page.ClickAsync((await HeadAsync(page, own ? second : s_support).ConfigureAwait(true)).All().Single(static n => n.HasClass("act-pipeline-up"))).ConfigureAwait(true);

        Assert.Equal(own ? [second, s_mine] : [s_support, PipelineId], sent);
    }

    [Fact]
    public async Task MakingTheDefault_SendsIt()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.SetDefaultDealPipelineAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        await page.ClickAsync((await HeadAsync(page, s_support).ConfigureAwait(true)).All().Single(static n => n.HasClass("act-pipeline-default"))).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).SetDefaultDealPipelineAsync(s_support, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_PipelineDefault"], this.Toasts);
    }

    [Fact]
    public async Task Archiving_AsksWhereOnlyWhenDealsStandInIt()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.ArchiveDealPipelineAsync(default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict), Task.FromResult(OpStatus.Ok));
        await ArchiveAsync(page, s_support).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "pipeline-move-to").ConfigureAwait(true));

        await page.ClickAsync(await page.ByIdAsync("pipeline-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);
        DomNode targets = await page.ByIdAsync("pipeline-move-to").ConfigureAwait(true);
        Assert.DoesNotContain(targets.All(), n => n.Attribute("value") == s_support.ToString() || n.Attribute("value") == s_old.ToString());
        await page.RaiseAsync(targets, "onchange", new ChangeEventArgs { Value = PipelineId.ToString() }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("pipeline-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).ArchiveDealPipelineAsync(s_support, true, New.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_PipelineArchived"], this.Toasts);
    }

    [Fact]
    public async Task ATargetArchivedMeanwhile_IsSaid_AndTheListReadAgain()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.ArchiveDealPipelineAsync(default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict), Task.FromResult(OpStatus.Invalid));
        await ArchiveAsync(page, s_support).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("pipeline-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("pipeline-move-to").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = s_mine.ToString() }).ConfigureAwait(true);
        this.Data.Use(Sales([New]), Support(), Pipeline(s_mine, "Bán hàng", 0, owner: Me, everybody: false, archived: true));

        await page.ClickAsync(await page.ByIdAsync("pipeline-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("error") && n.Text.Contains("Pipelines_Error_TargetGone", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(OpStatus.Ok, null)]
    [InlineData(OpStatus.Conflict, "Pipelines_Error_RestoreDuplicate")]
    [InlineData(OpStatus.Invalid, "Pipelines_Error_Limit")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Restoring_SendsIt_AndSaysWhyNot(OpStatus status, string? key)
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.ArchiveDealPipelineAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(status));

        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-pipeline-restore")).ConfigureAwait(true))!).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).ArchiveDealPipelineAsync(s_old, false, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        DomNode? error = await page.FindAsync(static n => n.Attribute("id") == "deal-stages-error").ConfigureAwait(true);
        Assert.Equal(key, error?.Text.Trim());
    }

    [Fact]
    public async Task ANameTwoSharedOnesAlreadyHave_IsLeftToTheServer()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.UpsertDealPipelineAsync(default!, default)
            .ReturnsForAnyArgs(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Conflict, Guid.Empty)));
        await EditAsync(page, s_support).ConfigureAwait(true);
        await NameAsync(page, "Bán hàng").ConfigureAwait(true);

        await SubmitAsync(page).ConfigureAwait(true);

        _ = await this.Data.Deals.ReceivedWithAnyArgs(1).UpsertDealPipelineAsync(default!, default).ConfigureAwait(true);
        Assert.Contains("Pipelines_Error_Duplicate", (await page.ByIdAsync("pipeline-name-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("manager", true, true, true)]
    [InlineData("manager without the directory", true, true, false)]
    [InlineData("member with only their own pipelines", false, false, false)]
    [InlineData("other agent", false, false, false)]
    [InlineData("reader", false, false, false)]
    public async Task EachCaller_GetsTheEntry_AndTheControlsOfTheirRights(string caller, bool enters, bool ownOffered, bool picker)
    {
        string[] permissions = caller switch
        {
            "manager" => [.. Lead, AdminPermissions.PipelineOwn],
            "manager without the directory" => [.. Handler, AdminPermissions.ConversationAssign, AdminPermissions.PipelineOwn],
            "member with only their own pipelines" => [.. Handler, AdminPermissions.PipelineOwn],
            "other agent" => Handler,
            _ => Reader,
        };
        Assert.Equal(enters, NavItem.For(permissions.Contains).Any(static i => i.Href == "deal-stages"));
        DealPipelineSnapshot[] listed = enters ? All() : [.. All().Select(static p => p with { CanChange = false })];
        DomRenderer page = await this.PageAsync(permissions, listed).ConfigureAwait(true);

        _ = await page.ByIdAsync("pipeline-head").ConfigureAwait(true);
        Assert.Equal(enters, await page.FindAsync(static n => n.Attribute("id") == "pipelines-new").ConfigureAwait(true) is not null);
        if (!enters)
        {
            // The tabs only choose what is looked at.
            Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Tag == "button" && !n.Has("data-pipeline"));
            return;
        }

        await page.ClickAsync(await page.ByIdAsync("pipelines-new").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(ownOffered, await page.FindAsync(static n => n.Attribute("id") == "pipeline-own").ConfigureAwait(true) is not null);
        await CheckAsync(page, "pipeline-members").ConfigureAwait(true);
        Assert.Equal(picker, await page.FindAsync(static n => n.Attribute("id") == "pipeline-member").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("everybody")]
    public async Task RenamingAndGivingToEverybody_SendTheChange(string what)
    {
        DomRenderer page = await this.PageAsync(null, Sales([New]), Support(false, [Colleague])).ConfigureAwait(true);
        DealPipelineDraft? sent = null;
        _ = this.Data.Deals.UpsertDealPipelineAsync(Arg.Do<DealPipelineDraft>(d => sent = d), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UpsertDealPipelineOutcome(OpStatus.Ok, s_support)));
        await EditAsync(page, s_support).ConfigureAwait(true);

        if (what == "name")
        {
            await NameAsync(page, "Gọi lại").ConfigureAwait(true);
        }
        else
        {
            await CheckAsync(page, "pipeline-everybody").ConfigureAwait(true);
        }

        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal(s_support, sent!.PipelineId);
        Assert.Equal(what == "name" ? "Gọi lại" : "Chăm sóc lại", sent.Name);
        Assert.Equal(what == "everybody", sent.ForEverybody);
        Assert.Equal(what == "name" ? [Colleague] : [], sent.MemberIds);
    }

    [Fact]
    public async Task ArchivingOneWithoutOpenDeals_AsksForNoTarget()
    {
        DomRenderer page = await this.PageAsync().ConfigureAwait(true);
        _ = this.Data.Deals.ArchiveDealPipelineAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        await ArchiveAsync(page, s_support).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("pipeline-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).ArchiveDealPipelineAsync(s_support, true, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "pipeline-move-to" or "pipeline-archive-confirm").ConfigureAwait(true));
        Assert.Equal(["Toast_PipelineArchived"], this.Toasts);
    }

    [Fact]
    public async Task AChangeOfTheDefaultPipeline_LeavesTheStepsOfAnotherAlone()
    {
        DealPipelineSnapshot support = Support();
        await this.SignInAsync(Lead, $"deal-stages?pipeline={s_support}", data => data.Use(Sales([New, Advise]), support)).ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<DealStages>().ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() =>
        {
            this.Data.Use(Sales([New with { Name = "Đổi tên" }, Advise, Quote]), support);
            this.Data.Stages.Announce();
        }).ConfigureAwait(true);

        Assert.Contains("Chăm sóc lại", (await page.ByIdAsync("stages-of").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal(
            ["Mới", "Tư vấn"],
            (await page.ByIdAsync("deal-stages-table").ConfigureAwait(true)).All().Where(static n => n.HasClass("stage-name")).Select(static n => n.Text.Trim()));
    }

    // A pipeline is opened by its tab; its actions stand above its steps.
    private static async Task<DomNode> HeadAsync(DomRenderer page, Guid pipeline)
    {
        DomNode? tab = await page.FindAsync(n => n.Tag == "button" && n.Attribute("data-pipeline") == pipeline.ToString()).ConfigureAwait(false);
        if (tab is not null)
        {
            await page.ClickAsync(tab).ConfigureAwait(false);
        }

        return (await page.NodesAsync().ConfigureAwait(false))
            .Single(n => n.Attribute("id") == "pipeline-head" && n.Attribute("data-pipeline") == pipeline.ToString());
    }

    private static async Task<IEnumerable<string>> ActionsAsync(DomRenderer page, Guid pipeline)
        => [.. (await HeadAsync(page, pipeline).ConfigureAwait(false)).All().Where(static n => n.Tag == "button")
            .SelectMany(static n => n.Attribute("class")!.Split(' ').Where(static c => c.StartsWith("act-", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)];

    private static async Task EditAsync(DomRenderer page, Guid pipeline)
        => await page.ClickAsync((await HeadAsync(page, pipeline).ConfigureAwait(false)).All().Single(static n => n.HasClass("act-pipeline-edit"))).ConfigureAwait(false);

    private static async Task ArchiveAsync(DomRenderer page, Guid pipeline)
        => await page.ClickAsync((await HeadAsync(page, pipeline).ConfigureAwait(false)).All().Single(static n => n.HasClass("act-pipeline-archive"))).ConfigureAwait(false);

    private static async Task NameAsync(DomRenderer page, string name)
        => await page.RaiseAsync(await page.ByIdAsync("pipeline-name").ConfigureAwait(false), "oninput", new ChangeEventArgs { Value = name }).ConfigureAwait(false);

    private static async Task CheckAsync(DomRenderer page, string id)
        => await page.RaiseAsync(await page.ByIdAsync(id).ConfigureAwait(false), "onchange", new ChangeEventArgs { Value = "on" }).ConfigureAwait(false);

    private static async Task SubmitAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(false))!, "onsubmit", EventArgs.Empty).ConfigureAwait(false);
}
