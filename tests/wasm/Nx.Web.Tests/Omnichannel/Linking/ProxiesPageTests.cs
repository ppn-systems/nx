// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

/// <summary>The proxy form: what is wrong stands under its field, the first wrong field is focused, a refusal says why.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it renders.")]
public sealed class ProxiesPageTests : CrmHarness
{
    private static readonly string[] s_manager = [AdminPermissions.ChannelAccountManage];

    [Theory]
    [InlineData("", "", "", "proxy-host", "Proxy_Error_Host")]
    [InlineData("proxy.example.com", "", "", "proxy-port", "Proxy_Error_Port")]
    [InlineData("proxy.example.com", "8080", "", "proxy-name", "Proxy_Error_Name")]
    public async Task TheFirstWrongFieldOfTheForm_SaysWhyUnderIt_AndTakesTheFocus(string host, string port, string name, string field, string key)
    {
        DomRenderer page = await this.OpenFormAsync(OpStatus.Ok).ConfigureAwait(true);
        await TypeAsync(page, host, port, name).ConfigureAwait(true);
        this.Js.Calls.Clear();

        await SubmitAsync(page).ConfigureAwait(true);

        DomNode input = await page.ByIdAsync(field).ConfigureAwait(true);
        Assert.Equal("true", input.Attribute("aria-invalid"));
        Assert.Contains(field + "-error", input.Attribute("aria-describedby"), StringComparison.Ordinal);
        Assert.Equal(key, (await page.ByIdAsync(field + "-error").ConfigureAwait(true)).Text.Trim());
        _ = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.Attribute("aria-invalid") == "true");
        Assert.Contains(this.Js.Calls, static c => c.Identifier == "nxField.focusInvalid");
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "proxy-error").ConfigureAwait(true));
        _ = await this.Session.ChannelAccounts.DidNotReceive().UpsertEgressProxyAsync(Arg.Any<EgressProxyDraft>(), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Proxy_Error_Limit")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task AProxyTheServerRefuses_SaysWhy_AndTheFormStays(OpStatus refusal, string reason)
    {
        DomRenderer page = await this.OpenFormAsync(refusal).ConfigureAwait(true);
        await TypeAsync(page, "proxy.example.com", "8080", "Văn phòng").ConfigureAwait(true);

        await SubmitAsync(page).ConfigureAwait(true);

        DomNode error = await page.ByIdAsync("proxy-error").ConfigureAwait(true);
        Assert.Contains("Common_SaveFailed", error.Text, StringComparison.Ordinal);
        Assert.Equal("alert", error.Attribute("role"));
        Assert.Equal("proxy.example.com", (await page.ByIdAsync("proxy-host").ConfigureAwait(true)).Attribute("value"));
        // Without resources the sentence is its key alone, so the reason it is filled with is read from the screen.
        Proxies component = await page.ComponentAsync<Proxies>().ConfigureAwait(true) ?? throw new InvalidOperationException("no page");
        EgressProxiesScreen screen = (EgressProxiesScreen)typeof(Proxies).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!;
        Assert.Equal(reason, screen.EditorErrorKey);
    }

    private static async Task TypeAsync(DomRenderer page, string host, string port, string name)
    {
        foreach ((string id, string value) in new[] { ("proxy-host", host), ("proxy-port", port), ("proxy-name", name) })
        {
            await page.RaiseAsync(await page.ByIdAsync(id).ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = value }).ConfigureAwait(true);
        }
    }

    private static async Task SubmitAsync(DomRenderer page)
    {
        DomNode form = await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true) ?? throw new InvalidOperationException("no form");
        await page.RaiseAsync(form, "onsubmit", EventArgs.Empty).ConfigureAwait(true);
    }

    private async Task<DomRenderer> OpenFormAsync(OpStatus answer)
    {
        DomRenderer page = await this.ShowAsync<Proxies>(s_manager, "proxies", data =>
        {
            _ = this.Session.ChannelAccounts.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true)));
            _ = this.Session.ChannelAccounts.UpsertEgressProxyAsync(Arg.Any<EgressProxyDraft>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new UpsertEgressProxyOutcome(answer)));
        }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("proxies-new").ConfigureAwait(true)).ConfigureAwait(true);
        return page;
    }
}
