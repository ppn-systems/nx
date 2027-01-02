// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

/// <summary>What the dialog says for each reason of a failed sign-in.</summary>
public sealed class QrLoginFailureTests
{
    private readonly Guid _loginId = Guid.CreateVersion7();
    private Action<QrLoginSnapshot>? _emit;
    private int _reloads;

    [Theory]
    [InlineData(QrLoginFailure.None, "Không đăng nhập được. Hãy thử lại.")]
    [InlineData(QrLoginFailure.ProxyUnavailable, "Không đăng nhập được vì proxy không dùng được. Hãy kiểm tra proxy rồi thử lại.")]
    [InlineData(QrLoginFailure.ProviderUnreachable, "Zalo chưa trả lời. Hãy thử lại sau ít phút.")]
    [InlineData(QrLoginFailure.ProviderRefused, "Zalo từ chối lần đăng nhập này. Hãy thử lại sau ít phút.")]
    [InlineData(QrLoginFailure.SessionNotConfirmed, "Đã quét mã nhưng Zalo chưa cho đăng nhập. Hãy tạo mã mới và quét lại.")]
    [InlineData(QrLoginFailure.AccountGone, "Tài khoản này không còn trong danh sách.")]
    [InlineData(QrLoginFailure.Interrupted, "Bộ kết nối Zalo vừa khởi động lại. Hãy thử lại.")]
    [InlineData((QrLoginFailure)99, "Không đăng nhập được. Hãy thử lại.")]
    public async Task EachReason_HasItsText(QrLoginFailure failure, string vietnamese)
    {
        using QrLoginFlow flow = await this.FailAsync(failure);

        Assert.Equal(QrLoginPhase.Failed, flow.Phase);
        Assert.Equal(failure == QrLoginFailure.ProxyUnavailable, flow.FailedOnProxy);
        Assert.Equal(vietnamese, Text(flow, "Resources/Strings.resx"));
    }

    [Theory]
    [InlineData(QrLoginFailure.ProviderUnreachable, "Zalo did not answer. Try again in a few minutes.")]
    [InlineData(QrLoginFailure.ProviderRefused, "Zalo refused this sign-in. Try again in a few minutes.")]
    [InlineData(QrLoginFailure.SessionNotConfirmed, "The code was scanned, but Zalo did not allow the sign-in. Create a new code and scan again.")]
    [InlineData(QrLoginFailure.AccountGone, "This account is no longer in the list.")]
    [InlineData(QrLoginFailure.Interrupted, "The Zalo connector has just restarted. Try again.")]
    public async Task EachReason_HasItsEnglishText(QrLoginFailure failure, string english)
    {
        using QrLoginFlow flow = await this.FailAsync(failure);

        Assert.Equal(english, Text(flow, "Resources/Strings.en.resx"));
    }

    [Fact]
    public async Task AccountThatStartsLater_ClosesAsSuccess_AndTheListIsReadAgain()
    {
        using QrLoginFlow flow = await this.FailAsync(QrLoginFailure.StartingLater);

        Assert.Equal(QrLoginPhase.StartingLater, flow.Phase);
        Assert.Null(flow.ErrorKey);
        Assert.Equal(1, _reloads);
        Assert.Equal("Đã đăng nhập. Tài khoản sẽ kết nối trong ít phút.", Read("Resources/Strings.resx")["Channels_Login_StartingLater"]);
        Assert.Equal("Signed in. The account connects in a few minutes.", Read("Resources/Strings.en.resx")["Channels_Login_StartingLater"]);
    }

    private static string Text(QrLoginFlow flow, string resx)
    {
        Dictionary<string, string> texts = Read(resx);
        return flow.ErrorText(key => texts[key]);
    }

    private static Dictionary<string, string> Read(string relative)
        => XDocument.Parse(PortalAssets.ReadSource(relative)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);

    private async Task<QrLoginFlow> FailAsync(QrLoginFailure failure)
    {
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.SubscribeQrLoginUpdated(Arg.Any<Action<QrLoginSnapshot>>()).Returns(call =>
        {
            _emit = call.Arg<Action<QrLoginSnapshot>>();
            return Substitute.For<IDisposable>();
        });
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, _loginId)));
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true)));
        QrLoginFlow flow = new(() => client, new FakeTimeProvider(), () =>
        {
            _reloads++;
            return Task.CompletedTask;
        });
        flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        flow.Acknowledged = true;

        // The list of proxies has to be read before the start button works.
        await flow.Proxies.LoadAsync().ConfigureAwait(false);
        await flow.StartAsync().ConfigureAwait(false);
        _emit!(new QrLoginSnapshot(_loginId, QrLoginStatus.Failed, string.Empty, 0, string.Empty, failure));
        return flow;
    }
}
