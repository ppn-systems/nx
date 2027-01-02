// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The key of a text says which words a person reads, never what the portal does next: whoever renames a key or gives a
/// refusal other words must not change behaviour without noticing. A screen decides by the status the server answered and
/// says what it means in a property of its own, such as the field a refusal is about; only whether there is an error may
/// be asked of an <c>*ErrorKey</c>.
/// </summary>
public sealed partial class PortalErrorKeyGuardTests
{
    [Fact]
    public void NothingUnderWasm_DecidesByTheKeyOfAText()
    {
        string[] files = [.. RepositoryLayout.Files("*.cs", "wasm"), .. RepositoryLayout.Files("*.razor", "wasm")];
        Assert.Contains(files, static file => file.EndsWith("ScreenCommand.cs", StringComparison.Ordinal));
        Assert.Contains(files, static file => file.EndsWith("PersonPage.razor", StringComparison.Ordinal));

        List<string> found =
        [
            .. files.SelectMany(static file => Decisions(File.ReadAllText(file))
                .Select(decision => $"{RepositoryLayout.Relative(file)}: {decision}")),
        ];

        Assert.True(
            found.Count == 0,
            "These decide by the key of a text. Decide by the status (ScreenCommand.LastStatus) and give the screen a property " +
            "that says what it means, such as FieldInError.\n" + string.Join('\n', found));
    }

    [Theory]
    [InlineData("if (this.ErrorKey == \"Error_Forbidden\") { }")]
    [InlineData("if (_screen.ErrorKey != \"Error_Forbidden\") { }")]
    [InlineData("if (this.DialogErrorKey == CrmText.TargetError) { }")]
    [InlineData("IsRefused = this.ErrorKey == ScreenErrors.ForStatus(OpStatus.Forbidden);")]
    [InlineData("if (\"Crm_Error_Stale\" == ActionErrorKey) { }")]
    [InlineData("if (key == this.ErrorKey) { }")]
    [InlineData("_screen.ActionErrorKey is FirstKey or SecondKey")]
    [InlineData("_screen.ActionErrorKey is not (FirstKey or SecondKey)")]
    [InlineData("_screen.EditorErrorKey\n    is \"Tags_Error_Name\"")]
    [InlineData("=> _screen.EditorErrorKey switch { _ => null };")]
    [InlineData("switch (signIn.ErrorKey) { }")]
    [InlineData("if (Dialog.ErrorKey!.Contains(\"Password\")) { }")]
    [InlineData("keys.Contains(_screen.EditorErrorKey)")]
    [InlineData("if (outcome is { ErrorKey: \"Error_Invalid\" }) { }")]
    [InlineData("@if (Dialog.ErrorKey is not null and not (ScreenErrors.PasswordTooShort or Other))")]
    [InlineData("_screen.ErrorKey is { } key and not NameKey")]
    [InlineData("if (last == \"Crm_Error_Stale\") { }")]
    [InlineData("if (refusal is \"Roles_Error_Changed\" or \"Roles_Error_Gone\") { }")]
    [InlineData("case \"Staff_Error_Name\":")]
    [InlineData("\"Staff_Error_Date\" => BadDateField(),")]
    [InlineData("retry: key != \"StaffFile_Error_NotTaking\"")]
    [InlineData("owner == ScreenErrors.PasswordTooShort")]
    public void TheGuard_SeesADecisionByAKey(string source)
        => Assert.NotEmpty(Decisions(source));

    [Theory]
    [InlineData("@if (_screen.ErrorKey is not null && _screen.FieldInError == FormField.None)")]
    [InlineData("if (this.ErrorKey is null) { }")]
    [InlineData("if (ErrorKey != null || null == this.ErrorKey) { }")]
    [InlineData("if (Screen.DownloadErrorKey is { } downloadError) { }")]
    [InlineData("<ListState ErrorKey=\"@_screen.ListErrorKey\" />")]
    [InlineData("this.ErrorKey = status == OpStatus.NotFound ? \"Routing_Error_AccountGone\" : ScreenErrors.ForStatus(status);")]
    [InlineData("_ => \"Crm_Error_Stale\",")]
    [InlineData("return (\"Tags_Error_Name\", FormField.Name);")]
    [InlineData("// ErrorKey == \"Error_Forbidden\" is how it was")]
    [InlineData("/// <summary>True when <see cref=\"ErrorKey\"/> is set.</summary>")]
    public void TheGuard_LeavesWhetherThereIsAnError(string source)
        => Assert.Empty(Decisions(source));

    private static IEnumerable<string> Decisions(string source)
    {
        string code = Comments().Replace(source, string.Empty);
        return new[] { KeyOnTheLeft(), KeyCombinedWithAnother(), KeyOnTheRight(), KeyAsked(), TextKeyCompared(), TextClassCompared() }
            .SelectMany(pattern => pattern.Matches(code).Select(static match => match.Value.Trim()));
    }

    // A line comment, and a comment of a page.
    [GeneratedRegex(@"(?m:^[ \t]*//[^\n]*$)|(?s:@\*.*?\*@)")]
    private static partial Regex Comments();

    // ErrorKey ==, !=, is, switch: anything but "is there one".
    [GeneratedRegex(@"\w*ErrorKey\b!?\)?\s*(?:(?:==|!=)(?!\s*null\b)|is\b(?!\s+(?:not\s+)?(?:null\b|\{))|switch\b)")]
    private static partial Regex KeyOnTheLeft();

    // ErrorKey is not null and not …: the pattern goes on to name keys.
    [GeneratedRegex(@"\w*ErrorKey\b!?\s+is\s+(?:not\s+)?(?:null|\{[^}]*\})(?:\s+\w+)?\s+(?:and|or)\b")]
    private static partial Regex KeyCombinedWithAnother();

    // x == ErrorKey, switch (ErrorKey).
    [GeneratedRegex(@"(?:(?<!null\s*)(?:==|!=)|\bswitch\s*\()\s*(?:[\w]+[?!]?\.)*\w*ErrorKey\b")]
    private static partial Regex KeyOnTheRight();

    // ErrorKey.Contains(…), keys.Contains(ErrorKey), { ErrorKey: "…" }.
    [GeneratedRegex(@"\w*ErrorKey\b[?!]?\.(?:Equals|StartsWith|EndsWith|Contains|CompareTo|IndexOf)\(|\b(?:Equals|Contains|Compare\w*)\([^()\n]*ErrorKey\b|\bErrorKey:\s*""")]
    private static partial Regex KeyAsked();

    // A key copied into a local first is still a key: its text is compared, or stands as a case of its own.
    [GeneratedRegex(@"(?:==|!=|\bis(?:\s+not)?|\bor|\bcase)\s*\(?\s*""\w+_Error\w*""|""\w+_Error\w*""\s*(?:==|!=|=>|\bor\b|\bwhen\b|:\s*$)", RegexOptions.Multiline)]
    private static partial Regex TextKeyCompared();

    // The keys the text classes name.
    [GeneratedRegex(@"(?:==|!=|\bis(?:\s+not)?|\bor|\bcase)\s+(?:CrmText\.TargetError|ScreenErrors\.(?:Network|PasswordTooShort))\b")]
    private static partial Regex TextClassCompared();
}
