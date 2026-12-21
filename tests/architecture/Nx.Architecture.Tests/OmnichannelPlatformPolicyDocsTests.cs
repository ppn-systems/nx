// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards the multi-platform channel standard and the opened Zalo scope in the policy docs (text only).</summary>
public sealed class OmnichannelPlatformPolicyDocsTests
{
    private const string AgentsPath = "AGENTS.md";
    private const string SkillPath = ".agents/skills/omnichannel/SKILL.md";
    private const string DoNotDoPath = ".agents/skills/do-not-do/SKILL.md";
    private const string ContractPath = ".agents/skills/omnichannel/reference/channel-adapter-contract.md";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    private static void AssertAll(string text, string file, params string[] needles)
    {
        foreach (string needle in needles)
        {
            Assert.True(text.Contains(needle, StringComparison.Ordinal), $"{file} must contain '{needle}'");
        }
    }

    [Fact]
    public void AgentsAndOmnichannelSkill_BothStateTheCapabilityTableAndSharedRuntimeRule()
    {
        AssertAll(Read(AgentsPath), AgentsPath, "ChannelCapabilitiesTable", "IChannelConnector", "Nx.Satellites.Runtime");
        AssertAll(Read(SkillPath), SkillPath, "ChannelCapabilitiesTable", "IChannelConnector", "Nx.Satellites.Runtime");
    }

    [Fact]
    public void OmnichannelSkill_HasAddingAPlatformChecklist_AndRequiresAnOwnerAmendmentForANewWebhook()
    {
        AssertAll(Read(SkillPath), SkillPath, "### Adding a platform", "explicit owner amendment");
        AssertAll(Read(AgentsPath), AgentsPath, "explicit owner amendment");
    }

    [Fact]
    public void AgentsAndSkill_StateTheOpenedZaloScope_AndTheStillForbiddenList()
    {
        string[] needles = ["group administration", "bulk", "scraping", "find-by-phone", "pin/mute/labels"];
        AssertAll(Read(AgentsPath), AgentsPath, needles);
        AssertAll(Read(SkillPath), SkillPath, needles);
        AssertAll(Read(DoNotDoPath), DoNotDoPath, "group administration", "bulk phone-lookup sweeps");
    }

    [Fact]
    public void OmnichannelSkill_NoLongerSaysZaloGroupsAreIgnored_OrZaloGroupsAreOneToOneOnly()
    {
        string skill = Read(SkillPath);
        Assert.DoesNotContain("are ignored in v1", skill, StringComparison.Ordinal);
        Assert.DoesNotContain("Omnichannel is 1-1 customer support", skill, StringComparison.Ordinal);
        AssertAll(skill, SkillPath, "reference/zalo-personal.md", "win until");
    }

    [Fact]
    public void FacebookCommentsInstagramAndZaloOa_StayExcludedInV1()
    {
        AssertAll(Read(AgentsPath), AgentsPath, "no FB comments, Instagram, or Zalo OA in v1");
        AssertAll(Read(DoNotDoPath), DoNotDoPath, "Support FB comments, Instagram, or Zalo OA in v1");
    }

    [Fact]
    public void SidecarListInAgentsMd_StillNamesOnlyFacebookWebhooks()
    {
        string agents = Read(AgentsPath);
        Assert.Contains("Inbound Facebook Messenger webhooks", agents, StringComparison.Ordinal);
        Assert.DoesNotContain("Inbound Zalo", agents, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelAdapterContractSketch_IsMarkedSuperseded()
        => AssertAll(Read(ContractPath), ContractPath, "ChannelCapabilitiesTable", "illustrative only");
}
