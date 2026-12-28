// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.UI.Core.Updates;

namespace Nx.Install.Domain;

/// <summary>Installable release package discovered from a release catalog.</summary>
public sealed record ReleasePackage(
    string Version,
    string Channel,
    bool IsPrerelease,
    string ReleaseNotesUrl,
    ReleaseArtifactEntry Artifact)
{
    /// <summary>Formats a concise localized display label for interactive version selection.</summary>
    public string FormatDisplayLabel(bool vietnamese, bool isRecommended)
    {
        string cleanVersion = string.IsNullOrWhiteSpace(this.Version)
            ? "0.0.0"
            : this.Version.Trim().TrimStart('v', 'V');

        string badge;
        if (this.IsPrerelease)
        {
            badge = isRecommended
                ? (vietnamese ? "Bản thử nghiệm — Khuyên dùng" : "Pre-release — Recommended")
                : (vietnamese ? "Bản thử nghiệm" : "Pre-release");
        }
        else
        {
            badge = isRecommended
                ? (vietnamese ? "Ổn định — Khuyên dùng" : "Stable — Recommended")
                : (vietnamese ? "Ổn định" : "Stable");
        }

        if (this.Artifact.SizeBytes > 0)
        {
            double sizeMb = this.Artifact.SizeBytes / (1024d * 1024d);
            return string.Create(CultureInfo.InvariantCulture, $"v{cleanVersion} ({badge}) • {sizeMb:0.0} MB");
        }

        return $"v{cleanVersion} ({badge})";
    }
}
