// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// Every dialog of the portal opts into <c>wwwroot/js/dialog.js</c>. The project has no browser, so the markup is checked
/// as text; the behaviour itself is proved by <c>e2e/smoke.mjs</c>.
/// </summary>
public sealed partial class DialogBehaviorTests
{
    // The class "dialog" anywhere in a class value, computed ones too; not dialog__body or data-dialog-cancel.
    [GeneratedRegex("""<dialog\b|role="(alert)?dialog"|aria-modal=|class=[^\n]*?(?<![\w-])dialog(?=["\s]|--)""")]
    private static partial Regex DialogTag();

    [GeneratedRegex("""<button\b[^\n]*\sdata-dialog-cancel[\s>]""")]
    private static partial Regex CancelButton();

    [GeneratedRegex("""<button\b[^\n]*\saria-busy="@""")]
    private static partial Regex BusyButton();

    // Dialogs with no request that Escape could cut off, each by its file and the id of its title, with the reason. Any
    // other dialog of the same file is held to the rule.
    private static readonly (string File, string Title)[] s_neverBusy =
    [
        ("Audit.razor", "audit-entry-title"), // The panel shows what the row already holds; nothing is asked or submitted.
        ("QrLoginDialog.razor", "qr-login-title"), // Close is how a running QR login is cancelled; nothing is submitted.
        ("StaffFilePreview.razor", "sf-preview-title"), // Close is how a slow picture is given up; nothing is submitted.
    ];

    /// <summary>One entry per dialog in <paramref name="razor"/>: null, or what it lacks.</summary>
    private static List<string?> Inspect(string razor, string file = "")
    {
        string[] lines = razor.ReplaceLineEndings("\n").Split('\n');
        int[] starts = [.. Enumerable.Range(0, lines.Length).Where(i => DialogTag().IsMatch(lines[i]))];
        List<string?> dialogs = [];
        for (int n = 0; n < starts.Length; n++)
        {
            string tag = lines[starts[n]];
            // A popover the browser opens and closes by itself is not modal: it traps no focus and has nothing to cancel.
            if (tag.Contains("popover=\"auto\"", System.StringComparison.Ordinal) && !tag.Contains("aria-modal=\"true\"", System.StringComparison.Ordinal))
            {
                continue;
            }

            int end = n + 1 < starts.Length ? starts[n + 1] : lines.Length;
            string body = string.Join('\n', lines[starts[n]..end]);
            bool neverBusy = s_neverBusy.Any(e => e.File == file && tag.Contains($"aria-labelledby=\"{e.Title}\"", System.StringComparison.Ordinal));
            bool modal = tag.Contains("aria-modal=\"true\"", System.StringComparison.Ordinal)
                && (tag.Contains("role=\"dialog\"", System.StringComparison.Ordinal) || tag.Contains("role=\"alertdialog\"", System.StringComparison.Ordinal));
            dialogs.Add(!modal ? "role and aria-modal=\"true\" on the dialog's tag: " + tag.Trim()
                : !CancelButton().IsMatch(body) ? "a button marked data-dialog-cancel: " + tag.Trim()
                : !neverBusy && !BusyButton().IsMatch(body) ? "aria-busy on the button whose request is in flight: " + tag.Trim()
                : null);
        }

        return dialogs;
    }

    [Fact]
    public void EveryDialog_UsesTheSharedKeyboardBehaviour()
    {
        List<string> missing = [];
        int dialogs = 0;
        foreach (string file in PortalAssets.RazorFiles())
        {
            List<string?> found = Inspect(File.ReadAllText(file), Path.GetFileName(file));
            dialogs += found.Count;
            missing.AddRange(found.OfType<string>().Select(problem => Path.GetFileName(file) + " lacks " + problem));
        }

        Assert.True(dialogs > 10, "the scan found only " + dialogs + " dialogs");
        Assert.True(missing.Count == 0, string.Join('\n', missing));
    }

    [Theory]
    [InlineData("""<div class="dialog" role="dialog" aria-modal="true"><button type="button">x</button></div>""")]
    [InlineData("""<div class="dialog" role="dialog"><button type="button" data-dialog-cancel>x</button></div>""")]
    [InlineData("""<div class="dialog dialog--sm"><button type="button" data-dialog-cancel>x</button></div>""")]
    [InlineData("""<dialog open><button type="button" data-dialog-cancel>x</button></dialog>""")]
    [InlineData("""<div class="@("dialog dialog--md")"><button type="button" data-dialog-cancel>x</button></div>""")]
    [InlineData("""<div class="card dialog"><button type="button" data-dialog-cancel>x</button></div>""")]
    [InlineData("""<div popover="auto" role="dialog" aria-modal="true"><button type="button">x</button></div>""")]
    [InlineData("""
        <form class="dialog" role="dialog" aria-modal="true">
            <button type="button" data-dialog-cancel>x</button>
            <button type="submit" disabled="@IsBusy">y</button>
        </form>
        """)]
    public void Scan_ReportsADialogWithoutTheBehaviour(string razor)
    {
        System.ArgumentNullException.ThrowIfNull(razor);
        Assert.NotNull(Assert.Single(Inspect(razor)));
    }

    [Fact]
    public void Scan_ExcusesOnlyTheDialogTheEntryMeans()
    {
        const string dialogs = """
            <div class="dialog" role="dialog" aria-modal="true" aria-labelledby="audit-entry-title"><button type="button" data-dialog-cancel>x</button></div>
            <div class="dialog" role="dialog" aria-modal="true" aria-labelledby="another-title"><button type="button" data-dialog-cancel>x</button></div>
            """;

        List<string?> found = Inspect(dialogs, "Audit.razor");

        Assert.Equal(2, found.Count);
        Assert.Null(found[0]);
        Assert.NotNull(found[1]);
    }

    [Fact]
    public void Scan_AcceptsADialogWithTheBehaviour()
        => Assert.Null(Assert.Single(Inspect("""
            <div class="dialog" role="alertdialog" aria-modal="true">
                <div class="dialog__body">text</div>
                <button type="button" data-dialog-cancel @onclick="Close">x</button>
                <button type="button" aria-busy="@(IsBusy ? "true" : "false")">y</button>
            </div>
            """)));
}
