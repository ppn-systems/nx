// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The QR image is a credential-in-waiting and the portal is administration only.</summary>
public sealed class ChannelsPrivacyTests
{
    private static readonly string[] s_sinks = ["localStorage", "sessionStorage", "IJSRuntime", "Console.Write", "ILogger"];

    [Fact]
    public void PortalSources_NeverStoreOrLogQr()
    {
        foreach (string file in PortalAssets.WwwrootFiles("*.js"))
        {
            string text = File.ReadAllText(file);
            Assert.False(text.Contains("qr", StringComparison.OrdinalIgnoreCase), file + " mentions a QR");
        }

        foreach (string file in PortalAssets.WasmSourceFiles())
        {
            string text = File.ReadAllText(file);
            bool touchesQr = text.Contains("QrDataUri", StringComparison.Ordinal) || text.Contains("QrImagePngBase64", StringComparison.Ordinal);
            if (!touchesQr)
            {
                continue;
            }

            string? sink = s_sinks.FirstOrDefault(s => text.Contains(s, StringComparison.Ordinal));
            Assert.True(sink is null, $"{file} handles the QR and uses {sink}");
        }
    }

    [Fact]
    public void ChannelsPage_Dispose_ClosesTheQrLogin()
    {
        string text = PortalAssets.ReadSource("Pages/Channels.razor");
        int dispose = text.IndexOf("public void Dispose()", StringComparison.Ordinal);

        Assert.True(dispose >= 0);
        Assert.Contains("Screen.QrLogin.CloseAsync()", text[dispose..], StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelPages_ContainNoConversationApi()
    {
        string[] forbidden = ["SyncConversation", "SendChannelMessage", "SubscribeChannelMessages", "ChannelMessageSnapshot"];
        foreach (string file in PortalAssets.WasmSourceFiles())
        {
            string text = File.ReadAllText(file);
            string? hit = forbidden.FirstOrDefault(f => text.Contains(f, StringComparison.Ordinal));
            Assert.True(hit is null, $"{file} uses {hit}");
        }
    }
}
