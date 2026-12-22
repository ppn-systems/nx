// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the omnichannel inbound pipeline platform neutral: one payload and one applier serve every platform, so neither the
/// Host nor the Infrastructure omnichannel folder names a platform in code, type names or file names.
/// </summary>
public sealed partial class InboundNeutralityGuardTests
{
    private static readonly string[] s_folders = ["server/Nx.Host/Omnichannel", "server/Nx.Infrastructure/Omnichannel"];

    [Fact]
    public void InboundFolders_NeverNameAChannelKindMember()
    {
        Regex member = new($@"\bChannelKind\.({string.Join('|', Enum.GetNames<ChannelKind>())})\b", RegexOptions.None, TimeSpan.FromSeconds(1));
        string[] offenders = [.. Files().Where(f => member.IsMatch(File.ReadAllText(f))).Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void InboundFolders_HaveNoPlatformNamedTypeOrFile()
    {
        string[] offenders = [.. Files()
            .Where(static f => PlatformName().IsMatch(Path.GetFileName(f)) || PlatformTypeDeclaration().IsMatch(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    private static string[] Files()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles(s_folders);
        Assert.Contains(files, static f => Path.GetFileName(f) == "InboundEventApplier.cs");
        Assert.Contains(files, static f => Path.GetFileName(f) == "InboundEventPayload.cs");
        return files;
    }

    [GeneratedRegex("Zalo|Messenger|Facebook", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PlatformName();

    [GeneratedRegex(@"\b(class|record|struct|interface|enum)\s+\w*(Zalo|Messenger|Facebook)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PlatformTypeDeclaration();
}
