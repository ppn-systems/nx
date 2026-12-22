// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed partial class AccessTokenAssetsTests
{
    [GeneratedRegex("<input[^>]*id=\"access-token-value\"[^>]*>")]
    private static partial Regex TokenInput();

    [GeneratedRegex(@"=\s*[^=]*accessToken")]
    private static partial Regex TokenAssignment();

    [GeneratedRegex(@"(?m)^\s*(?:public|private|internal)[^=;(\n]*\b(\w*Token\w*)\b\s*(?:\{|;|=)")]
    private static partial Regex TokenMember();

    [GeneratedRegex(@"\d{16,}")]
    private static partial Regex LongDigits();

    private static readonly string[] s_sinks = ["localStorage", "sessionStorage", "IJSRuntime", "Console.", "ILogger", "Debug.", "Trace."];

    private static string Flow()
    {
        foreach (string file in PortalAssets.WasmSourceFiles())
        {
            if (Path.GetFileName(file) == "AccessTokenConnectFlow.cs")
            {
                return File.ReadAllText(file);
            }
        }

        throw new InvalidOperationException("flow source not found");
    }

    [Fact]
    public void Dialog_TokenInput_IsPasswordWithoutBindOrAutocomplete()
    {
        string text = PortalAssets.ReadSource("Components/AccessTokenDialog.razor");
        Match input = TokenInput().Match(text);

        Assert.True(input.Success);
        Assert.Contains("type=\"password\"", input.Value, StringComparison.Ordinal);
        Assert.Contains("autocomplete=\"off\"", input.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("type=\"text\"", input.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("@bind", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<form", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Dialog_And_Flow_HaveNoStorageLoggingOrInteropSinks()
    {
        string dialog = PortalAssets.ReadSource("Components/AccessTokenDialog.razor");
        string flow = Flow();
        foreach (string sink in s_sinks)
        {
            Assert.DoesNotContain(sink, dialog, StringComparison.Ordinal);
            Assert.DoesNotContain(sink, flow, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Dialog_ClearsTokenFieldBeforeAwaitingSubmit()
    {
        string text = PortalAssets.ReadSource("Components/AccessTokenDialog.razor");

        int clear = text.IndexOf("_token = null", StringComparison.Ordinal);
        int submit = text.IndexOf("Flow.SubmitAsync(", StringComparison.Ordinal);

        Assert.True(clear >= 0 && submit >= 0);
        Assert.True(clear < submit);
    }

    [Fact]
    public void Flow_NeverStoresTokenArgument()
    {
        string flow = Flow();

        Assert.DoesNotContain("accessToken", string.Join('\n', flow.Split('\n').Where(l => TokenAssignment().IsMatch(l) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.TrimStart().StartsWith("string token", StringComparison.Ordinal))), StringComparison.Ordinal);
        foreach (Match m in TokenMember().Matches(flow))
        {
            string name = m.Groups[1].Value;
            Assert.True(name is "MaxTokenLength" or "FieldErrorKey", "unexpected member " + name);
        }
    }

    [Fact]
    public void ChannelsPage_Dispose_ClosesTheAccessTokenDialog()
    {
        string text = PortalAssets.ReadSource("Pages/Channels.razor");
        int dispose = text.IndexOf("public void Dispose()", StringComparison.Ordinal);

        Assert.True(dispose >= 0);
        Assert.Contains("Screen.TokenConnect.Close()", text[dispose..], StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelsPage_AddButtons_AreBehindCanManage()
    {
        string text = PortalAssets.ReadSource("Pages/Channels.razor");
        int button = text.IndexOf("\"channels-add-\"", StringComparison.Ordinal);
        int gate = text.LastIndexOf("@if (Screen.CanManage)", button, StringComparison.Ordinal);

        Assert.True(button > 0 && gate >= 0);
        Assert.DoesNotContain("}", text[gate..button].Replace("@if (Screen.CanManage)\n    {", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Strings_AccessTokenKeys_AreTranslatedAndCarryNoSecrets()
    {
        string vi = PortalAssets.ReadSource("Resources/Strings.resx");
        string en = PortalAssets.ReadSource("Resources/Strings.en.resx");
        AccessTokenTextKeys[] rows = [.. ChannelPresentationTable.All.Select(static p => p.AccessToken).OfType<AccessTokenTextKeys>()];
        List<string> keys = [.. rows.SelectMany(TextKeys.Of).Distinct()];

        Assert.NotEmpty(keys);
        foreach (string key in keys)
        {
            Match v = Regex.Match(vi, "name=\"" + key + "\"[^>]*><value>([^<]*)</value>");
            Match e = Regex.Match(en, "name=\"" + key + "\"[^>]*><value>([^<]*)</value>");
            Assert.True(v.Success && e.Success, key);
            Assert.NotEqual(v.Groups[1].Value, e.Groups[1].Value);
            foreach (string value in new[] { v.Groups[1].Value, e.Groups[1].Value })
            {
                Assert.DoesNotContain("EAA", value, StringComparison.Ordinal);
                Assert.False(LongDigits().IsMatch(value), key);
            }
        }
    }
}
