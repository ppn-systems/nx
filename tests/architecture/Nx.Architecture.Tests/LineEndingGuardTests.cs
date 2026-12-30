// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Every text file is LF, in the index and in a checkout on any system (<c>.gitattributes</c>). A CRLF checkout fails
/// the build on code style and gives the SQL migrations other checksums. Only the solution file of Visual Studio is CRLF.
/// </summary>
public sealed class LineEndingGuardTests
{
    private static readonly string[] s_binaryExtensions = [".png", ".ico", ".dll", ".pdb", ".woff", ".woff2", ".jpg", ".jpeg", ".gif", ".zip", ".snk"];

    [Fact]
    public void NoTextFileHoldsACarriageReturn()
    {
        List<string> hits =
        [
            .. CommittableFiles.All()
                .Where(static file => !file.EndsWith(".sln", StringComparison.Ordinal))
                .Where(static file => !s_binaryExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                .Where(static file => HoldsCarriageReturn(File.ReadAllBytes(Path.Combine(RepositoryLayout.Root, file)))),
        ];

        Assert.True(
            hits.Count == 0,
            $"Text files must have LF line endings ({hits.Count} file(s)). Save the file with LF; to refresh a checkout made before " +
            "`.gitattributes`, commit or stash your work and run `git rm -r --cached -q . && git reset --hard`:\n" + string.Join('\n', hits.Take(50)));
    }

    // A checkout on Linux is LF with or without the attributes, so only git's answer shows here what Windows would get.
    [Fact]
    public void GitChecksOutEveryFileWithTheLineEndingOfItsKind()
    {
        List<string> wrong = [.. CommittableFiles.EndOfLineAttributes()
            .Where(static file => file.Value != (file.Path.EndsWith(".sln", StringComparison.Ordinal) ? "crlf" : "lf"))
            .Select(static file => $"{file.Path}: eol is {file.Value}")];

        Assert.True(wrong.Count == 0, $".gitattributes must give these files their line ending ({wrong.Count}):\n" + string.Join('\n', wrong.Take(50)));
    }

    [Theory]
    [InlineData("a\nb\n", false)]
    [InlineData("a\r\nb\n", true)]
    [InlineData("a\rb", true)]
    [InlineData("\0\r\n", false)]
    public void TheScanFindsACarriageReturnInText(string content, bool found)
        => Assert.Equal(found, HoldsCarriageReturn(System.Text.Encoding.UTF8.GetBytes(content)));

    // A file with a NUL byte is binary to git too, so it is checked out as it is.
    private static bool HoldsCarriageReturn(byte[] content)
        => !content.AsSpan().Contains((byte)0) && content.AsSpan().Contains((byte)'\r');
}
