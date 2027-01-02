// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.Layout;
using Nx.Web.Pages.Organization;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>The page of the file library: what each right shows, what is asked for and what stays after leaving.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class FileLibraryPageTests : CrmHarness
{
    private const string Right = AdminPermissions.FileLibraryRead;
    private const string Name = "bang-luong-thang-ba.png";
    private const string Sender = "Lê Thử Nghiệm";
    private const string Room = "Phòng họp thử";
    private const string GroupName = "Cô Ba Thử";

    // The attributes a reader is told.
    private static readonly string[] s_said = ["title", "alt", "aria-label"];

    private readonly List<LibraryQuery> _queries = [];
    private readonly List<(IReadOnlyList<Guid> Ids, LibraryLinkIntent Intent)> _asked = [];
    private LibraryFileSnapshot[] _first = [];
    private LibraryFileSnapshot[] _second = [];
    private Func<LibraryQuery, Task<LibraryPageSnapshot>>? _list;
    private Func<IReadOnlyList<Guid>, LibraryLinkIntent, Task<LibraryLinksSnapshot>>? _links;

    private IFileLibrarySocketClient Client => this.Session.Library;

    [Fact]
    public async Task WithoutTheRight_NothingIsAsked_AndTheAddressGoesElsewhere()
    {
        DomRenderer page = await this.OpenAsync([AdminPermissions.MemberRead]).ConfigureAwait(true);

        Assert.Empty(this.Client.ReceivedCalls());
        Assert.Null(this.LibraryScript.Watched);
        Assert.NotEqual("https://admin.example.com/files", this.Navigation.Uri);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-recorded").ConfigureAwait(true));
        Assert.DoesNotContain(NavItem.For(this.Admin.Can), static item => item.Href == "files");
    }

    [Fact]
    public async Task WithTheRight_TheMenuHasTheLibraryAfterStorage_AndThePageSaysThatOpeningIsRecorded()
    {
        _first = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        Assert.Contains(NavItem.For(this.Admin.Can), static item => item.Href == "files");
        Assert.Equal("Files_Recorded", (await page.ByIdAsync("files-recorded").ConfigureAwait(true)).Text);
        Assert.Equal("files-page", this.LibraryScript.Watched);
    }

    [Fact]
    public async Task EveryKindOfCard_SaysWhatItMay()
    {
        LibraryFileSnapshot open = LibraryData.File(name: Name, sender: Sender, placeName: Room, elsewhere: true);
        LibraryFileSnapshot closed = LibraryData.File(isPrivate: true, mayOpen: false, name: string.Empty, placeName: "Nhóm kín thử", sender: Sender);
        LibraryFileSnapshot direct = LibraryData.File(LibraryPlace.Direct, mayOpen: false, name: string.Empty, placeName: string.Empty);
        LibraryFileSnapshot group = LibraryData.File(LibraryPlace.Customer, groupMember: true, sender: string.Empty, placeName: "Nhóm thử");
        LibraryFileSnapshot staff = LibraryData.File(LibraryPlace.StaffRecord, LibraryFileKind.Document, name: string.Empty, sender: string.Empty);
        LibraryFileSnapshot big = LibraryData.File(size: 4 * 1024 * 1024);
        LibraryFileSnapshot sound = LibraryData.File(kind: LibraryFileKind.Audio);
        _first = [open, closed, direct, group, staff, big, sound];
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        DomNode openCard = await CardAsync(page, open).ConfigureAwait(true);
        Assert.Contains(Sender, openCard.Text, StringComparison.Ordinal);
        // The name comes first; the place of a named file is in the panel.
        Assert.Contains(Name, openCard.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Room, openCard.Text, StringComparison.Ordinal);
        Assert.Contains("Files_AlsoElsewhere", openCard.Text, StringComparison.Ordinal);
        Assert.Contains(openCard.All(), static n => n.Has("data-library-tile"));

        foreach (LibraryFileSnapshot file in new[] { closed, direct })
        {
            DomNode card = await CardAsync(page, file).ConfigureAwait(true);
            Assert.DoesNotContain("Files_Where", card.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Nhóm kín", card.Text, StringComparison.Ordinal);
            Assert.Contains(card.All(), static n => n.HasClass("file-mark--lock"));
            Assert.DoesNotContain(card.All(), static n => n.Has("data-library-tile") || n.Tag == "canvas");
        }

        Assert.Contains("Files_Sender_GroupMember", (await CardAsync(page, group).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        DomNode staffCard = await CardAsync(page, staff).ConfigureAwait(true);
        Assert.DoesNotContain(staffCard.All(), static n => n.HasClass("file-card__who") || n.Has("data-library-tile"));
        DomNode bigCard = await CardAsync(page, big).ConfigureAwait(true);
        Assert.Contains("Files_PressToSee", bigCard.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(bigCard.All(), static n => n.Has("data-library-tile"));
        Assert.Contains((await CardAsync(page, sound).ConfigureAwait(true)).All(), static n => n.HasClass("file-mark--audio"));
    }

    // D12: whatever a reply carries, a file that may not be opened shows its kind and size and no name.
    [Theory]
    [InlineData(LibraryPlace.Channel, true, false)]
    [InlineData(LibraryPlace.Channel, true, true)]
    [InlineData(LibraryPlace.Direct, false, true)]
    [InlineData(LibraryPlace.StaffRecord, false, true)]
    public async Task AClosedFile_ShowsKindAndSizeOnly_EvenWhenTheReplyNamesIt(LibraryPlace place, bool isPrivate, bool mayOpen)
    {
        LibraryFileSnapshot file = LibraryData.File(place, LibraryFileKind.Document, name: Name, isPrivate: isPrivate, mayOpen: mayOpen);
        _first = [file];
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        DomNode card = await CardAsync(page, file).ConfigureAwait(true);
        Assert.Contains("Files_Kind_Document", card.Text, StringComparison.Ordinal);
        await page.ClickAsync(card).ConfigureAwait(true);

        Assert.Contains("Files_Kind_Document", (await page.ByIdAsync("files-detail-title").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        // No place, on the card or in the panel; a file of a staff record has no sender and no time either.
        DomNode panel = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("panel-side"));
        foreach (DomNode shown in new[] { card, panel })
        {
            Assert.DoesNotContain("Files_Where", shown.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Files_Fact_Where", shown.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Files_Fact_Pixels", shown.Text, StringComparison.Ordinal);
        }

        bool elsewhere = place == LibraryPlace.StaffRecord;
        Assert.Equal(elsewhere, !panel.Text.Contains("Files_Fact_When", StringComparison.Ordinal));
        Assert.Equal(elsewhere, !card.All().Any(static n => n.HasClass("file-card__when")));
        Assert.Equal(elsewhere, panel.Text.Contains("Files_Why_Elsewhere", StringComparison.Ordinal));
        Assert.DoesNotContain(
            await page.NodesAsync().ConfigureAwait(true),
            static n => n.Text.Contains(Name, StringComparison.Ordinal)
                || s_said.Any(a => n.Attribute(a)?.Contains(Name, StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task AClosedFile_HasNoLinkAsked_EvenWhenTheReplySaysItMayBeOpened()
    {
        // The second half of each pair is closed by its place alone.
        LibraryFileSnapshot[] closed =
        [
            LibraryData.File(isPrivate: true, mayOpen: false),
            LibraryData.File(isPrivate: true, mayOpen: true),
            LibraryData.File(LibraryPlace.Direct, mayOpen: true),
            LibraryData.File(LibraryPlace.StaffRecord, mayOpen: true),
            LibraryData.File(LibraryPlace.DataExport, mayOpen: true),
            LibraryData.File(mayOpen: false),
        ];
        _first = closed;
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        _ = this.LibraryScript.Show([.. closed.Select(static f => f.ObjectId)]);
        this.Time.Advance(TimeSpan.FromSeconds(2));

        await page.ClickAsync(await CardAsync(page, closed[0]).ConfigureAwait(true)).ConfigureAwait(true);
        for (int i = 1; i < closed.Length; i++)
        {
            // A step to a file with a picture rests first: a broken rule must fail here rather than wait for ever.
            Task step = page.ClickAsync(await page.ByIdAsync("files-next").ConfigureAwait(true));
            this.Time.Advance(TimeSpan.FromSeconds(1));
            await step.ConfigureAwait(true);
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "files-download" or "files-picture").ConfigureAwait(true));
            Assert.NotEmpty((await page.ByIdAsync("files-why").ConfigureAwait(true)).Text);
        }

        Assert.Empty(_asked);
        Assert.Empty(this.LibraryScript.Opens);
        Assert.Empty(this.LibraryScript.Loads);
        Assert.Empty(this.LibraryScript.Saves);
    }

    [Fact]
    public async Task TheNameOfAMemberOfACustomersGroup_IsShownOnlyOnceTheFileIsOpened()
    {
        LibraryFileSnapshot file = LibraryData.File(LibraryPlace.Customer, groupMember: true, sender: string.Empty, placeName: "Nhóm thử");
        _first = [file];
        _links = (ids, intent) => Task.FromResult(LibraryData.Links(ids, intent, GroupName));
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(LibraryLinkIntent.Tiles, Assert.Single(_asked).Intent);
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Text.Contains(GroupName, StringComparison.Ordinal));

        await page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(GroupName, (await page.ByIdAsync("files-sender").ConfigureAwait(true)).Text);
        Assert.DoesNotContain(GroupName, (await CardAsync(page, file).ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoNameOfAFileAPersonOrAPlace_GoesIntoTheAddress_AToast_OrACallIntoTheBrowser()
    {
        const string Customer = "Khách Thử Riêng";
        LibraryFileSnapshot file = LibraryData.File(name: Name, sender: Sender, placeName: Room);
        _first = [file];
        DomRenderer page = await this.OpenAsync(
            [Right],
            figures: LibraryData.Figures(
                [
                    new LibrarySenderSnapshot(Guid.CreateVersion7(), Sender, false, false, false, 2, 10),
                    new LibrarySenderSnapshot(Guid.CreateVersion7(), Customer, false, true, false, 2, 10),
                ],
                [
                    new LibraryPlaceSnapshot(Guid.CreateVersion7(), LibraryPlace.Channel, Room, false, false, false, 2, 10),
                    new LibraryPlaceSnapshot(Guid.CreateVersion7(), LibraryPlace.Customer, Customer, false, false, false, 2, 10),
                ])).ConfigureAwait(true);

        foreach ((string rows, int row) in new[] { ("act-sender", 0), ("act-place", 0), ("act-sender", 1), ("act-place", 1) })
        {
            await page.ClickAsync((await FiguresAsync(page).ConfigureAwait(true)).Where(n => n.HasClass(rows)).ElementAt(row)).ConfigureAwait(true);
        }

        await page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("files-download").ConfigureAwait(true)).ConfigureAwait(true);

        _ = Assert.Single(this.LibraryScript.Saves);
        Assert.Equal(4, this.Navigation.Visited.Count);
        string titles = string.Join('\n', (await page.NodesAsync().ConfigureAwait(true)).Select(static n => n.Attribute("title")));
        Assert.DoesNotContain(Customer, titles, StringComparison.Ordinal);
        string outside = string.Join(
            '\n',
            this.Navigation.Visited.Append(this.Navigation.Uri).Concat(this.Js.Calls.Select(static c => c.Arguments)).Concat(this.Toasts));
        Assert.DoesNotContain(Name, outside, StringComparison.Ordinal);
        Assert.DoesNotContain(Sender, outside, StringComparison.Ordinal);
        Assert.DoesNotContain(Room, outside, StringComparison.Ordinal);
        Assert.DoesNotContain(Customer, outside, StringComparison.Ordinal);
        Assert.DoesNotContain("sig=secret", outside, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APageThatArrivesAfterLeaving_BringsNothingBack()
    {
        TaskCompletionSource<LibraryPageSnapshot> late = new();
        _list = query => query.Kind == LibraryFileKind.Any ? Task.FromResult(LibraryData.Page(false, LibraryData.File())) : late.Task;
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        await FilterAsync(page, LibraryFileKind.Video).ConfigureAwait(true);

        await this.LeaveAsync(page).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => late.SetResult(LibraryData.Page(false, LibraryData.File(sender: Sender)))).ConfigureAwait(true);

        Assert.Null(this.LibraryScript.Watched);
        Assert.True(this.LibraryScript.Clears > 0);
        Assert.Empty(this.LibraryScript.Loads);
    }

    [Fact]
    public async Task APageOfTheFilterBefore_IsNotShownUnderTheNewOne()
    {
        TaskCompletionSource<LibraryPageSnapshot> late = new();
        LibraryFileSnapshot old = LibraryData.File(sender: "Người Cũ");
        LibraryFileSnapshot fresh = LibraryData.File(sender: "Người Mới");
        _list = query => query.Kind == LibraryFileKind.Video ? late.Task : Task.FromResult(LibraryData.Page(false, fresh));
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        await FilterAsync(page, LibraryFileKind.Video).ConfigureAwait(true);
        await FilterAsync(page, LibraryFileKind.Picture).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => late.SetResult(LibraryData.Page(false, old))).ConfigureAwait(true);

        Assert.EndsWith("files?kind=picture", this.Navigation.Uri, StringComparison.Ordinal);
        _ = await CardAsync(page, fresh).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(n => n.Attribute("data-card") == old.ObjectId.ToString()).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("leave")]
    [InlineData("sign-out")]
    [InlineData("right")]
    public async Task AfterLeaving_SigningOutOrLosingTheRight_ALinkThatArrivesOpensNothing(string how)
    {
        TaskCompletionSource<LibraryLinksSnapshot> late = new();
        LibraryFileSnapshot file = LibraryData.File(name: Name);
        _first = [file];
        _links = (_, _) => late.Task;
        DomRenderer page = await this.OpenAsync([Right, AdminPermissions.MemberRead]).ConfigureAwait(true);
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));
        Task opening = page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true));

        if (how == "leave")
        {
            await this.LeaveAsync(page).ConfigureAwait(true);
        }
        else if (how == "sign-out")
        {
            await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);
        }
        else
        {
            await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);
        }

        await page.Dispatcher.InvokeAsync(() => late.SetResult(LibraryData.Links([file.ObjectId], LibraryLinkIntent.Open))).ConfigureAwait(true);
        await opening.ConfigureAwait(true);
        this.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Empty(this.LibraryScript.Opens);
        Assert.Empty(this.LibraryScript.Loads);
        Assert.True(this.LibraryScript.Clears > 0);
    }

    [Fact]
    public async Task ARightThatComesBack_ReadsAndWatchesAgain()
    {
        LibraryFileSnapshot file = LibraryData.File();
        _first = [file];
        DomRenderer page = await this.OpenAsync([Right, AdminPermissions.MemberRead]).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);
        Assert.Null(this.LibraryScript.Watched);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([Right])).ConfigureAwait(true);

        Assert.Equal("files-page", this.LibraryScript.Watched);
        _ = await CardAsync(page, file).ConfigureAwait(true);
        _ = this.Client.Received(2).GetFiguresAsync(Arg.Any<System.Threading.CancellationToken>());
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));
        _ = Assert.Single(this.LibraryScript.Loads);
    }

    [Fact]
    public async Task RetryAfterARefusal_WatchesAgain_SoSmallPicturesLoad()
    {
        LibraryFileSnapshot file = LibraryData.File();
        _first = [file];
        bool refused = true;
        _links = (ids, intent) => Task.FromResult(refused ? new LibraryLinksSnapshot(OpStatus.Forbidden, []) : LibraryData.Links(ids, intent));
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        _ = this.LibraryScript.Show(file.ObjectId);
        await page.Dispatcher.InvokeAsync(() => this.Time.Advance(TimeSpan.FromSeconds(1))).ConfigureAwait(true);
        Assert.Null(this.LibraryScript.Watched);

        refused = false;
        await page.ClickAsync(await page.FindAsync(static n => n.Tag == "button" && n.Text.Trim() == "State_Retry").ConfigureAwait(true)
            ?? throw new InvalidOperationException()).ConfigureAwait(true);

        Assert.Equal("files-page", this.LibraryScript.Watched);
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));
        _ = Assert.Single(this.LibraryScript.Loads);
    }

    [Fact]
    public async Task LosingTheRight_TheShellLeavesThePage_SoARightThatComesBackStartsANewOne()
    {
        await this.SignInAsync([Right, AdminPermissions.MemberRead], "files").ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<MainLayout>().ConfigureAwait(true);
        Assert.Equal("https://admin.example.com/files", this.Navigation.Uri);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([AdminPermissions.MemberRead])).ConfigureAwait(true);

        Assert.NotEqual("https://admin.example.com/files", this.Navigation.Uri);
    }

    [Fact]
    public async Task NextAndPrevious_CrossThePageBorder_AndAskOnlyForTheFileRestedOn()
    {
        _first = [LibraryData.File(), LibraryData.File()];
        _second = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        await page.ClickAsync(await CardAsync(page, _first[0]).ConfigureAwait(true)).ConfigureAwait(true);

        // Two steps without a rest: only the second file reached is asked for.
        Task one = page.ClickAsync(await page.ByIdAsync("files-next").ConfigureAwait(true));
        Task two = page.ClickAsync(await page.ByIdAsync("files-next").ConfigureAwait(true));
        this.Time.Advance(FileLibraryScreen.Rest);
        await Task.WhenAll(one, two).ConfigureAwait(true);

        Assert.Equal(2, _queries.Count);
        Assert.Equal(_first[1].ObjectId, _queries[1].After!.ObjectId);
        Assert.Equal([_first[0].ObjectId, _second[0].ObjectId], _asked.Select(static a => Assert.Single(a.Ids)));
        Assert.True((await page.ByIdAsync("files-next").ConfigureAwait(true)).Has("disabled"));

        Task back = page.RaiseAsync(
            await page.FindAsync(static n => n.Attribute("aria-modal") == "true").ConfigureAwait(true) ?? throw new InvalidOperationException(),
            "onkeydown",
            new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowLeft" });
        this.Time.Advance(FileLibraryScreen.Rest);
        await back.ConfigureAwait(true);

        Assert.Equal(_first[1].ObjectId, _asked[^1].Ids[0]);
    }

    [Fact]
    public async Task TheHoursLimit_IsSaid_AndNothingMoreIsAsked()
    {
        LibraryFileSnapshot file = LibraryData.File();
        _first = [file, LibraryData.File()];
        _links = (ids, _) => Task.FromResult(new LibraryLinksSnapshot(
            OpStatus.Ok, [.. ids.Select(static id => new LibraryLinkSnapshot(id, OpStatus.RateLimited, string.Empty, string.Empty, string.Empty))]));
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));
        _ = this.LibraryScript.Show(_first[1].ObjectId);
        this.Time.Advance(TimeSpan.FromMinutes(1));

        _ = Assert.Single(_asked);
        Assert.Equal("Files_Limit", (await page.ByIdAsync("files-limit").ConfigureAwait(true)).Text);
    }

    [Fact]
    public async Task WithoutAStorageAddress_TheListStays_SaysWhy_AndAsksNoLink()
    {
        LibraryFileSnapshot file = LibraryData.File();
        _first = [file];
        DomRenderer page = await this.OpenAsync([Right], storage: new StorageOptions()).ConfigureAwait(true);
        _ = this.LibraryScript.Show(file.ObjectId);
        this.Time.Advance(TimeSpan.FromSeconds(1));
        await page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal("Files_NotSetUp", (await page.ByIdAsync("files-not-set-up").ConfigureAwait(true)).Text);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-download").ConfigureAwait(true));
        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARefusalDuringUse_TakesTheLibraryOffThePage(bool onAPicture)
    {
        LibraryFileSnapshot file = LibraryData.File(sender: Sender);
        _first = [file];
        _links = (_, _) => Task.FromResult(new LibraryLinksSnapshot(OpStatus.Forbidden, []));
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        if (onAPicture)
        {
            _ = this.LibraryScript.Show(file.ObjectId);
            await page.Dispatcher.InvokeAsync(() => this.Time.Advance(TimeSpan.FromSeconds(1))).ConfigureAwait(true);
        }
        else
        {
            await page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true)).ConfigureAwait(true);
        }

        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Has("data-card"));
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Text.Contains(Sender, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATotal_MayBreakOnlyAfterItsDot_AndIsTheSizeOfTheStoragePagesTotal()
    {
        this.Translated = true;
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);
        _ = await FiguresAsync(page).ConfigureAwait(true);

        DomNode total = await page.ByIdAsync("files-total").ConfigureAwait(true);

        Assert.True(total.HasClass("storage-sentence"));
        Assert.Matches("^4\u00a0\\S+\u00a0· \\S+\u00a0\\S+$", total.Text);
    }

    [Fact]
    public async Task AFailureOfTheFigures_LeavesTheListUsable()
    {
        LibraryFileSnapshot file = LibraryData.File();
        _first = [file];
        DomRenderer page = await this.OpenAsync([Right], figures: new LibraryFiguresSnapshot(OpStatus.Fault, [], [], [], 0)).ConfigureAwait(true);

        _ = await page.ByIdAsync("files-figures-error").ConfigureAwait(true);
        _ = await CardAsync(page, file).ConfigureAwait(true);
    }

    [Fact]
    public async Task WhileTheFiguresAreAskedAgain_TheRetryStays_AndSaysItIsBusy()
    {
        _first = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync([Right], figures: new LibraryFiguresSnapshot(OpStatus.Fault, [], [], [], 0)).ConfigureAwait(true);
        TaskCompletionSource<LibraryFiguresSnapshot> answer = new();
        _ = this.Client.GetFiguresAsync(default).ReturnsForAnyArgs(answer.Task);

        DomNode retry = Assert.Single(await FiguresAsync(page).ConfigureAwait(true), static n => n.HasClass("act-figures-retry"));
        Task press = page.ClickAsync(retry);

        DomNode busy = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-figures-retry"));
        Assert.Equal("true", busy.Attribute("aria-busy"));
        answer.SetResult(LibraryData.Figures());
        await press.ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-figures-error").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("act-sender", 0, "sender", "files-chip-sender")]
    [InlineData("act-sender", 1, "contact", "files-chip-contact")]
    [InlineData("act-sender", 2, "conversation", "files-chip-conversation")]
    [InlineData("act-place", 0, "room", "files-chip-room")]
    [InlineData("act-place", 1, "conversation", "files-chip-conversation")]
    public async Task EachKindOfRow_SetsItsFilter_ByIdOnly_WithAChipThatTakesItAway(string rows, int row, string word, string chip)
    {
        Guid[] senders = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
        Guid[] places = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        _first = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync(
            [Right],
            figures: LibraryData.Figures(
                [
                    new LibrarySenderSnapshot(senders[0], Sender, false, false, false, 1, 1),
                    new LibrarySenderSnapshot(senders[1], "Khách Thử", false, true, false, 1, 1),
                    new LibrarySenderSnapshot(senders[2], string.Empty, false, false, true, 1, 1),
                ],
                [
                    new LibraryPlaceSnapshot(places[0], LibraryPlace.Channel, Room, false, false, false, 1, 1),
                    new LibraryPlaceSnapshot(places[1], LibraryPlace.Customer, "Trò chuyện thử", false, false, false, 1, 1),
                ])).ConfigureAwait(true);
        Guid id = (rows == "act-sender" ? senders : places)[row];

        DomNode pressed = (await FiguresAsync(page).ConfigureAwait(true)).Where(n => n.HasClass(rows)).ElementAt(row);
        await page.ClickAsync(pressed).ConfigureAwait(true);

        Assert.EndsWith("/files?" + word + "=" + id.ToString("D"), this.Navigation.Uri, StringComparison.Ordinal);
        LibraryQuery query = _queries[^1];
        Assert.Equal(
            (Only("sender"), Only("room"), Only("conversation"), Only("contact")),
            (query.SenderMemberId, query.RoomId, query.ConversationId, query.SenderContactId));
        DomNode shown = await page.ByIdAsync(chip).ConfigureAwait(true);
        Assert.StartsWith(pressed.Text, shown.Text, StringComparison.Ordinal);

        await page.ClickAsync(shown).ConfigureAwait(true);

        Assert.EndsWith("/files", this.Navigation.Uri, StringComparison.Ordinal);

        Guid Only(string which) => which == word ? id : Guid.Empty;
    }

    [Theory]
    [InlineData("act-sender", "act-place")]
    [InlineData("act-place", "act-sender")]
    public async Task AMemberAndAChannel_AreChosenTogether_EachWithItsChip(string first, string second)
    {
        Guid member = Guid.CreateVersion7();
        Guid room = Guid.CreateVersion7();
        _first = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync(
            [Right],
            figures: LibraryData.Figures(
                [new LibrarySenderSnapshot(member, Sender, false, false, false, 1, 1)],
                [new LibraryPlaceSnapshot(room, LibraryPlace.Channel, Room, false, false, false, 1, 1)])).ConfigureAwait(true);

        foreach (string rows in new[] { first, second })
        {
            await page.ClickAsync((await FiguresAsync(page).ConfigureAwait(true)).First(n => n.HasClass(rows))).ConfigureAwait(true);
        }

        Assert.EndsWith($"/files?sender={member:D}&room={room:D}", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal((member, room), (_queries[^1].SenderMemberId, _queries[^1].RoomId));
        Assert.StartsWith(Sender, (await page.ByIdAsync("files-chip-sender").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.StartsWith(Room, (await page.ByIdAsync("files-chip-room").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlaceOrSenderTheListCannotBeNarrowedTo_IsNotPressable()
    {
        DomRenderer page = await this.OpenAsync(
            [Right],
            figures: LibraryData.Figures(
                [new LibrarySenderSnapshot(Guid.Empty, string.Empty, false, false, true, 1, 1)],
                [
                    new LibraryPlaceSnapshot(Guid.Empty, LibraryPlace.Channel, string.Empty, true, false, false, 1, 1),
                    new LibraryPlaceSnapshot(Guid.CreateVersion7(), LibraryPlace.Profile, "Khác", false, false, false, 1, 1),
                    new LibraryPlaceSnapshot(Guid.Empty, LibraryPlace.Direct, string.Empty, false, false, false, 1, 1),
                ])).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await FiguresAsync(page).ConfigureAwait(true);
        Assert.DoesNotContain(nodes, static n => n.HasClass("act-sender") || n.HasClass("act-place"));
        string top = nodes.First(static n => n.Attribute("id") == "files-top").Text;
        Assert.Contains("Files_Sender_InGroup", top, StringComparison.Ordinal);
        Assert.Contains("Files_Where_Private", top, StringComparison.Ordinal);
        Assert.Contains("Files_Where_Direct", top, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamesWithMarkupAndDirectionCharacters_AreTextAndNothingElse()
    {
        const string Markup = "<img src=x onerror=alert(1)>.png";
        const string Reversed = "anh\u202Egpj.exe";
        LibraryFileSnapshot one = LibraryData.File(name: Markup, sender: Markup);
        LibraryFileSnapshot two = LibraryData.File(name: Reversed, sender: Reversed);
        _first = [one, two];
        DomRenderer page = await this.OpenAsync([Right]).ConfigureAwait(true);

        foreach ((LibraryFileSnapshot file, string name) in new[] { (one, Markup), (two, Reversed) })
        {
            await page.ClickAsync(await CardAsync(page, file).ConfigureAwait(true)).ConfigureAwait(true);
            DomNode title = await page.ByIdAsync("files-detail-title").ConfigureAwait(true);
            Assert.Equal(name, title.Text);
            Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Tag == "img");
            await page.ClickAsync(await page.ByIdAsync("files-close").ConfigureAwait(true)).ConfigureAwait(true);
        }
    }

    private static async Task<DomNode> CardAsync(DomRenderer page, LibraryFileSnapshot file)
        => await page.ByIdAsync("file-" + file.ObjectId.ToString("D")).ConfigureAwait(true);

    // The figures are in a panel, which a pressed row closes again.
    private static async Task<IReadOnlyList<DomNode>> FiguresAsync(DomRenderer page)
    {
        if (await page.FindAsync(static n => n.Attribute("id") == "files-figures").ConfigureAwait(true) is null)
        {
            await page.ClickAsync(await page.ByIdAsync("files-figures-open").ConfigureAwait(true)).ConfigureAwait(true);
        }

        return await page.NodesAsync().ConfigureAwait(true);
    }

    private static async Task FilterAsync(DomRenderer page, LibraryFileKind kind)
        => await page.RaiseAsync(
            await page.ByIdAsync("files-kind").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = kind.ToString() }).ConfigureAwait(true);

    private async Task LeaveAsync(DomRenderer page)
    {
        Files shown = await page.ComponentAsync<Files>().ConfigureAwait(true) ?? throw new InvalidOperationException();
        await page.Dispatcher.InvokeAsync(((IDisposable)shown).Dispose).ConfigureAwait(true);
    }

    private async Task<DomRenderer> OpenAsync(string[] permissions, StorageOptions? storage = null, LibraryFiguresSnapshot? figures = null)
    {
        this.Storage = storage ?? new StorageOptions { Origin = LibraryData.Store };
        await this.SignInAsync(permissions, "files").ConfigureAwait(true);
        _ = this.Client.ListAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            LibraryQuery query = call.ArgAt<LibraryQuery>(0);
            _queries.Add(query);
            return _list?.Invoke(query) ?? Task.FromResult(query.After is null
                ? LibraryData.Page(_second.Length > 0, _first)
                : LibraryData.Page(false, _second));
        });
        _ = this.Client.GetFiguresAsync(default).ReturnsForAnyArgs(Task.FromResult(figures ?? LibraryData.Figures()));
        _ = this.Client.GetLinksAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            IReadOnlyList<Guid> ids = call.ArgAt<IReadOnlyList<Guid>>(0);
            LibraryLinkIntent intent = call.ArgAt<LibraryLinkIntent>(1);
            _asked.Add((ids, intent));
            return _links?.Invoke(ids, intent) ?? Task.FromResult(LibraryData.Links(ids, intent));
        });
        return await this.RenderAsync<Files>().ConfigureAwait(true);
    }
}
