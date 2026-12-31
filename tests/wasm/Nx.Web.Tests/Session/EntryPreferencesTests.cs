// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Web.Layout;
using Xunit;

namespace Nx.Web.Tests.Session;

/// <summary>Language and theme can be chosen on every screen before sign-in.</summary>
public sealed class EntryPreferencesTests
{
    [Theory]
    [InlineData("vi-VN", "vi", "en")]
    [InlineData("en-US", "en", "vi")]
    public async Task AuthPage_OffersTheThemeAndTheOtherLanguage(string culture, string current, string other)
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            IJSRuntime js = Substitute.For<IJSRuntime>();
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddLocalization();
            _ = services.AddSingleton(new Nx.Web.Services.PortalBrand());
            _ = services.AddSingleton(js);
            ServiceProvider provider = services.BuildServiceProvider();
            await using ConfiguredAsyncDisposable scope = provider.ConfigureAwait(true);
            using DomRenderer page = new(provider, js);
            await page.ShowAsync<AuthPage>().ConfigureAwait(true);

            IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
            Assert.Equal(["true"], nodes.Where(n => n.Attribute("lang") == current).Select(static n => n.Attribute("aria-pressed")));
            DomNode shown = nodes.Single(n => n.Attribute("lang") == current);
            await page.ClickAsync(shown).ConfigureAwait(true);
            Assert.DoesNotContain(Calls(js), static c => c.Name == "nxSession.setLanguage");

            await page.ClickAsync(await page.ByIdAsync("lang-switch").ConfigureAwait(true)).ConfigureAwait(true);

            (string Name, object?[] Arguments)[] calls = Calls(js);
            Assert.Contains(calls, static c => c.Name == "nxTheme.sync");
            Assert.Equal([other], calls.Single(static c => c.Name == "nxSession.setLanguage").Arguments);
            Assert.Equal("location.reload", calls[^1].Name);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private static (string Name, object?[] Arguments)[] Calls(IJSRuntime js)
        => [.. js.ReceivedCalls().Select(static c => c.GetArguments()).Select(static a => ((string)a[0]!, (object?[])a[^1]!))];
}
