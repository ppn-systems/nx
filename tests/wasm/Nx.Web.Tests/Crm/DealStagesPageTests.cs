// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Layout;
using Nx.Web.Pages.Crm;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>Renders the real page over a real <see cref="AdminSession"/> and uses it. Without resources a text is its key.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
public sealed class DealStagesPageTests : IAsyncLifetime
{
    private readonly FakeSocketSessionFactory _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly List<AdminSession> _created = [];
    private readonly List<IAsyncDisposable> _scopes = [];
    private readonly List<ChannelAccountsScreen> _channels = [];
    private readonly RecordingJs _js = new();
    private object? _toasts;
    private FakeTimeProvider _clock = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (IAsyncDisposable scope in this._scopes)
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }

        this._channels.ForEach(static screen => screen.Dispose());
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task List_ShowsEveryStepWithColourName_InOrder_WithTheFixedOutcomesLine()
    {
        (DomRenderer page, _) = await this.ShowAsync().ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(
            ["Mới", "Tư vấn", "Báo giá"],
            Within(nodes, "deal-stages-table").Where(static n => n.HasClass("stage-name")).Select(static n => n.Text.Trim()));
        Assert.Contains(nodes, static n => n.HasClass("swatch--blue"));
        Assert.Contains("Tags_Color_blue", Within(nodes, "deal-stages-table").First(static n => n.Tag == "tbody").Text, StringComparison.Ordinal);
        Assert.Contains(nodes, static n => n.HasClass("muted") && n.Text.Contains("DealStages_Fixed", StringComparison.Ordinal));
        Assert.Contains(Old.Name, Within(nodes, "deal-stages-archived-table").First().Text, StringComparison.Ordinal);
        Assert.DoesNotContain(nodes, static n => n.Attribute("id") is "stage-title" or "stage-archive-text");
    }

    [Fact]
    public async Task WithoutTheAssignRight_NoActionIsOffered()
    {
        (DomRenderer page, _) = await this.ShowAsync([AdminPermissions.ConversationRead, AdminPermissions.QuickReplyManage]).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.Contains(nodes, static n => n.HasClass("stage-name"));
        Assert.DoesNotContain(nodes, static n => n.Tag == "button");
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationRead, true)]
    [InlineData(AdminPermissions.ConversationAssign, false)]
    public async Task Shell_LeadsAMemberWithoutTheAssignRightAway(string permission, bool redirected)
    {
        this.EnqueueForTheShell([permission, AdminPermissions.MemberRead]);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        RecordingNavigation navigation = new();
        using ServiceProvider provider = this.Services(admin, navigation);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);

        _ = await renderer.Dispatcher.InvokeAsync(renderer.RenderComponentAsync<MainLayout>).ConfigureAwait(true);

        Assert.Equal(redirected, navigation.Visited.Count > 0);
    }

    [Fact]
    public async Task Add_TypesPicksAColourAndSaves()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("deal-stages-new").ConfigureAwait(true)).ConfigureAwait(true);
        await TypeAsync(page, "Chốt lịch").ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("stage-color-teal").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "on" }).ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        _ = await fake.Client.Received(1).UpsertDealStageAsync(Guid.Empty, "Chốt lịch", 0xFF00BFA5, PipelineId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-title").ConfigureAwait(true));
        Assert.Equal(["Toast_DealStageSaved"], this.Toasts);
    }

    [Fact]
    public async Task Rename_ADroppedConnection_KeepsTheDialogAndTheText_AndCancelCloses()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        _ = fake.Client.UpsertDealStageAsync(default, default!, default, default)
            .ReturnsForAnyArgs<Task<UpsertDealStageOutcome>>(static _ => throw new IOException("gone"));
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-edit").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("Tư vấn", (await page.ByIdAsync("stage-name").ConfigureAwait(true)).Attribute("value"));
        await TypeAsync(page, "Gọi lại").ConfigureAwait(true);

        await SubmitAsync(page).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Contains(nodes, static n => n.HasClass("error") && n.Text.Contains("Error_Network", StringComparison.Ordinal));
        Assert.Equal("Gọi lại", nodes.Single(static n => n.Attribute("id") == "stage-name").Attribute("value"));
        Assert.Empty(this.Toasts);
        await page.ClickAsync(nodes.Single(static n => n.Has("data-dialog-cancel"))).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-title").ConfigureAwait(true));
    }

    [Fact]
    public async Task AChangeFromOutsideDuringTyping_IsShown_TheTextStays_AndAVersionCanBeChosen()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-edit").ConfigureAwait(true)).ConfigureAwait(true);
        await TypeAsync(page, "Của tôi").ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => fake.Change(New, Advise with { Name = "Của người khác" })).ConfigureAwait(true);

        Assert.Equal("Của tôi", (await page.ByIdAsync("stage-name").ConfigureAwait(true)).Attribute("value"));
        Assert.Contains("DealStages_ChangedElsewhere", (await page.ByIdAsync("stage-changed").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.True((await page.ByIdAsync("stage-save").ConfigureAwait(true)).Has("disabled"));
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("stage-name") && n.Text.Trim() == "Của người khác");

        await page.ClickAsync(await page.ByIdAsync("stage-keep-mine").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.False((await page.ByIdAsync("stage-save").ConfigureAwait(true)).Has("disabled"));
        Assert.Equal("Của tôi", (await page.ByIdAsync("stage-name").ConfigureAwait(true)).Attribute("value"));

        await page.Dispatcher.InvokeAsync(() => fake.Change(New, Advise with { Name = "Lần nữa" })).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("stage-take-theirs").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("Lần nữa", (await page.ByIdAsync("stage-name").ConfigureAwait(true)).Attribute("value"));
    }

    [Fact]
    public async Task SavingAStepArchivedMeanwhile_SaysItStaysArchived()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-edit").ConfigureAwait(true)).ConfigureAwait(true);
        DealStageSnapshot archived = Advise with { IsArchived = true };
        await page.Dispatcher.InvokeAsync(() => fake.Change(New, archived)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("stage-keep-mine").ConfigureAwait(true)).ConfigureAwait(true);
        fake.Returns(OpStatus.Ok, New, archived);

        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal(["Toast_DealStageSavedArchived"], this.Toasts);
    }

    [Theory]
    [InlineData("act-up", "Tư vấn", "1,0,2")]
    [InlineData("act-down", "Tư vấn", "0,2,1")]
    public async Task Move_SendsTheOrder_AndPutsTheFocusBackOnTheButton(string button, string name, string order)
    {
        ArgumentNullException.ThrowIfNull(order);
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        DealStageSnapshot[] before = [New, Advise, Quote];
        DealStageSnapshot[] after = [.. order.Split(',').Select(i => before[int.Parse(i, CultureInfo.InvariantCulture)])];
        IReadOnlyList<Guid>? sent = null;
        _ = fake.Client.ReorderDealStagesAsync(Arg.Do<IReadOnlyList<Guid>>(ids => sent = ids), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        fake.Returns(OpStatus.Ok, after);

        // A kept element is captured once, so its reference is read before the click. The menu closes on a choice, so the
        // focus goes to the one button the row shows.
        DomNode edit = await ButtonOfAsync(page, name, "act-edit").ConfigureAwait(true);

        await page.ClickAsync(await ButtonOfAsync(page, name, button).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(after.Select(static s => s.StageId), sent);
        Assert.Equal(edit.ReferenceId, Assert.Single(this._js.Focused));
        Assert.Equal(after.Select(static s => s.Name), (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("stage-name")).Take(3).Select(static n => n.Text.Trim()));
    }

    [Fact]
    public async Task Move_AtTheEnds_IsNotOffered()
    {
        (DomRenderer page, _) = await this.ShowAsync().ConfigureAwait(true);

        Assert.DoesNotContain(await RowNodesAsync(page, "Mới").ConfigureAwait(true), static n => n.HasClass("act-up"));
        Assert.DoesNotContain(await RowNodesAsync(page, "Báo giá").ConfigureAwait(true), static n => n.HasClass("act-down"));
        Assert.Contains(await RowNodesAsync(page, "Mới").ConfigureAwait(true), static n => n.HasClass("act-down"));
        Assert.Contains(await RowNodesAsync(page, "Báo giá").ConfigureAwait(true), static n => n.HasClass("act-up"));
    }

    [Fact]
    public async Task OnePipeline_OpensOnItsSteps_WithoutTabs()
    {
        (DomRenderer page, _) = await this.ShowAsync().ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "pipeline-tabs").ConfigureAwait(true));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "pipelines-table").ConfigureAwait(true));
        _ = await page.ByIdAsync("deal-stages-table").ConfigureAwait(true);
        _ = await page.ByIdAsync("pipeline-head").ConfigureAwait(true);
    }

    [Fact]
    public async Task ARowShowsOneButton_TheRestIsInItsMenu_AndTheArchiveIsClosed()
    {
        (DomRenderer page, _) = await this.ShowAsync().ConfigureAwait(true);

        IReadOnlyList<DomNode> row = await RowNodesAsync(page, "Tư vấn").ConfigureAwait(true);

        Assert.Equal(["act-edit"], row.Where(static n => n.Tag == "button" && n.HasClass("btn") && !n.HasClass("menu__trigger"))
            .SelectMany(static n => n.Attribute("class")!.Split(' ')).Where(static c => c.StartsWith("act-", StringComparison.Ordinal)));
        Assert.Equal(3, row.Count(static n => n.HasClass("menu__item")));
        DomNode archived = await page.ByIdAsync("deal-stages-archived").ConfigureAwait(true);
        Assert.Equal("details", archived.Tag);
        Assert.False(archived.Has("open"));
    }

    [Fact]
    public async Task Move_Refused_IsShownAboveTheList()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        _ = fake.Client.ReorderDealStagesAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));

        await page.ClickAsync(await ButtonOfAsync(page, "Mới", "act-down").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains("DealStages_Error_Order", (await page.ByIdAsync("deal-stages-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Empty(this._js.Focused);
    }

    [Fact]
    public async Task Archive_WithOpenDeals_TheDialogAsksForTheStepToMoveThemTo()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict), Task.FromResult(OpStatus.Ok));
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-move-to").ConfigureAwait(true));
        Assert.Equal(("deal-stages", true), this._js.Reports[^1]);

        // The status is there and silent before the question changes, so that its text is announced.
        DomNode status = await page.ByIdAsync("stage-move-note").ConfigureAwait(true);
        Assert.Equal("status", status.Attribute("role"));
        Assert.Empty(status.Text.Trim());

        await page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        DomNode select = await page.ByIdAsync("stage-move-to").ConfigureAwait(true);
        Assert.Equal(
            [Guid.Empty.ToString(), New.StageId.ToString(), Quote.StageId.ToString()],
            select.All().Where(static n => n.Tag == "option").Select(static n => n.Attribute("value")));
        Assert.Contains("DealStages_MoveNote", (await page.ByIdAsync("stage-move-note").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Contains("DealStages_ArchiveMove", (await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        await page.RaiseAsync(select, "onchange", new ChangeEventArgs { Value = Quote.StageId.ToString() }).ConfigureAwait(true);
        Assert.Equal(Quote.StageId.ToString(), (await page.ByIdAsync("stage-move-to").ConfigureAwait(true)).Attribute("value"));

        await page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await fake.Client.Received(1).ArchiveDealStageAsync(Advise.StageId, true, Quote.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-archive-text").ConfigureAwait(true));
        Assert.Equal(["Toast_DealStageArchived"], this.Toasts);
        Assert.Equal(("deal-stages", false), this._js.Reports[^1]);
    }

    [Fact]
    public async Task Archive_Refused_StaysInTheDialog_AndAChangeFromOutsideIsSaid()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden));
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("error") && n.Text.Contains("Error_Forbidden", StringComparison.Ordinal));
        Assert.Empty(this.Toasts);

        await page.ClickAsync((await page.FindAsync(static n => n.Has("data-dialog-cancel")).ConfigureAwait(true))!).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-archive-text").ConfigureAwait(true));
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => fake.Change(New, Advise with { Name = "Khác" })).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("error") && n.Text.Contains("DealStages_ArchiveChanged", StringComparison.Ordinal));
    }

    // The owner of a pipeline who sees only some customers learns from the refusal that the step is not theirs to archive.
    [Fact]
    public async Task Archive_BlockedByAnUnseenCustomer_SaysSo_AndOffersNoMove()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync(permissions: [AdminPermissions.ConversationRead], ownPipeline: true).ConfigureAwait(true);
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden));
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.Tag == "p" && n.Text.Contains("Crm_ArchiveMayRefuse", StringComparison.Ordinal));

        await page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("error") && n.Text.Contains("Crm_ArchiveBlocked", StringComparison.Ordinal));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-move-to").ConfigureAwait(true));
        Assert.Contains("Common_Close", (await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "stage-archive-text").ConfigureAwait(true));
        _ = await fake.Client.ReceivedWithAnyArgs(1).ArchiveDealStageAsync(default, default, default, default).ConfigureAwait(true);
    }

    // A count of a member who sees only some customers says so, and none seen is not said to be an empty step.
    [Theory]
    [InlineData(2, "Crm_ArchiveStandingSeen")]
    [InlineData(0, "Crm_ArchiveNone")]
    public async Task Archive_ByAMemberWhoSeesNotEveryone_SaysTheCountIsOfThoseSeen(int seen, string said)
    {
        (DomRenderer page, _) = await this.ShowAsync(permissions: [AdminPermissions.ConversationRead], ownPipeline: true, standing: seen).ConfigureAwait(true);

        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains(
            await page.NodesAsync().ConfigureAwait(true),
            n => n.Tag == "p" && n.Text.Contains(said, StringComparison.Ordinal) && n.Text.Contains("Crm_ArchiveMayRefuse", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLastStepInUse_OffersNoArchive()
    {
        (DomRenderer page, _) = await this.ShowAsync(stages: [New, Old]).ConfigureAwait(true);

        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-archive"));
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-edit"));
    }

    [Fact]
    public async Task Restore_SendsAndSaysSo()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);

        await page.ClickAsync(await ButtonOfAsync(page, Old.Name, "act-restore").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await fake.Client.Received(1).ArchiveDealStageAsync(Old.StageId, false, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_DealStageRestored"], this.Toasts);
    }

    [Fact]
    public async Task ARefusedList_CanBeRetried()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync(status: OpStatus.Unavailable).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.Text.Contains("Error_Unavailable", StringComparison.Ordinal));
        fake.Returns(OpStatus.Ok, New);

        await page.ClickAsync((await page.FindAsync(static n => n.Tag == "button" && n.Text.Contains("State_Retry", StringComparison.Ordinal)).ConfigureAwait(true))!).ConfigureAwait(true);

        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("stage-name"));
    }

    [Fact]
    public async Task Vietnamese_SaysTheOutcomesAreThere_CountsTheSteps_AndNamesEachMoveButton()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            (DomRenderer page, _) = await this.ShowAsync(translated: true).ConfigureAwait(true);

            IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

            Assert.Equal("Có đơn và Không mua luôn có sẵn. Đang dùng 3/8 bước.", nodes.First(static n => n.HasClass("muted")).Text.Trim());
            Assert.Equal("Lên: Tư vấn", (await ButtonOfAsync(page, "Tư vấn", "act-up").ConfigureAwait(true)).Attribute("aria-label"));
            Assert.Equal("Xuống: Tư vấn", (await ButtonOfAsync(page, "Tư vấn", "act-down").ConfigureAwait(true)).Attribute("aria-label"));
            await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Equal("Lưu trữ bước “Tư vấn”?", (await page.ByIdAsync("stage-archive-text").ConfigureAwait(true)).Text.Trim());
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task ARequestInFlight_HoldsBackAnUpdate_AndItsButtonsWait()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        TaskCompletionSource<OpStatus> pending = new();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(pending.Task);
        DomNode restore = await ButtonOfAsync(page, Old.Name, "act-restore").ConfigureAwait(true);

        Task click = page.ClickAsync(restore);

        Assert.True((await ButtonOfAsync(page, Old.Name, "act-restore").ConfigureAwait(true)).Has("disabled"));
        Assert.True((await ButtonOfAsync(page, "Tư vấn", "act-up").ConfigureAwait(true)).Has("disabled"));
        Assert.Equal(("deal-stages", true), this._js.Reports[^1]);
        pending.SetResult(OpStatus.Ok);
        await click.ConfigureAwait(true);
        Assert.Equal(("deal-stages", false), this._js.Reports[^1]);
    }

    [Fact]
    public async Task WhileASaveIsInFlight_TheSaveButtonIsBusy()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        TaskCompletionSource<UpsertDealStageOutcome> pending = new();
        _ = fake.Client.UpsertDealStageAsync(default, default!, default, default).ReturnsForAnyArgs(pending.Task);
        await page.ClickAsync(await page.ByIdAsync("deal-stages-new").ConfigureAwait(true)).ConfigureAwait(true);
        await TypeAsync(page, "Chốt").ConfigureAwait(true);

        Task submit = SubmitAsync(page);

        DomNode save = await page.ByIdAsync("stage-save").ConfigureAwait(true);
        Assert.True(save.Has("disabled"));
        Assert.Equal("true", save.Attribute("aria-busy"));
        pending.SetResult(new UpsertDealStageOutcome(OpStatus.Ok, Guid.CreateVersion7()));
        await submit.ConfigureAwait(true);
    }

    [Fact]
    public async Task WhileAnArchiveIsInFlight_TheConfirmButtonIsBusy()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        TaskCompletionSource<OpStatus> pending = new();
        _ = fake.Client.ArchiveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(pending.Task);
        await page.ClickAsync(await ButtonOfAsync(page, "Tư vấn", "act-archive").ConfigureAwait(true)).ConfigureAwait(true);

        Task click = page.ClickAsync(await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true));

        Assert.Equal("true", (await page.ByIdAsync("stage-archive-confirm").ConfigureAwait(true)).Attribute("aria-busy"));
        pending.SetResult(OpStatus.Ok);
        await click.ConfigureAwait(true);
    }

    [Fact]
    public async Task LeavingThePage_EndsItsSubscription()
    {
        (DomRenderer page, FakeDealStages fake) = await this.ShowAsync().ConfigureAwait(true);
        fake.Subscription.DidNotReceive().Dispose();

        await page.DisposeAsync().ConfigureAwait(true);

        fake.Subscription.Received(1).Dispose();
    }

    // The toast service is internal to the portal: its list is read through reflection.
    private IReadOnlyList<string> Toasts
    {
        get
        {
            object items = this._toasts!.GetType().GetProperty("Items")!.GetValue(this._toasts)!;
            return [.. ((IEnumerable<object>)items).Select(static toast => (string)toast.GetType().GetProperty("Key")!.GetValue(toast)!)];
        }
    }

    private static IEnumerable<DomNode> Within(IEnumerable<DomNode> nodes, string id) => nodes.Single(n => n.Attribute("id") == id).All();

    private static async Task<DomNode> ButtonOfAsync(DomRenderer page, string step, string cssClass)
        => (await page.NodesAsync().ConfigureAwait(false))
            .Single(n => n.Tag == "tr" && n.All().Any(c => c.HasClass("stage-name") && c.Text.Trim().StartsWith(step, StringComparison.Ordinal)))
            .All().Single(n => n.HasClass(cssClass));

    private static async Task<IReadOnlyList<DomNode>> RowNodesAsync(DomRenderer page, string step)
        => [.. (await page.NodesAsync().ConfigureAwait(false))
            .Single(n => n.Tag == "tr" && n.All().Any(c => c.HasClass("stage-name") && c.Text.Trim().StartsWith(step, StringComparison.Ordinal)))
            .All()];

    private static async Task TypeAsync(DomRenderer page, string text)
        => await page.RaiseAsync(await page.ByIdAsync("stage-name").ConfigureAwait(false), "oninput", new ChangeEventArgs { Value = text }).ConfigureAwait(false);

    private static async Task SubmitAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(false))!, "onsubmit", EventArgs.Empty).ConfigureAwait(false);

    private void EnqueueForTheShell(string[] permissions)
    {
        ISocketSession session = this.NewSession(permissions);
        this._factory.Enqueue(session);

        // The shell starts the session once more when it is first shown.
        this._factory.Enqueue(this.NewSession(permissions));
    }

    private ISocketSession NewSession(string[] permissions)
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", permissions)));
        return session;
    }

    private async Task<(DomRenderer Page, FakeDealStages Fake)> ShowAsync(
        string[]? permissions = null, DealStageSnapshot[]? stages = null, OpStatus status = OpStatus.Ok, bool translated = false,
        bool ownPipeline = false, int? standing = null)
    {
        ISocketSession session = this.NewSession(permissions ?? ["*"]);
        FakeDealStages fake = new(session.Deals, stages ?? [New, Advise, Quote, Old]);
        if (status != OpStatus.Ok)
        {
            fake.Returns(status);
        }

        // The server offers a change only to who may make it.
        if (permissions is not null && !permissions.Contains(AdminPermissions.ConversationAssign))
        {
            fake.ReturnsPipelines(OpStatus.Ok, Sales(stages ?? [New, Advise, Quote, Old]) with { CanChange = ownPipeline });
        }

        if (standing is { } seen)
        {
            _ = session.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new CustomerTotalsOutcome(
                OpStatus.Ok, seen, 0, 0, 0, seen == 0 ? [] : [new CustomerStageTotalSnapshot(Advise.StageId, seen, 0)], 0, 0, 0)));
        }

        this._clock = fake.Time;
        this._factory.Enqueue(session);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        ServiceProvider provider = this.Services(admin, new RecordingNavigation(), translated);
        this._scopes.Add(provider);
        object toasts = provider.GetRequiredService(typeof(Tags).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        this._toasts = toasts;
        DomRenderer page = new(provider, this._js);
        this._scopes.Insert(0, page);
        await page.ShowAsync<DealStages>().ConfigureAwait(true);
        return (page, fake);
    }

    private async Task<AdminSession> SignInAsync()
    {
        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, Guid.CreateVersion7(), new FakeTimeProvider(), this._vault).ConfigureAwait(true);
        this._created.Add(admin);
        return admin;
    }

    private ServiceProvider Services(AdminSession admin, NavigationManager navigation, bool translated = false)
    {
        ServiceCollection services = PortalPageHarness.Services(admin, this._clock, navigation, this._js, translated ? "Resources" : string.Empty);
        ChannelAccountsScreen channels = new(() => admin.ChannelAccounts, admin.Can, new FakeTimeProvider());
        this._channels.Add(channels);
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => null, admin.Can, () => admin.IsOrganizationAdmin, this._clock));
        _ = services.AddSingleton(channels);
        _ = services.AddSingleton(typeof(Tags).Assembly.GetType("Nx.Web.Services.PortalBrand", throwOnError: true)!);
        return services.BuildServiceProvider();
    }

    private sealed class RecordingNavigation : NavigationManager
    {
        public RecordingNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/deal-stages");

        public List<string> Visited { get; } = [];

        protected override void NavigateToCore(string uri, NavigationOptions options) => this.Visited.Add(uri);

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
