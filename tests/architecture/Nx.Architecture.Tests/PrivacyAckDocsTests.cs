// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards the breach-notification runbook: present, linked, deadline-aware and free of contact data.</summary>
public sealed partial class PrivacyAckDocsTests
{
    private const string RunbookPath = "docs/deploy/breach-notification-runbook.md";

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex EmailLike();

    [GeneratedRegex(@"\+?\d[\d .-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneLike();

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    [Fact]
    public void Runbook_Exists_IsLinkedFromDeployReadme_AndContainsNoEmailOrPhoneLookingText()
    {
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.Root, RunbookPath)), $"{RunbookPath} is missing");

        string readme = Read("docs/deploy/README.md");
        Assert.Contains("breach-notification-runbook.md", readme, StringComparison.Ordinal);

        string runbook = Read(RunbookPath);
        Assert.DoesNotContain("@", runbook, StringComparison.Ordinal);
        Assert.False(EmailLike().IsMatch(runbook), "The runbook must not contain e-mail addresses.");
        Assert.False(PhoneLike().IsMatch(runbook), "The runbook must not contain phone-number-like text.");
    }

    [Fact]
    public void Runbook_MentionsSeventyTwoHoursAndTwentyFourHours()
    {
        string runbook = Read(RunbookPath);

        Assert.Contains("72 giờ", runbook, StringComparison.Ordinal);
        Assert.Contains("24 giờ", runbook, StringComparison.Ordinal);
        Assert.Contains("Luật Bảo vệ dữ liệu cá nhân 91/2025", runbook, StringComparison.Ordinal);
        Assert.Contains("Nghị định 356/2025", runbook, StringComparison.Ordinal);
        Assert.Contains("Không phải tư vấn pháp lý", runbook, StringComparison.Ordinal);
    }
}
