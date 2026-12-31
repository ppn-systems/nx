// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nx.Web.Layout;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm;

/// <summary>Who enters the CRM, and that nothing of a customer leaves the memory of the page.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed partial class CrmAccessTests : CrmHarness
{
    [Fact]
    public void TheRightToReadConversations_OpensThePortalOnTheCrm()
    {
        PermissionSet reader = new([AdminPermissions.ConversationRead]);

        Assert.True(reader.HasAdminAccess());
        Assert.Equal("customers", NavItem.For(reader.Has)[0].Href);
        Assert.Equal(["customers", "tasks"], NavArea.For(reader.Has).Single(static a => a.Key == "crm").Pages.Select(static p => p.Href));
    }

    [Fact]
    public void TheCrm_HoldsCustomersTasksFiguresAndSteps_InThatOrder()
    {
        NavArea[] areas = NavArea.For(new PermissionSet(["*"]).Has);

        Assert.Equal(["customers", "tasks", "statistics", "deal-stages"], areas.Single(static a => a.Key == "crm").Pages.Select(static p => p.Href));
        Assert.Contains("tags", areas.Single(static a => a.Key == "channels").Pages.Select(static p => p.Href));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("tasks")]
    [InlineData("customers/0198a6b0-0000-7000-8000-000000000001")]
    public async Task Shell_LeadsAMemberWhoCannotReadConversationsAway(string address)
    {
        await this.SignInAsync([AdminPermissions.MemberRead], address).ConfigureAwait(true);

        await this.ShowShellAsync().ConfigureAwait(true);

        Assert.NotEmpty(this.Navigation.Visited);
    }

    [Fact]
    public void ReadingConversationsAlone_GivesTheCrmAndNothingElse()
        => Assert.Equal(["customers", "tasks", "sessions"], NavItem.For(new PermissionSet([AdminPermissions.ConversationRead]).Has).Select(static i => i.Href));

    [Theory]
    [InlineData("availability")]
    [InlineData("tags")]
    [InlineData("quick-replies")]
    public async Task Shell_LeadsAMemberWhoOnlyReadsConversations_AwayFromTheChannelPages(string address)
    {
        await this.SignInAsync(Reader, address).ConfigureAwait(true);

        await this.ShowShellAsync().ConfigureAwait(true);

        Assert.NotEmpty(this.Navigation.Visited);
    }

    [Theory]
    [InlineData("availability")]
    [InlineData("tags")]
    [InlineData("quick-replies")]
    public async Task Shell_KeepsTheChannelPages_ForAMemberWithAnotherWayIn(string address)
    {
        await this.SignInAsync([AdminPermissions.ConversationRead, AdminPermissions.MemberRead], address).ConfigureAwait(true);

        await this.ShowShellAsync().ConfigureAwait(true);

        Assert.Empty(this.Navigation.Visited);
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("tasks")]
    public async Task Shell_LetsAReaderStay(string address)
    {
        await this.SignInAsync(Reader, address).ConfigureAwait(true);

        await this.ShowShellAsync().ConfigureAwait(true);

        Assert.Empty(this.Navigation.Visited);
    }

    [Fact]
    public async Task NothingOfACustomer_GoesToTheBrowser_TheAddress_OrTheLog()
    {
        await this.SignInAsync(Lead, arrange: static data => _ = data.AddSupport()).ConfigureAwait(true);
        DomRenderer board = await this.RenderAsync<Customers>().ConfigureAwait(true);

        // The list behind the board, as its links open it.
        ((CrmViewState)this.Provider.GetService(typeof(CrmViewState))!).ShowsList = true;
        await board.Dispatcher.InvokeAsync(() => this.Navigation.Go("customers")).ConfigureAwait(true);
        await board.RaiseAsync(
            await board.ByIdAsync("crm-pipeline").ConfigureAwait(true), "onchange",
            new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = this.Data.StepsOf.Keys.Last().ToString() }).ConfigureAwait(true);
        await board.ClickAsync(await board.ByIdAsync("crm-filter-Today").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.RenderAsync<Tasks>().ConfigureAwait(true);
        DomRenderer record = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
        await record.ClickAsync(await record.ByIdAsync("record-show-phone").ConfigureAwait(true)).ConfigureAwait(true);

        string[] secrets = ["Khách", CrmData.Phone, "gọi lại buổi sáng", "Cần khóa học", "Chăm sóc lại", "Bán hàng", "Đồng Nghiệp"];
        string sent = string.Join('\n', this.Js.Calls.Select(static c => c.Identifier + " " + c.Arguments))
            + string.Join('\n', this.Navigation.Visited)
            + this.Navigation.Uri;
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, sent, StringComparison.Ordinal));
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, JsonSerializer.Serialize(this.VaultEntries()), StringComparison.Ordinal));
    }

    /// <summary>
    /// The stores of a browser are reached through script only, so the CRM is held to reach none of them: no script
    /// call, no console, no page title.
    /// </summary>
    [Fact]
    public void TheCrmSources_ReachNoStore_NoTitle_AndNoConsole()
    {
        string[] sources = [.. PortalAssets.WasmSourceFiles().Where(static f => CrmFile().IsMatch(Path.GetFileName(f)))];
        Assert.True(sources.Length >= 10, "Found " + sources.Length);

        Assert.All(sources, static file => Assert.DoesNotMatch(Store(), File.ReadAllText(file)));
    }

    [Theory]
    [InlineData("0912345123", "09•• ••• 123")]
    [InlineData("123456", "••• •••")]
    [InlineData("", "")]
    public void APhoneNumber_IsMasked(string phone, string shown) => Assert.Equal(shown, CrmText.MaskPhone(phone));

    [Fact]
    public void EveryScript_IsLoadedByThePage()
    {
        string page = PortalAssets.ReadWwwroot("index.html");

        Assert.All(
            PortalAssets.WwwrootFiles("*.js").Where(static f => Path.GetFileName(Path.GetDirectoryName(f)) == "js"),
            file => Assert.Contains($"<script src=\"js/{Path.GetFileName(file)}\"></script>", page, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("await Js.InvokeVoidAsync(\"nxSession.set\", row.DisplayName);")]
    [InlineData("<PageTitle>@_screen.Name</PageTitle>")]
    [InlineData("Console.WriteLine(row.Phone);")]
    [InlineData("localStorage.setItem(\"last\", name)")]
    public void TheStoreScan_FindsAViolation(string source) => Assert.Matches(Store(), source);

    private List<VaultEntry?> VaultEntries()
    {
        InMemoryVault vault = this.Vault;
        return [vault.Local, vault.SessionStore];
    }

    private async Task ShowShellAsync()
    {
        HtmlRenderer renderer = new(this.Provider, this.Provider.GetRequiredService<ILoggerFactory>());
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(false);
        _ = await renderer.Dispatcher.InvokeAsync(renderer.RenderComponentAsync<MainLayout>).ConfigureAwait(false);
    }

    [GeneratedRegex("^(Crm|Customer|Tasks)")]
    private static partial Regex CrmFile();

    [GeneratedRegex("IJSRuntime|InvokeVoidAsync|localStorage|sessionStorage|indexedDB|caches\\.|Console\\.|ILogger|PageTitle|HeadContent|document\\.title")]
    private static partial Regex Store();
}
