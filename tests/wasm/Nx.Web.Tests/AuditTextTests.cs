// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class AuditTextTests
{
    /// <summary>Actions written by the server that the portal does not offer or describe yet.</summary>
    private static readonly AuditAction[] s_withoutText =
    [
        AuditAction.None,
        AuditAction.ChatOverseeRoomsListed,
        AuditAction.ChatOverseeRoomRead,
        AuditAction.ChatMessageRemovedByModerator,
    ];

    public static TheoryData<AuditAction, string> KnownActionsAndLanguages()
    {
        TheoryData<AuditAction, string> data = [];
        foreach (AuditAction action in AuditText.KnownActions)
        {
            data.Add(action, "Resources/Strings.resx");
            data.Add(action, "Resources/Strings.en.resx");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(KnownActionsAndLanguages))]
    public void KnownAction_HasItsOwnNameAndSentence(AuditAction action, string file)
    {
        Dictionary<string, string> texts = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);

        Assert.Equal($"Audit_Name_{(byte)action}", AuditText.NameKey(action));
        Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
        Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(AuditText.NameKey(action))), AuditText.NameKey(action));
        Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(AuditText.SentenceKey(action))), AuditText.SentenceKey(action));
    }

    [Fact]
    public void EveryAuditAction_IsKnown_ExceptTheListedOnes()
        => Assert.All(Enum.GetValues<AuditAction>().Except(s_withoutText), static action => Assert.Contains(action, AuditText.KnownActions));
}
