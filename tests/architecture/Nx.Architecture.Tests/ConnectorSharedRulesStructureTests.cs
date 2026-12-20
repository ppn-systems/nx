// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the shared connector rules in Domain and the one-transaction command claim.</summary>
public sealed class ConnectorSharedRulesStructureTests
{
    private const string StoreFile = "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConnectorCommandStore.cs";
    private const string ProcessorFile = "satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs";

    [Fact]
    public void OutboundDeliveryPolicy_IsPure()
    {
        string source = ReadRepositoryFile("server/Nx.Domain/Omnichannel/OutboundDeliveryPolicy.cs");

        foreach (string forbidden in new[] { "Task", "async", "Nx.Abstractions", "Nx.Infrastructure", "TimeProvider" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs")]
    public void ConnectorSenders_DoNotReinlineTheOutboundDeliveryRules(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string text = ReadRepositoryFile(file);

        foreach (string forbidden in new[] { "s_retryDelays", "s_claimLease", "s_sendLease", "MaxAttempts =", "ClaimLimit =", "private static bool SendsAttachment", "Math.Clamp(job.Attempts" })
        {
            Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{file}: must not contain '{forbidden}'.");
        }

        foreach (string required in new[] { "OutboundDeliveryPolicy.NextAttemptAt(", "OutboundDeliveryPolicy.SendsAttachment(" })
        {
            Assert.True(text.Contains(required, StringComparison.Ordinal), $"{file}: must contain '{required}'.");
        }
    }

    [Fact]
    public void RuntimeLedger_OwnsTheRetryRule()
    {
        string text = ReadRepositoryFile("satellites/Nx.Satellites.Runtime/Outbound/OutboundJobLedger.cs");

        Assert.Contains("OutboundDeliveryPolicy.NextAttemptAt(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MessengerMessageSender_UsesTheDomainAttachmentRule()
    {
        const string file = "satellites/Nx.Connector.Messenger/Outbound/MessengerMessageSender.cs";
        string text = ReadRepositoryFile(file);

        foreach (string forbidden in new[] { "s_retryDelays", "s_claimLease", "s_sendLease", "MaxAttempts =", "ClaimLimit =", "private static bool SendsAttachment", "Math.Clamp(job.Attempts" })
        {
            Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{file}: must not contain '{forbidden}'.");
        }

        Assert.Contains("OutboundDeliveryPolicy.SendsAttachment(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectorCommandStore_ClaimsAndExpiresInOneTransaction()
    {
        Assert.Null(typeof(IConnectorCommandStore).GetMethod("ExpireStaleConnectorCommandsAsync"));
        MethodInfo? claim = typeof(IConnectorCommandStore).GetMethod("ClaimConnectorCommandsAsync");
        Assert.NotNull(claim);
        Assert.Equal(typeof(Task<ConnectorCommandClaim>), claim.ReturnType);

        string body = MethodBody(ReadRepositoryFile(StoreFile), "public async Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync");

        Assert.Contains("OmnichannelSql.ExpireStaleConnectorCommands", body, StringComparison.Ordinal);
        Assert.Contains("OmnichannelSql.ClaimConnectorCommands", body, StringComparison.Ordinal);
        int opens = Occurrences(body, "OrganizationDbSession") - Occurrences(body, "OrganizationDbSession session");
        Assert.True(opens == 1, $"{StoreFile}: ClaimConnectorCommandsAsync must open exactly one session, found {opens}.");
        Assert.DoesNotContain("foreach", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ZaloCommandProcessor_MakesOneStoreCallPerOrganizationVisit()
    {
        string text = ReadRepositoryFile(ProcessorFile);

        Assert.Equal(1, Occurrences(text, "ClaimConnectorCommandsAsync("));
        Assert.DoesNotContain("ExpireStaleConnectorCommandsAsync", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs")]
    [InlineData("satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs")]
    public void OmniMediaRecord_IsBuiltOnlyByTheDomainFactory(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string text = ReadRepositoryFile(file);

        Assert.DoesNotContain("Purpose = StorageObjectPurpose.OmniMedia", text, StringComparison.Ordinal);
        Assert.DoesNotContain("new StorageObjectRecord", text, StringComparison.Ordinal);
        Assert.Contains("StorageDomainPolicy.NewCommittedOmniMedia(", text, StringComparison.Ordinal);
    }

    private static string ReadRepositoryFile(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static int Occurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string MethodBody(string text, string signature)
    {
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method '{signature}' not found.");
        int open = text.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return text[open..(i + 1)];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces after '{signature}'.");
    }
}
