// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// A session service has no event that drops its handlers. An event with an empty <c>add</c> or <c>remove</c> is what a
/// class writes to satisfy a port it does not serve: whoever subscribes through it hears nothing, and nothing says so.
/// The class leaves the port, and the one who raises the event implements it.
/// </summary>
public sealed class EmptySessionEventGuardTests
{
    private static readonly Regex s_empty = new(
        @"\b(?:add|remove)\s*(?:\{\s*\}|=>\s*\{\s*\})",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Literals are matched with the comments, so that a "//" inside a string is not taken for the start of one.
    private static readonly Regex s_notCode = new(
        """
        \"{3}[\s\S]*?\"{3}|@"(?:[^"]|"")*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+'|//[^\n]*|/\*[\s\S]*?\*/
        """,
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void NoSessionServiceHasAnEventThatDropsItsHandlers()
    {
        string[] found = [.. RepositoryLayout.SourceFiles("app/Nx.Shell/Services")
            .Where(static file => HasEmptyAccessor(File.ReadAllText(file)))
            .Select(RepositoryLayout.Relative)];

        Assert.True(
            found.Length == 0,
            "An event here has an empty add or remove: leave the port out of this class, or raise the event.\n"
            + string.Join('\n', found));
    }

    [Theory]
    [InlineData("add { }")]
    [InlineData("remove{}")]
    [InlineData("add\n        {\n        }")]
    [InlineData("remove => { };")]
    [InlineData("add /* nobody */ { }")]
    [InlineData("string u = \"https://x\"; public event Action? E { add { } remove { } }")]
    [InlineData("char quote = '\"'; string u = @\"c:\\\"; event Action? E { add { } }")]
    public void AnEmptyAccessorIsFound(string source)
        => Assert.True(HasEmptyAccessor(source));

    [Theory]
    [InlineData("add => _roomList.RoomRemoved += value;")]
    [InlineData("remove { _roomSync.HistoryRemoved -= value; }")]
    [InlineData("// add { }")]
    [InlineData("string text = \"add { }\";")]
    public void AnAccessorThatActsIsLeftAlone(string source)
        => Assert.False(HasEmptyAccessor(source));

    private static bool HasEmptyAccessor(string source)
        => s_empty.IsMatch(s_notCode.Replace(source, " "));
}
