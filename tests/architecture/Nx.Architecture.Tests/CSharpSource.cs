// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.RegularExpressions;

namespace Nx.Architecture.Tests;

/// <summary>What a guard needs to know of C# source that no project may be able to load.</summary>
internal static partial class CSharpSource
{
    /// <summary>The source with every comment blanked; texts stay, so that <c>//</c> inside one hides nothing.</summary>
    public static string WithoutComments(string source)
        => CommentOrText().Replace(source, static match => match.Groups["text"].Success ? match.Value : " ");

    [GeneratedRegex(
        """//[^\r\n]*|/\*.*?\*/|(?<text>(?<raw>"{3,}).*?\k<raw>|(?:\$@|@\$|@)"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+')""",
        RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CommentOrText();
}
