// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Web.Tests.Js;

/// <summary>A script of the portal, run by Node through a harness of <c>Js/</c>.</summary>
internal static class NodeScript
{
    /// <summary>What the harness wrote. Fails the test with the error stream when Node did not exit with 0.</summary>
    public static string Run(string harness, string script, string argument)
    {
        // Node writes UTF-8. The default on Windows is the console's code page.
        ProcessStartInfo start = new("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add(Path.GetFullPath(Path.Combine(
            PortalAssets.WwwrootPath(string.Empty), "..", "..", "..", "tests", "wasm", "Nx.Web.Tests", "Js", harness)));
        start.ArgumentList.Add(PortalAssets.WwwrootPath(script));
        start.ArgumentList.Add(argument);

        using Process node = Process.Start(start)!;

        // Read while Node writes, so that neither pipe fills up and stops it.
        Task<string> error = node.StandardError.ReadToEndAsync();
        string output = node.StandardOutput.ReadToEnd();
        node.WaitForExit();
        Assert.True(node.ExitCode == 0, error.GetAwaiter().GetResult());
        return output;
    }
}
