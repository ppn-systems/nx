// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Shortcut, template and tag-name rules shared with the client composer. The single source of truth is the
/// <c>QuickReplyTemplateRenderer</c> contract; the host composes an implementation that delegates to it, so server
/// projects that do not reference the omnichannel contracts never duplicate the rules.
/// </summary>
public interface IOmniQuickReplyRules
{
    /// <summary>Maximum body length in characters.</summary>
    int BodyMaxLength { get; }

    /// <summary>Maximum attachments per quick reply.</summary>
    int MaxAttachments { get; }

    /// <summary>Minimum tag name length.</summary>
    int TagNameMinLength { get; }

    /// <summary>Maximum tag name length.</summary>
    int TagNameMaxLength { get; }

    /// <summary>Checks that a shortcut is 1–32 characters of <c>[a-z0-9_-]</c> after folding.</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    bool IsValidShortcut(string? shortcut);

    /// <summary>Folds a shortcut (trim, strip a leading slash, lower-case invariant).</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns>The folded shortcut.</returns>
    string FoldShortcut(string? shortcut);

    /// <summary>Checks that every <c>{{…}}</c> token in the body is a known variable.</summary>
    /// <param name="body">Template body.</param>
    /// <returns><see langword="true"/> when no unknown variable is present.</returns>
    bool IsValidBody(string body);
}
