// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Nx.Contracts.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

/// <summary>What an administrator reads when the connector does not answer a QR login.</summary>
public sealed class ConnectorSilentTextTests
{
    [Theory]
    [InlineData("vi-VN", "chưa phản hồi", "chưa được bật", "khởi động lại", "người vận hành máy chủ")]
    [InlineData("en-US", "did not answer", "not be switched on", "restarting", "person who runs the server")]
    public void NoResponse_SaysItMayBeOffOrRestarting_AndWhoCanHelp(string culture, params string[] phrases)
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization(options => options.ResourcesPath = "Resources");
        using ServiceProvider provider = services.BuildServiceProvider();
        IStringLocalizer<Strings> localizer = provider.GetRequiredService<IStringLocalizer<Strings>>();
        string key = ChannelPresentationTable.For(ChannelKind.ZaloPersonal).QrLogin!.NoResponse;

        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        string text;
        try
        {
            text = localizer[key].Value;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        Assert.All(phrases, phrase => Assert.Contains(phrase, text, StringComparison.Ordinal));
        Assert.DoesNotContain("NX_", text, StringComparison.Ordinal);
    }
}
