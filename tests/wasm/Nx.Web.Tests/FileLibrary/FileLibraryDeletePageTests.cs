// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.Pages.Organization;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>What the page of the file library offers for deleting, and what it says.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class FileLibraryDeletePageTests : CrmHarness
{
    private const string Read = AdminPermissions.FileLibraryRead;
    private const string Delete = AdminPermissions.FileLibraryDelete;
    private const string Name = "bang-luong-thang-ba.png";
    private const string Sender = "Lê Thử Nghiệm";
    private const string Room = "Phòng họp thử";

    private readonly List<(Guid[] Ids, bool WithCopies)> _sent = [];
    private LibraryFileSnapshot[] _files = [];
    private Func<Guid[], Task<LibraryDeletionSnapshot>> _answer = static ids => Task.FromResult(new LibraryDeletionSnapshot(
        OpStatus.Ok, [.. ids.Select(static id => new LibraryDeletionItemSnapshot(id, OpStatus.Ok))], 0, 1_500_000, false));

    private IFileLibrarySocketClient Client => this.Session.Library;

    [Fact]
    public async Task WithTheReadingRightOnly_ThereIsNoBoxNoButtonAndNoWordOfDeleting()
    {
        _files = [LibraryData.File(), LibraryData.File(LibraryPlace.Customer)];
        DomRenderer page = await this.OpenAsync([Read]).ConfigureAwait(true);

        await AssertNothingAboutDeletingAsync(page).ConfigureAwait(true);
        await page.ClickAsync(await CardAsync(page, _files[0]).ConfigureAwait(true)).ConfigureAwait(true);
        await AssertNothingAboutDeletingAsync(page).ConfigureAwait(true);
        Task step = page.ClickAsync(await page.ByIdAsync("files-next").ConfigureAwait(true));
        this.Time.Advance(TimeSpan.FromSeconds(1));
        await step.ConfigureAwait(true);
        await AssertNothingAboutDeletingAsync(page).ConfigureAwait(true);
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData(LibraryPlace.Customer, "Files_NoDelete_Customer")]
    [InlineData(LibraryPlace.Profile, "Files_NoDelete_Profile")]
    [InlineData(LibraryPlace.StaffRecord, "Files_NoDelete_Elsewhere")]
    [InlineData(LibraryPlace.DataExport, "Files_NoDelete_Elsewhere")]
    [InlineData(LibraryPlace.Unused, "Files_NoDelete_Unused")]
    public async Task ACardOfAnotherPlace_HasNoBox_AndItsDetailSaysWhy(LibraryPlace place, string sentence)
    {
        _files = [LibraryData.File(place, LibraryFileKind.Document, inMessage: false)];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);

        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Has("data-tick") || n.Attribute("id") == "files-choose-all");
        await page.ClickAsync(await CardAsync(page, _files[0]).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(sentence, (await page.ByIdAsync("files-not-deleted-here").ConfigureAwait(true)).Text);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-delete").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheBox_StandsBesideTheCard_IsNamedByKindSizeAndTime_AndTheBarAddsUp()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            _files = [LibraryData.File(size: 1024, name: Name, sender: Sender), LibraryData.File(size: 2048)];
            DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);

            DomNode box = await BoxAsync(page, _files[0]).ConfigureAwait(true);
            Assert.Equal(("button", "checkbox", "false"), (box.Tag, box.Attribute("role"), box.Attribute("aria-checked")));
            string label = box.Attribute("aria-label")!;
            Assert.Contains("Ảnh", label, StringComparison.Ordinal);
            Assert.Contains("1", label, StringComparison.Ordinal);
            Assert.Contains("2026", label, StringComparison.Ordinal);
            Assert.DoesNotContain(Name, label, StringComparison.Ordinal);
            Assert.DoesNotContain(Sender, label, StringComparison.Ordinal);
            Assert.DoesNotContain((await CardAsync(page, _files[0]).ConfigureAwait(true)).All(), static n => n.Has("data-tick"));
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-bar").ConfigureAwait(true));

            await page.ClickAsync(box).ConfigureAwait(true);
            await page.RaiseAsync(await BoxAsync(page, _files[1]).ConfigureAwait(true), "onclick", new MouseEventArgs { ShiftKey = true }).ConfigureAwait(true);

            Assert.Equal("true", (await BoxAsync(page, _files[0]).ConfigureAwait(true)).Attribute("aria-checked"));
            Assert.Equal("Đã chọn 2 tệp · 3 KB", (await page.ByIdAsync("files-bar-count").ConfigureAwait(true)).Text);
            await page.ClickAsync(await page.ByIdAsync("files-bar-clear").ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-bar").ConfigureAwait(true));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task TheBar_SaysWhenNoMoreCanBeChosen()
    {
        _files = [.. Enumerable.Range(0, 201).Select(static _ => LibraryData.File())];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("files-choose-all").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await page.ByIdAsync("files-bar-full").ConfigureAwait(true);
        Assert.Equal("false", (await BoxAsync(page, _files[200]).ConfigureAwait(true)).Attribute("aria-checked"));
    }

    [Fact]
    public async Task TheQuestion_GivesTheNumbers_NamesNothing_AndStartsOnCancel()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            _files =
            [
                LibraryData.File(size: 1024, name: Name, sender: Sender, placeName: Room),
                LibraryData.File(isPrivate: true, mayOpen: false, size: 1024),
                LibraryData.File(LibraryPlace.Direct, mayOpen: false, size: 2048),
            ];
            DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
            await page.ClickAsync(await page.ByIdAsync("files-choose-all").ConfigureAwait(true)).ConfigureAwait(true);
            await page.ClickAsync(await page.ByIdAsync("files-bar-delete").ConfigureAwait(true)).ConfigureAwait(true);

            Assert.Equal("3 tệp · 4 KB", (await page.ByIdAsync("files-delete-count").ConfigureAwait(true)).Text);
            Assert.Contains("2 tệp từ kênh riêng và tin nhắn 1-1", (await page.ByIdAsync("files-delete-private").ConfigureAwait(true)).Text, StringComparison.Ordinal);
            Assert.Equal("Không thể hoàn tác.", (await page.ByIdAsync("files-delete-undo").ConfigureAwait(true)).Text);
            Assert.False((await page.ByIdAsync("files-delete-copies").ConfigureAwait(true)).Has("checked"));
            DomNode dialog = await page.ByIdAsync("files-delete-dialog").ConfigureAwait(true);
            foreach (string name in new[] { Name, Sender, Room })
            {
                Assert.DoesNotContain(name, dialog.Text, StringComparison.Ordinal);
            }

            // dialog.js puts the focus of a confirmation on the control marked as cancel.
            Assert.True(dialog.HasClass("dialog--confirm"));
            Assert.Equal("files-delete-cancel", Assert.Single(dialog.All(), static n => n.Has("data-dialog-cancel")).Attribute("id"));
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-delete-number").ConfigureAwait(true));

            await page.ClickAsync(await page.ByIdAsync("files-delete-cancel").ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-delete-dialog").ConfigureAwait(true));
            Assert.Empty(_sent);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheQuestion_SaysThatThePlatformKeepsItsCopy_OnlyWhenAFileOfACustomerIsChosen(bool withCustomer)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            _files = withCustomer
                ? [LibraryData.File(), LibraryData.File(LibraryPlace.Customer)]
                : [LibraryData.File(), LibraryData.File(LibraryPlace.Direct, mayOpen: false)];
            DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
            await AskAboutAllAsync(page).ConfigureAwait(true);

            DomNode? said = await page.FindAsync(static n => n.Attribute("id") == "files-delete-platform").ConfigureAwait(true);

            Assert.Equal(withCustomer ? "Zalo hoặc Facebook vẫn giữ bản của họ." : null, said?.Text);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task AFileOfACustomerConversation_IsTickedAndDeleted_AsOneOfARoom()
    {
        _files = [LibraryData.File(LibraryPlace.Customer)];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
        _ = await BoxAsync(page, _files[0]).ConfigureAwait(true);

        await page.ClickAsync(await CardAsync(page, _files[0]).ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-not-deleted-here").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("files-delete").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await page.ByIdAsync("files-delete-platform").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal([_files[0].ObjectId], Assert.Single(_sent).Ids);
    }

    [Fact]
    public async Task TwentyFiles_NeedTheNumberTyped_AndTheTickSendsTheCopiesToo()
    {
        _files = [.. Enumerable.Range(0, 20).Select(static _ => LibraryData.File())];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
        await AskAboutAllAsync(page).ConfigureAwait(true);
        Assert.True((await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).Has("disabled"));

        await page.RaiseAsync(await page.ByIdAsync("files-delete-copies").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("files-delete-number").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "20" }).ConfigureAwait(true);
        Assert.False((await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).Has("disabled"));
        await page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        (Guid[] ids, bool copies) = Assert.Single(_sent);
        Assert.Equal((20, true), (ids.Length, copies));
    }

    [Fact]
    public async Task WhileItRuns_NothingCancels_AndTheResultSaysWhatHappened()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            TaskCompletionSource<LibraryDeletionSnapshot> held = new();
            _answer = _ => held.Task;
            _files = [.. Enumerable.Range(0, 5).Select(static _ => LibraryData.File())];
            DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
            await AskAboutAllAsync(page).ConfigureAwait(true);
            Task running = page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true));

            DomNode dialog = await page.ByIdAsync("files-delete-dialog").ConfigureAwait(true);
            Assert.Contains(dialog.All(), static n => n.Attribute("aria-busy") == "true");
            Assert.DoesNotContain(dialog.All(), static n => n.Has("data-dialog-cancel"));
            _ = await page.ByIdAsync("files-stop").ConfigureAwait(true);

            OpStatus[] statuses = [OpStatus.Ok, OpStatus.Ok, OpStatus.Forbidden, OpStatus.Conflict, OpStatus.NotFound];
            await page.Dispatcher.InvokeAsync(() => held.SetResult(new LibraryDeletionSnapshot(
                OpStatus.Ok, [.. _sent[0].Ids.Select((id, i) => new LibraryDeletionItemSnapshot(id, statuses[i]))], 3, 1_500_000, true))).ConfigureAwait(true);
            await running.ConfigureAwait(true);

            Assert.Equal("Đã xóa 2 tệp.", (await page.ByIdAsync("files-result-deleted").ConfigureAwait(true)).Text);
            string freed = (await page.ByIdAsync("files-result-freed").ConfigureAwait(true)).Text;
            Assert.StartsWith("Khoảng ", freed, StringComparison.Ordinal);
            Assert.Contains("sẽ được giải phóng", freed, StringComparison.Ordinal);
            Assert.Contains("một giờ", freed, StringComparison.Ordinal);
            Assert.Contains("3 bản", (await page.ByIdAsync("files-result-copies").ConfigureAwait(true)).Text, StringComparison.Ordinal);
            _ = await page.ByIdAsync("files-result-elsewhere").ConfigureAwait(true);
            foreach (string id in new[] { "files-result-refused", "files-result-held", "files-result-gone" })
            {
                Assert.Contains("1 tệp", (await page.ByIdAsync(id).ConfigureAwait(true)).Text, StringComparison.Ordinal);
            }

            Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "files-result-unreached" or "files-result-end").ConfigureAwait(true));
            Assert.Equal(2, (await page.NodesAsync().ConfigureAwait(true)).Count(static n => n.Has("data-card")));
            await page.ClickAsync(await page.ByIdAsync("files-result-close").ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Equal("Đã chọn 1 tệp · 1,000 B", (await page.ByIdAsync("files-bar-count").ConfigureAwait(true)).Text);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task NoNameGoesIntoTheAddress_AToast_OrTheBrowser_WhileDeleting()
    {
        _files = [LibraryData.File(name: Name, sender: Sender, placeName: Room)];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
        await AskAboutAllAsync(page).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        string outside = string.Join(
            '\n',
            this.Navigation.Visited.Append(this.Navigation.Uri).Concat(this.Js.Calls.Select(static c => c.Arguments)).Concat(this.Toasts));
        foreach (string name in new[] { Name, Sender, Room })
        {
            Assert.DoesNotContain(name, outside, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheOpenFile_IsDeletedThroughTheSameQuestion_AndTheNextIsShown()
    {
        _files = [LibraryData.File(), LibraryData.File()];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
        await page.ClickAsync(await CardAsync(page, _files[0]).ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("files-delete").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await page.ByIdAsync("files-delete-dialog").ConfigureAwait(true);
        Assert.Empty(_sent);

        await page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal([_files[0].ObjectId], Assert.Single(_sent).Ids);
        Assert.Equal(_files[1].ObjectId.ToString("D"), (await page.ByIdAsync("files-picture").ConfigureAwait(true)).Attribute("data-object"));
    }

    [Theory]
    [InlineData("leave")]
    [InlineData("sign-out")]
    [InlineData("right")]
    [InlineData("reading right")]
    public async Task LeavingSigningOutOrLosingARight_InTheMiddle_SendsNoFurtherPacket(string how)
    {
        TaskCompletionSource<LibraryDeletionSnapshot> held = new();
        _answer = _ => held.Task;
        _files = [.. Enumerable.Range(0, 45).Select(static _ => LibraryData.File())];
        DomRenderer page = await this.OpenAsync([Read, Delete, AdminPermissions.MemberRead]).ConfigureAwait(true);
        await AskAboutAllAsync(page).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("files-delete-number").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "45" }).ConfigureAwait(true);
        Task running = page.ClickAsync(await page.ByIdAsync("files-delete-confirm").ConfigureAwait(true));

        if (how == "leave")
        {
            Files shown = await page.ComponentAsync<Files>().ConfigureAwait(true) ?? throw new InvalidOperationException();
            await page.Dispatcher.InvokeAsync(((IDisposable)shown).Dispose).ConfigureAwait(true);
        }
        else if (how == "sign-out")
        {
            await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);
        }
        else
        {
            string[] left = how == "right" ? [Read, AdminPermissions.MemberRead] : [AdminPermissions.MemberRead];
            await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!(left)).ConfigureAwait(true);
        }

        await page.Dispatcher.InvokeAsync(() => held.SetResult(new LibraryDeletionSnapshot(OpStatus.Ok, [], 0, 0, false))).ConfigureAwait(true);
        this.Time.Advance(TimeSpan.FromMinutes(1));
        await running.ConfigureAwait(true);

        _ = Assert.Single(_sent);
        if (how != "leave")
        {
            Assert.DoesNotContain(
                await page.NodesAsync().ConfigureAwait(true),
                static n => n.Has("data-tick") || n.Attribute("id") is "files-delete-dialog" or "files-bar");
        }

        if (how == "right")
        {
            // The right comes back: neither the choice nor the question does.
            await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([Read, Delete, AdminPermissions.MemberRead])).ConfigureAwait(true);
            IReadOnlyList<DomNode> nodes = [.. await page.NodesAsync().ConfigureAwait(true)];
            Assert.Contains(nodes, static n => n.Has("data-tick"));
            Assert.DoesNotContain(nodes, static n => n.Attribute("id") is "files-delete-dialog" or "files-bar");
        }
    }

    [Fact]
    public async Task AnotherFilter_EmptiesTheChoice()
    {
        _files = [LibraryData.File()];
        DomRenderer page = await this.OpenAsync([Read, Delete]).ConfigureAwait(true);
        await page.ClickAsync(await BoxAsync(page, _files[0]).ConfigureAwait(true)).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("files-kind").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = nameof(LibraryFileKind.Picture) }).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "files-bar").ConfigureAwait(true));
        Assert.Equal("false", (await BoxAsync(page, _files[0]).ConfigureAwait(true)).Attribute("aria-checked"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStoragePage_LinksToTheLibraryBySize_OnlyForWhoMayReadIt(bool may)
    {
        await this.SignInAsync(may ? [Read] : [AdminPermissions.MemberRead], "storage").ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<Storage>().ConfigureAwait(true);

        DomNode? link = await page.FindAsync(static n => n.Attribute("id") == "storage-library").ConfigureAwait(true);

        Assert.Equal(may ? "files?sort=biggest" : null, link?.Attribute("href"));
        Assert.Equal(may ? "Storage_Library" : null, link?.Text);
    }

    private static async Task AssertNothingAboutDeletingAsync(DomRenderer page)
        => Assert.DoesNotContain(
            await page.NodesAsync().ConfigureAwait(true),
            static n => n.Has("data-tick")
                || n.Attribute("id") is "files-choose-all" or "files-bar" or "files-delete" or "files-delete-dialog" or "files-not-deleted-here"
                || n.Text.Contains("Files_Delete", StringComparison.Ordinal) || n.Text.Contains("Files_NoDelete", StringComparison.Ordinal));

    private static async Task AskAboutAllAsync(DomRenderer page)
    {
        await page.ClickAsync(await page.ByIdAsync("files-choose-all").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("files-bar-delete").ConfigureAwait(true)).ConfigureAwait(true);
    }

    private static async Task<DomNode> CardAsync(DomRenderer page, LibraryFileSnapshot file)
        => await page.ByIdAsync("file-" + file.ObjectId.ToString("D")).ConfigureAwait(true);

    private static async Task<DomNode> BoxAsync(DomRenderer page, LibraryFileSnapshot file)
        => await page.FindAsync(n => n.Attribute("data-tick") == file.ObjectId.ToString()).ConfigureAwait(true)
            ?? throw new InvalidOperationException("No box");

    private async Task<DomRenderer> OpenAsync(string[] permissions)
    {
        this.Storage = new StorageOptions { Origin = LibraryData.Store };
        await this.SignInAsync(permissions, "files").ConfigureAwait(true);
        _ = this.Client.ListAsync(default!, default).ReturnsForAnyArgs(_ => Task.FromResult(LibraryData.Page(false, _files)));
        _ = this.Client.GetFiguresAsync(default).ReturnsForAnyArgs(Task.FromResult(LibraryData.Figures()));
        _ = this.Client.GetLinksAsync(default!, default, default).ReturnsForAnyArgs(
            call => Task.FromResult(LibraryData.Links(call.ArgAt<IReadOnlyList<Guid>>(0), call.ArgAt<LibraryLinkIntent>(1))));
        _ = this.Client.DeleteAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            Guid[] ids = [.. call.ArgAt<IReadOnlyList<Guid>>(0)];
            _sent.Add((ids, call.ArgAt<bool>(1)));
            return _answer(ids);
        });
        return await this.RenderAsync<Files>().ConfigureAwait(true);
    }
}
