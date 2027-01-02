// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Components.People;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords.RecordFiles;

/// <summary>The files tab on the real page: what each caller gets, what is fetched, and what leaving or losing a right stops.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed partial class StaffFilesPageTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Manage = AdminPermissions.StaffRecordManage;
    private const string Reveal = AdminPermissions.StaffRecordReveal;

    private readonly FakeFileTransfer _transfer = new();
    private FakeStaffRecords _staff = default!;
    private FakeStaffFiles _server = default!;
    private Guid _person;

    public static TheoryData<string[]> Callers => new()
    {
        { [Read] },
        { [Read, Manage] },
        { [Read, Reveal] },
        { [Read, Manage, Reveal] },
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task EveryCaller_GetsExactlyItsControls_ForEveryKind(string[] nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        DomRenderer page = await this.OpenAsync(nodes, StaffFileRules.Slots).ConfigureAwait(true);
        bool manage = nodes.Contains(Manage);
        bool reveal = nodes.Contains(Reveal);

        foreach (StaffFile file in _server.Files)
        {
            DomNode row = Assert.Single(await page.NodesAsync().ConfigureAwait(true) is { } all ? All(all, n => n.Attribute("data-file") == file.FileId.ToString()) : []);
            bool picture = StaffFileRules.IsPicture(file.ContentType);
            Assert.Equal(reveal && picture, row.All().Any(static n => n.HasClass("act-file-view")));
            Assert.Equal(reveal, row.All().Any(static n => n.HasClass("act-file-download")));
            Assert.Equal(manage, row.All().Any(static n => n.HasClass("act-file-edit")));
            Assert.Equal(manage, row.All().Any(static n => n.HasClass("act-file-delete")));
        }

        foreach (StaffFileKind kind in StaffFileRules.Slots)
        {
            DomNode slot = await page.ByIdAsync("sf-slot-" + (int)kind).ConfigureAwait(true);
            Assert.Equal(manage, slot.All().Any(static n => n.Attribute("type") == "file"));
        }

        Assert.Equal(!reveal, await page.FindAsync(static n => n.Attribute("id") == "sf-no-reveal").ConfigureAwait(true) is not null);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task AStoreNotTakingFiles_OffersNoUpload_AndSaysSoOnceToWhoeverManages(string[] nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        DomRenderer page = await this.OpenAsync(nodes, StaffFileRules.Slots, encrypts: false).ConfigureAwait(true);
        IReadOnlyList<DomNode> all = await page.NodesAsync().ConfigureAwait(true);

        Assert.Empty(All(all, static n => n.Attribute("type") == "file"));
        Assert.Equal(nodes.Contains(Manage) ? 1 : 0, All(all, static n => n.Attribute("id") == "sf-not-taking").Count);
        Assert.Equal(nodes.Contains(Manage) ? _server.Files.Count : 0, All(all, static n => n.HasClass("act-file-delete")).Count);
        Assert.Equal(nodes.Contains(Reveal) ? _server.Files.Count : 0, All(all, static n => n.HasClass("act-file-download")).Count);
    }

    [Fact]
    public async Task ReadAlone_ShowsEveryFileWithoutAName()
    {
        DomRenderer page = await this.OpenAsync([Read], StaffFileRules.Slots).ConfigureAwait(true);
        IReadOnlyList<DomNode> all = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(StaffFileRules.Slots.Count, All(all, static n => n.HasClass("file-item")).Count);
        Assert.Empty(All(all, static n => n.HasClass("file-item__name")));
        Assert.DoesNotContain("tep-", all[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Người Thử thêm", all[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoIdFrontsAndOneOther_AreAllShown_EachDeletable()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], [StaffFileKind.IdCardFront, StaffFileKind.IdCardFront, StaffFileKind.Other]).ConfigureAwait(true);
        IReadOnlyList<DomNode> all = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(3, All(all, static n => n.HasClass("act-file-delete")).Count);
        _ = Assert.Single(All(all, static n => n.HasClass("file-several")));
    }

    [Fact]
    public async Task ShowingTheTab_ReconnectingAndChangingTab_FetchNothing()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], [StaffFileKind.Degree]).ConfigureAwait(true);
        await this.GoAsync(page, "personal").ConfigureAwait(true);
        await this.GoAsync(page, "files").ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([Read, Manage, Reveal])).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.Equal((0, 0), (_server.Opened, _server.Downloaded));
        Assert.Empty(_transfer.Shown);
        Assert.Empty(_transfer.Saved);
    }

    [Fact]
    public async Task WithoutAStorageAddress_TheListStays_AndSaysWhy()
    {
        this.Storage = new StorageOptions();
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], [StaffFileKind.Degree], keepStorage: true).ConfigureAwait(true);
        IReadOnlyList<DomNode> all = await page.NodesAsync().ConfigureAwait(true);

        _ = Assert.Single(All(all, static n => n.Attribute("id") == "sf-not-set-up"));
        Assert.Empty(All(all, static n => n.Attribute("type") == "file" || n.HasClass("act-file-download")));
        _ = Assert.Single(All(all, static n => n.HasClass("act-file-delete")));
    }

    [Theory]
    [InlineData(Read)]
    [InlineData(Manage)]
    public async Task LosingARight_DuringAnUpload_AsksNothing(string lost)
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], []).ConfigureAwait(true);
        _transfer.Held = new TaskCompletionSource<TransferResult>();
        await this.ChooseAsync(page, StaffFileKind.Degree).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.All().Any(static c => c.Attribute("id") == "sf-uploads"));

        string[] left = [.. new[] { Read, Manage, Reveal }.Where(n => n != lost)];
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!(left)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.Contains(TransferGroup.Upload, _transfer.Stopped);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "staff-leave-confirm").ConfigureAwait(true));
        Assert.Empty(_server.Completed);
        _ = _transfer.Held.TrySetResult(TransferResult.Done);
    }

    [Fact]
    public async Task LeavingDuringARun_AsksOnce_AndStaying_KeepsIt()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], []).ConfigureAwait(true);
        _transfer.Held = new TaskCompletionSource<TransferResult>();
        await this.ChooseAsync(page, StaffFileKind.Degree).ConfigureAwait(true);

        // A running upload holds back an update of the portal.
        PersonPage person = (await page.ComponentAsync<PersonPage>().ConfigureAwait(true))!;
        Assert.True((bool)typeof(PersonPage).GetProperty("HasUnfinishedWork", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(person)!);

        // The page asks in its own dialog, and stays until answered.
        NavigationLock guard = (await page.ComponentAsync<NavigationLock>().ConfigureAwait(true))!;
        LocationChangingContext leaving = new() { TargetLocation = "members", CancellationToken = CancellationToken.None };
        await page.Dispatcher.InvokeAsync(() => guard.OnBeforeInternalNavigation.InvokeAsync(leaving)).ConfigureAwait(true);

        DomNode question = await page.ByIdAsync("staff-leave-message").ConfigureAwait(true);
        Assert.Equal("StaffFile_Leave", question.Text.Trim());
        Assert.DoesNotContain(TransferGroup.Upload, _transfer.Stopped);
        _ = _transfer.Held.TrySetResult(TransferResult.Done);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        _ = Assert.Single(_server.Completed);
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("read")]
    public async Task NeitherSignOutNorLosingRead_IsHeldByTheQuestion(string how)
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], []).ConfigureAwait(true);
        _transfer.Held = new TaskCompletionSource<TransferResult>();
        await this.ChooseAsync(page, StaffFileKind.Degree).ConfigureAwait(true);
        Assert.NotNull(await page.ComponentAsync<NavigationLock>().ConfigureAwait(true));

        if (how == "read")
        {
            await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([Manage])).ConfigureAwait(true);
        }
        else
        {
            await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);
        }

        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        // The guard is gone with the page's content, and the upload has been stopped.
        Assert.Null(await page.ComponentAsync<NavigationLock>().ConfigureAwait(true));
        Assert.Contains(TransferGroup.Upload, _transfer.Stopped);
        _ = _transfer.Held.TrySetResult(TransferResult.Done);
        Assert.Empty(_server.Completed);
    }

    [Fact]
    public async Task AnAccountWithoutARecord_GoesToTheRecordsAddress_OnlyWhenNothingWaitsForARetry()
    {
        this.Storage = new StorageOptions { Origin = "https://store.example.com" };
        this.Transfer = _transfer;
        Guid account = Guid.CreateVersion7();
        await this.SignInAsync([Read, Manage, Reveal], "members/" + account + "/files").ConfigureAwait(true);
        _staff = new FakeStaffRecords(this.Session.StaffRecords);
        _server = new FakeStaffFiles(this.Session.StaffRecords);
        _staff.Accounts.Add(new AdminMemberSnapshot(account, "Người Thử", "thu@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
        DomRenderer page = await this.RenderAsync<PersonPage>(Parameters("files", account, default)).ConfigureAwait(true);
        Assert.Equal(0, _server.Listed);
        _transfer.Results.Enqueue(TransferResult.Failed);

        await this.ChooseAsync(page, StaffFileKind.Degree).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.Empty(this.Navigation.Visited);

        DomNode retry = (await page.FindAsync(static n => n.HasClass("act-upload-retry")).ConfigureAwait(true))!;
        await page.ClickAsync(retry).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.Contains("/files", Assert.Single(this.Navigation.Visited), StringComparison.Ordinal);
        _ = Assert.Single(_staff.Records);
    }

    [Fact]
    public void TheTabsSources_KeepNoNameAnywhere_ButHandFilesToTheTransferService()
    {
        string[] sources = [.. PortalAssets.WasmSourceFiles().Where(static f => Path.GetFileName(f).StartsWith("StaffFile", StringComparison.Ordinal))];

        Assert.True(sources.Length >= 10);
        Assert.All(sources, static f => Assert.DoesNotMatch(Store(), File.ReadAllText(f)));
        Assert.Contains(sources, static f => File.ReadAllText(f).Contains(nameof(IFileTransfer), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("await Js.InvokeVoidAsync(\"save\", file.Name)")]
    [InlineData("localStorage.setItem(\"last\", file.Name)")]
    [InlineData("<PageTitle>@file.Name</PageTitle>")]
    [InlineData("this._logger.LogInformation(file.Name); // ILogger")]
    public void TheScan_FindsAViolation(string source) => Assert.Matches(Store(), source);

    [GeneratedRegex("IJSRuntime|InvokeVoidAsync|localStorage|sessionStorage|indexedDB|caches\\.|Console\\.|ILogger|PageTitle|HeadContent|document\\.title|Toasts|ToastService|NavigateTo")]
    private static partial Regex Store();

    private static List<DomNode> All(IReadOnlyList<DomNode> nodes, Func<DomNode, bool> match)
        => [.. nodes[0].All().Where(match)];

    private static Dictionary<string, object?> Parameters(string tab, Guid account, Guid person)
        => new()
        {
            [nameof(PersonPage.RecordId)] = account == Guid.Empty ? person : Guid.Empty,
            [nameof(PersonPage.AccountId)] = account,
            [nameof(PersonPage.TabKey)] = tab == "personal" ? null : tab,
        };

    private Task GoAsync(DomRenderer page, string tab) => page.SetAsync(Parameters(tab, default, _person));

    private async Task ChooseAsync(DomRenderer page, StaffFileKind kind)
    {
        _transfer.Chosen.Clear();
        _transfer.Chosen.Add(("mot.pdf", "application/pdf", 10));
        DomNode input = await page.ByIdAsync("sf-file-" + (int)kind).ConfigureAwait(true);
        _ = page.RaiseAsync(input, "onchange", new ChangeEventArgs());
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
    }

    private async Task<DomRenderer> OpenAsync(
        string[] nodes, IReadOnlyList<StaffFileKind> kinds, bool encrypts = true, bool keepStorage = false)
    {
        if (!keepStorage)
        {
            this.Storage = new StorageOptions { Origin = "https://store.example.com" };
        }

        this.Transfer = _transfer;
        await this.SignInAsync(nodes, "members/records").ConfigureAwait(true);
        _staff = new FakeStaffRecords(this.Session.StaffRecords);
        _server = new FakeStaffFiles(this.Session.StaffRecords) { StoreEncrypts = encrypts };
        _person = _staff.Add("Người Thử").RecordId;
        for (int i = 0; i < kinds.Count; i++)
        {
            _ = _server.Add(_person, kinds[i], "tep-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png", i % 2 == 0 ? "image/png" : "application/pdf");
        }

        return await this.RenderAsync<PersonPage>(Parameters("files", default, _person)).ConfigureAwait(true);
    }
}
