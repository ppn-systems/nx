// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// Every dialog of the portal opts into <c>wwwroot/js/dialog.js</c>. The project has no browser, so the markup is checked
/// as text; the behaviour itself is proved by <c>e2e/smoke.mjs</c>.
/// </summary>
public sealed partial class DialogBehaviorTests
{
    [GeneratedRegex("""<dialog\b|role="(alert)?dialog"|aria-modal=|class="dialog[ "]""")]
    private static partial Regex DialogTag();

    [GeneratedRegex("""<button\b[^\n]*\sdata-dialog-cancel[\s>]""")]
    private static partial Regex CancelButton();

    /// <summary>One entry per dialog in <paramref name="razor"/>: null, or what it lacks.</summary>
    private static List<string?> Inspect(string razor)
    {
        string[] lines = razor.ReplaceLineEndings("\n").Split('\n');
        int[] starts = [.. Enumerable.Range(0, lines.Length).Where(i => DialogTag().IsMatch(lines[i]))];
        List<string?> dialogs = [];
        for (int n = 0; n < starts.Length; n++)
        {
            string tag = lines[starts[n]];
            int end = n + 1 < starts.Length ? starts[n + 1] : lines.Length;
            string body = string.Join('\n', lines[starts[n]..end]);
            bool modal = tag.Contains("aria-modal=\"true\"", System.StringComparison.Ordinal)
                && (tag.Contains("role=\"dialog\"", System.StringComparison.Ordinal) || tag.Contains("role=\"alertdialog\"", System.StringComparison.Ordinal));
            dialogs.Add(!modal ? "role and aria-modal=\"true\" on the dialog's tag: " + tag.Trim()
                : !CancelButton().IsMatch(body) ? "a button marked data-dialog-cancel: " + tag.Trim()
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
            List<string?> found = Inspect(File.ReadAllText(file));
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
    public void Scan_ReportsADialogWithoutTheBehaviour(string razor)
    {
        System.ArgumentNullException.ThrowIfNull(razor);
        Assert.NotNull(Assert.Single(Inspect(razor)));
    }

    [Fact]
    public void Scan_AcceptsADialogWithTheBehaviour()
        => Assert.Null(Assert.Single(Inspect("""
            <div class="dialog" role="alertdialog" aria-modal="true">
                <button type="button" data-dialog-cancel @onclick="Close">x</button>
            </div>
            """)));

    // Without this line no dialog behaves, and only a browser would notice.
    [Fact]
    public void TheShellLoadsTheDialogScript()
        => Assert.Contains("<script src=\"js/dialog.js\"></script>", PortalAssets.ReadWwwroot("index.html"), System.StringComparison.Ordinal);
}
