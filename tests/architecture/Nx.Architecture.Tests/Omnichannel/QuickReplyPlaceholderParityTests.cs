// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.UI.Core.Text.MessageText;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>The server accepts, and the client fills in, the same quick-reply placeholders.</summary>
public sealed class QuickReplyPlaceholderParityTests
{
    [Fact]
    public void Placeholders_AreThoseTheServerAccepts()
    {
        string[] server =
        [
            .. typeof(QuickReplyRules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(static f => (string)f.GetRawConstantValue()!)
                .Where(static v => v.StartsWith("{{", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(server, QuickReplyPlaceholders.All.Order(StringComparer.Ordinal));
        Assert.All(QuickReplyPlaceholders.All, static token => Assert.True(QuickReplyRules.TryValidate(token, out _)));
    }
}
