// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>File-based guards for <c>wwwroot/js/session.js</c> (the project has no JavaScript runtime).</summary>
public sealed class SessionScriptTests
{
    private static string Script => PortalAssets.ReadWwwroot("js/session.js");

    private static string Body(string script, string header)
    {
        int start = script.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, "session.js must define " + header);
        int end = script.IndexOf("\n        },", start, StringComparison.Ordinal);
        int fnEnd = script.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        int stop = end >= 0 && (fnEnd < 0 || end < fnEnd) ? end : fnEnd;
        return script[start..stop];
    }

    [Fact]
    public void Write_ReturnsStorageResult()
    {
        string write = Body(Script, "write: function");

        Assert.True(write.Contains("return false", StringComparison.Ordinal), "session.js write must return false when storage refuses the entry.");
        Assert.True(write.Contains("return true", StringComparison.Ordinal), "session.js write must return true when the entry is stored.");
    }

    [Fact]
    public void Set_ReadsBackBeforeReporting()
    {
        string set = Body(Script, "function set(");

        Assert.True(set.Contains("getItem(key) === value", StringComparison.Ordinal), "session.js set must read the value back before reporting success.");
    }

    [Fact]
    public void Write_DoesNotRemoveOtherStoreWhenSetFails()
    {
        string write = Body(Script, "write: function");

        int failure = write.IndexOf("if (!", StringComparison.Ordinal);
        int firstRemove = write.IndexOf("remove(", StringComparison.Ordinal);
        Assert.True(failure >= 0, "session.js write must return early when set fails.");
        Assert.True(firstRemove > failure, "session.js write must not remove the other store before the failure return.");
    }

    [Fact]
    public void ServerKey_UsesLocalStorageOnlyAndValidatesHex()
    {
        string get = Body(Script, "getServerKey: function");
        string set = Body(Script, "setServerKey: function");
        string remove = Body(Script, "removeServerKey: function");

        Assert.Contains("nx.admin.server-key:", Script, StringComparison.Ordinal);
        Assert.Contains("[0-9a-fA-F]{64}", Script, StringComparison.Ordinal);
        Assert.Contains("local()", get, StringComparison.Ordinal);
        Assert.Contains("local()", set, StringComparison.Ordinal);
        Assert.Contains("local()", remove, StringComparison.Ordinal);
        Assert.DoesNotContain("session()", get + set + remove, StringComparison.Ordinal);
        Assert.Contains("PUBLIC_KEY_HEX.test", set, StringComparison.Ordinal);
        Assert.Contains("return false", set, StringComparison.Ordinal);
    }

    [Fact]
    public void ServerKey_IsWrittenOnlyBySetServerKey()
    {
        string outside = Script.Replace(Body(Script, "setServerKey: function"), string.Empty, StringComparison.Ordinal);

        Assert.DoesNotContain("set(local(), SERVER_KEY_PREFIX", outside, StringComparison.Ordinal);
    }

    [Fact]
    public void Clear_DoesNotRemoveServerKey()
    {
        string clear = Body(Script, "clear: function");

        Assert.DoesNotContain("SERVER_KEY", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("server-key", clear, StringComparison.Ordinal);
        Assert.Contains("entryKey(scope)", clear, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionKeys_AreScopedPerServer()
    {
        Assert.Contains("ENTRY_PREFIX = 'nx.admin.session:'", Script, StringComparison.Ordinal);
        Assert.Contains("/^[a-z0-9.\\-\\[\\]:]+$/", Script, StringComparison.Ordinal);
        Assert.Contains("read: function (scope)", Script, StringComparison.Ordinal);
        Assert.Contains("write: function (json, persistent, scope)", Script, StringComparison.Ordinal);
        Assert.Contains("clear: function (scope)", Script, StringComparison.Ordinal);
        Assert.Contains("subscribe: function (ref, scope)", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("var ENTRY_KEY", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Clear_PurgesLegacyUnscopedKey_ButKeepsDeviceLanguageAndServerKeys()
    {
        string clear = Body(Script, "clear: function");

        Assert.Contains("purgeLegacy()", clear, StringComparison.Ordinal);
        Assert.Contains("LEGACY_ENTRY_KEY = 'nx.admin.session'", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("DEVICE_KEY", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("LANG_KEY", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("SERVER_KEY_PREFIX", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("SERVER_CHOICE_KEY", clear, StringComparison.Ordinal);
        Assert.Contains("purgeLegacy()", Body(Script, "read: function"), StringComparison.Ordinal);
    }

    [Fact]
    public void ChosenServer_UsesLocalStorageAndValidatesUrl()
    {
        string get = Body(Script, "getServer: function");
        string set = Body(Script, "setServer: function");
        string remove = Body(Script, "removeServer: function");

        Assert.Contains("'nx.admin.server'", Script, StringComparison.Ordinal);
        Assert.Contains("SERVER_URL_PATTERN = /^wss?:\\/\\/[^\\s]{1,512}$/", Script, StringComparison.Ordinal);
        Assert.Contains("local()", get + set + remove, StringComparison.Ordinal);
        Assert.DoesNotContain("session()", get + set + remove, StringComparison.Ordinal);
        Assert.Contains("SERVER_URL_PATTERN.test", set, StringComparison.Ordinal);
        Assert.Contains("return false", set, StringComparison.Ordinal);
    }
}
