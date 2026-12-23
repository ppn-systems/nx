// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Proxies;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ProxyPasteTests
{
    [Theory]
    [InlineData("proxy.example.com:8080", "proxy.example.com", 8080, null, "", "")]
    [InlineData("  proxy.example.com:8080  ", "proxy.example.com", 8080, null, "", "")]
    [InlineData("proxy.example.com : 8080", "proxy.example.com", 8080, null, "", "")]
    [InlineData("203.0.113.7:3128:lan:secret", "203.0.113.7", 3128, null, "lan", "secret")]
    [InlineData("203.0.113.7:3128:lan:se:cr@et", "203.0.113.7", 3128, null, "lan", "se:cr@et")]
    [InlineData("203.0.113.7:3128:lan:two words", "203.0.113.7", 3128, null, "lan", "two words")]
    [InlineData("lan:secret@203.0.113.7:3128", "203.0.113.7", 3128, null, "lan", "secret")]
    [InlineData("lan:1234@203.0.113.7:3128", "203.0.113.7", 3128, null, "lan", "1234")]
    [InlineData("http://lan:secret@proxy.example.com:8080", "proxy.example.com", 8080, EgressProxyKind.Http, "lan", "secret")]
    [InlineData("HTTP://proxy.example.com:8080/", "proxy.example.com", 8080, EgressProxyKind.Http, "", "")]
    [InlineData("socks5://lan:p@ss:word@proxy.example.com:1080", "proxy.example.com", 1080, EgressProxyKind.Socks5, "lan", "p@ss:word")]
    [InlineData("socks5://lan:p%40ss@proxy.example.com:1080", "proxy.example.com", 1080, EgressProxyKind.Socks5, "lan", "p%40ss")]
    [InlineData("[2001:db8::1]:8080", "2001:db8::1", 8080, null, "", "")]
    [InlineData("[2001:db8::1]:8080:lan:secret", "2001:db8::1", 8080, null, "lan", "secret")]
    [InlineData("http://lan:secret@[2001:db8::1]:8080", "2001:db8::1", 8080, EgressProxyKind.Http, "lan", "secret")]
    public void Parse_AFullLine_FillsTheFields(string line, string host, int port, EgressProxyKind? kind, string user, string password)
        => Assert.Equal(new ProxyPaste(ProxyPasteStatus.Parsed, host, port, kind, user, password), ProxyPaste.Parse(line));

    [Theory]
    [InlineData("[2001:db8::1]", "2001:db8::1", null, "")]
    [InlineData("http://proxy.example.com", "proxy.example.com", EgressProxyKind.Http, "")]
    [InlineData("lan:secret@proxy.example.com", "proxy.example.com", null, "lan")]
    public void Parse_ALineWithoutPort_LeavesThePortEmpty(string line, string host, EgressProxyKind? kind, string user)
    {
        ProxyPaste paste = ProxyPaste.Parse(line);

        Assert.Equal(ProxyPasteStatus.Parsed, paste.Status);
        Assert.Equal(host, paste.Host);
        Assert.Null(paste.Port);
        Assert.Equal(kind, paste.Kind);
        Assert.Equal(user, paste.UserName);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(" proxy.example.com ", "proxy.example.com")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public void Parse_AHostAlone_IsNotTakenApart(string line, string host)
        => Assert.Equal(new ProxyPaste(ProxyPasteStatus.Plain, host), ProxyPaste.Parse(line));

    [Theory]
    [InlineData("proxy.example.com:")]
    [InlineData("proxy.example.com:abc")]
    [InlineData("proxy.example.com:0")]
    [InlineData("proxy.example.com:65536")]
    [InlineData("proxy.example.com:8080:lan")]
    [InlineData("proxy.example.com:8080::secret")]
    [InlineData("proxy.example.com:8080:lan:")]
    [InlineData("proxy example com:8080")]
    [InlineData("proxy example")]
    [InlineData("[2001:db8::1]8080")]
    [InlineData("[2001:db8::1]:")]
    [InlineData("[proxy.example.com]:8080")]
    [InlineData("[2001:db8::1")]
    [InlineData("secret@proxy.example.com:8080")]
    [InlineData(":secret@proxy.example.com:8080")]
    [InlineData("lan:@proxy.example.com:8080")]
    [InlineData("http://")]
    [InlineData("http://proxy.example.com:8080/path")]
    [InlineData("proxy.example.com/path")]
    public void Parse_AWrongLine_IsInvalid(string line)
        => Assert.Equal(ProxyPasteStatus.Invalid, ProxyPaste.Parse(line).Status);

    [Theory]
    [InlineData("https://proxy.example.com:443")]
    [InlineData("socks4://proxy.example.com:1080")]
    public void Parse_AnotherProtocol_IsNamed(string line)
        => Assert.Equal(ProxyPasteStatus.UnknownProtocol, ProxyPaste.Parse(line).Status);

    [Fact]
    public void ToString_NeverShowsTheCredentials()
        => Assert.DoesNotContain("secret", ProxyPaste.Parse("203.0.113.7:3128:lan:secret").ToString(), System.StringComparison.Ordinal);
}
