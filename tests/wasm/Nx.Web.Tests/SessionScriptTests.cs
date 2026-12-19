// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
}
