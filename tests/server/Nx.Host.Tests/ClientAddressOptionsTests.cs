// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Hosting;
using Nalix.Network.Options;
using Nx.Host.Configuration;
using NSubstitute;
using Xunit;

namespace Nx.Host.Tests;

public sealed class ClientAddressOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-client-ip-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Parse_Unset_IsDisabledWithCfConnectingIpHeader()
    {
        ClientAddressOptions options = ClientAddressOptions.Parse(null, null);

        Assert.False(options.Enabled);
        Assert.Empty(options.TrustedProxies);
        Assert.Equal(ForwardedClientIpHeader.CfConnectingIp, options.Header);
    }

    [Fact]
    public void Parse_ListWithCidrAndBareIp_NormalizesToCanonicalNetworks()
    {
        ClientAddressOptions options = ClientAddressOptions.Parse("172.30.77.2/32, 10.0.0.5", null);

        Assert.True(options.Enabled);
        Assert.Equal(2, options.TrustedProxies.Count);
        Assert.Equal(IPAddress.Parse("172.30.77.2"), options.TrustedProxies[0].BaseAddress);
        Assert.Equal(32, options.TrustedProxies[0].PrefixLength);
        Assert.Equal(IPAddress.Parse("10.0.0.5"), options.TrustedProxies[1].BaseAddress);
        Assert.Equal(32, options.TrustedProxies[1].PrefixLength);
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [InlineData("0.0.0.0/1")]
    [InlineData("0.0.0.0/4")]
    [InlineData("::/1")]
    [InlineData("2000::/15")]
    public void Parse_ZeroPrefix_Throws(string entry)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => ClientAddressOptions.Parse(entry, null));

        Assert.Contains("NX_TRUSTED_PROXIES", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(entry, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_InvalidEntry_ThrowsNamingVariableAndIndexOnly()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => ClientAddressOptions.Parse("10.0.0.1, not-an-ip", null));

        Assert.Contains("NX_TRUSTED_PROXIES", ex.Message, StringComparison.Ordinal);
        Assert.Contains("2", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not-an-ip", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_MoreThan64Entries_Throws()
    {
        string[] entries = new string[65];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = "10.0.0." + (i + 1);
        }

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => ClientAddressOptions.Parse(string.Join(',', entries), null));
        Assert.Contains("NX_TRUSTED_PROXIES", ex.Message, StringComparison.Ordinal);

        Assert.Equal(64, ClientAddressOptions.Parse(string.Join(',', entries[..64]), null).TrustedProxies.Count);
    }

    [Fact]
    public void Parse_Header_IsCaseInsensitiveAndRejectsUnknownAndNumericValues()
    {
        Assert.Equal(ForwardedClientIpHeader.XForwardedFor, ClientAddressOptions.Parse(null, "xforwardedfor").Header);
        Assert.Equal(ForwardedClientIpHeader.Auto, ClientAddressOptions.Parse(null, "Auto").Header);

        foreach (string bad in new[] { "bogus", "1" })
        {
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => ClientAddressOptions.Parse(null, bad));
            Assert.Contains("NX_CLIENT_IP_HEADER", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(bad, ex.Message.Replace("NX_CLIENT_IP_HEADER", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WriteTrustedProxiesFile_WritesOneCanonicalNetworkPerLine()
    {
        ClientAddressOptions.Parse("172.30.77.2/32, 10.0.0.0/8", null).WriteTrustedProxiesFile(_dir);

        string[] lines = File.ReadAllLines(Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName));
        Assert.Equal(["172.30.77.2/32", "10.0.0.0/8"], lines);
        _ = Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void WriteTrustedProxiesFile_EmptyList_TruncatesPreviousContent()
    {
        _ = Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName);
        File.WriteAllText(path, "203.0.113.0/24\n");

        ClientAddressOptions.Parse(null, null).WriteTrustedProxiesFile(_dir);

        Assert.True(File.Exists(path));
        Assert.Equal(string.Empty, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("172.30.77.2/32, 10.0.0.0/8")]
    public void WriteTrustedProxiesFile_UnchangedList_LeavesTheFileUntouched(string? proxies)
    {
        ClientAddressOptions options = ClientAddressOptions.Parse(proxies, null);
        options.WriteTrustedProxiesFile(_dir);
        string path = Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName);
        DateTime old = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);

        options.WriteTrustedProxiesFile(_dir);

        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
        _ = Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void WriteTrustedProxiesFile_ChangedList_ReplacesContent()
    {
        ClientAddressOptions.Parse("203.0.113.1", null).WriteTrustedProxiesFile(_dir);
        string path = Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName);

        // Same length as the first list, so only the bytes differ.
        ClientAddressOptions.Parse("203.0.113.2", null).WriteTrustedProxiesFile(_dir);

        Assert.Equal("203.0.113.2/32\n", File.ReadAllText(path));
        _ = Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void WriteTrustedProxiesFile_FailedReplacement_ThrowsAndLeavesNoTemporaryFile()
    {
        // A directory at the target path cannot be read and cannot be replaced by a file.
        string path = Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName);
        _ = Directory.CreateDirectory(path);
        ClientAddressOptions options = ClientAddressOptions.Parse("203.0.113.1", null);

        Exception? error = Record.Exception(() => options.WriteTrustedProxiesFile(_dir));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name ?? "no exception");
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task WriteTrustedProxiesFile_RefusalThatEnds_IsRetriedUntilTheListIsReplaced()
    {
        // A directory at the target path refuses the move on every platform until it is removed.
        string path = Path.Combine(_dir, ClientAddressOptions.TrustedProxiesFileName);
        _ = Directory.CreateDirectory(path);
        ClientAddressOptions options = ClientAddressOptions.Parse("203.0.113.1", null);

        // A thread of its own for the writer, and this one is kept through the pause below: a continuation would queue
        // behind the other tests, and on a busy machine arrive after the writer's last attempt.
        Task write = Task.Factory.StartNew(
            () => options.WriteTrustedProxiesFile(_dir),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        Assert.True(SpinWait.SpinUntil(() => write.IsCompleted || Directory.GetFiles(_dir).Length > 0, TimeSpan.FromSeconds(10)));

        EndTheRefusalAfterAPause(path, write);
        await write.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal("203.0.113.1/32\n", await File.ReadAllTextAsync(path).ConfigureAwait(true));
        _ = Assert.Single(Directory.GetFiles(_dir));
    }

    // Blocks on purpose. Nothing observable marks a refused move, so the first attempts are given time to happen.
    private static void EndTheRefusalAfterAPause(string path, Task write)
    {
        Thread.Sleep(250);
        Assert.False(write.IsCompleted);
        Directory.Delete(path);
    }

    [Theory]
    [InlineData("172.30.77.2/32")]
    [InlineData("10.0.0.0/8")]
    [InlineData("2001:db8::/16")]
    public void Parse_BroadEnoughLimit_IsAccepted(string entry) => Assert.True(ClientAddressOptions.Parse(entry, null).Enabled);

    private static (TrustedProxyOptions Proxy, ForwardedHeadersOptions Forwarded) ApplyTo(ClientAddressOptions options)
    {
        TrustedProxyOptions proxy = new();
        ForwardedHeadersOptions forwarded = new() { Enabled = true }; // pre-set to prove a disabled host resets it
        INetworkApplicationBuilder builder = Substitute.For<INetworkApplicationBuilder>();
        _ = builder.Configure(Arg.Do<Action<TrustedProxyOptions>>(a => a(proxy)));
        _ = builder.Configure(Arg.Do<Action<ForwardedHeadersOptions>>(a => a(forwarded)));

        _ = options.Apply(builder);
        return (proxy, forwarded);
    }

    [Fact]
    public void Apply_Disabled_DoesNotEnableForwardedHeaders()
    {
        (TrustedProxyOptions proxy, ForwardedHeadersOptions forwarded) = ApplyTo(ClientAddressOptions.Parse(null, "XRealIp"));

        Assert.False(forwarded.Enabled);
        Assert.Equal(ClientAddressOptions.TrustedProxiesFileName, proxy.StoreFileName);
    }

    [Fact]
    public void Apply_Enabled_SetsRequireTrustedProxyAndHeader()
    {
        (TrustedProxyOptions proxy, ForwardedHeadersOptions forwarded) = ApplyTo(ClientAddressOptions.Parse("172.30.77.2/32", "XForwardedFor"));

        Assert.True(forwarded.Enabled);
        Assert.True(forwarded.RequireTrustedProxy);
        Assert.Equal(ForwardedClientIpHeader.XForwardedFor, forwarded.ClientIpHeader);
        Assert.Equal("nx_trusted_proxies.txt", proxy.StoreFileName);
    }
}
