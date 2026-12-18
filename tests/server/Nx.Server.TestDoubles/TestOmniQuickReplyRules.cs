// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Abstractions.Omnichannel;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Test copy of the <c>QuickReplyTemplateRenderer</c> rules for projects that do not reference the omnichannel
/// contracts. Production composes <c>OmniQuickReplyContractRules</c>, which delegates to the contract itself.
/// </summary>
public sealed class TestOmniQuickReplyRules : IOmniQuickReplyRules
{
    private static readonly string[] s_variables = ["{{contact.name}}", "{{contact.first_name}}", "{{agent.name}}", "{{account.name}}"];

    public int BodyMaxLength => 4000;

    public int MaxAttachments => 5;

    public int TagNameMinLength => 1;

    public int TagNameMaxLength => 40;

    public string FoldShortcut(string? shortcut)
    {
        string value = (shortcut ?? string.Empty).Trim();
        if (value.StartsWith('/'))
        {
            value = value[1..];
        }

        return value.ToLowerInvariant();
    }

    public bool IsValidShortcut(string? shortcut)
    {
        string folded = this.FoldShortcut(shortcut);
        if (folded.Length is < 1 or > 32)
        {
            return false;
        }

        foreach (char c in folded)
        {
            if (!(c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    public bool IsValidBody(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        int index = 0;
        while (index < body.Length)
        {
            int start = body.IndexOf("{{", index, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            int end = body.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            start = body.LastIndexOf("{{", end - 1, StringComparison.Ordinal);
            if (Array.IndexOf(s_variables, body[start..(end + 2)]) < 0)
            {
                return false;
            }

            index = end + 2;
        }

        return true;
    }
}
