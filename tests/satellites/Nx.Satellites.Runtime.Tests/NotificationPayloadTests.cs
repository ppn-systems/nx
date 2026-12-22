// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class NotificationPayloadTests
{
    private static readonly Guid s_organization = Guid.CreateVersion7();
    private static readonly Guid s_job = Guid.CreateVersion7();
    private static readonly Guid s_account = Guid.CreateVersion7();

    public static TheoryData<string> Payloads()
    {
        string organizationText = s_organization.ToString();
        string j = s_job.ToString();
        string a = s_account.ToString();
        return new TheoryData<string>
        {
            $"{organizationText}:{j}",
            $"{organizationText}:{j}:{a}",
            $"{organizationText}:{j}:{a}:extra",
            string.Empty,
            organizationText,
            $":{j}",
            $"{organizationText}::{a}",
            $"{organizationText}:{j}:",
            $"not-a-guid:{j}",
            $"not-a-guid:{j}:{a}",
            $"{organizationText}:{j}:not-a-guid",
            $" {organizationText} :{j}: {a} ",
            $"{organizationText.ToUpperInvariant()}:{j}:{a.ToUpperInvariant()}",
            $"{s_organization:N}:{j}:{s_account:N}",
            "::",
            ":::",
        };
    }

    [Fact]
    public void Organization_DocumentedCases()
    {
        Assert.True(NotificationPayload.TryReadOrganization($"{s_organization}:{s_job}", out Guid organization));
        Assert.Equal(s_organization, organization);
        Assert.False(NotificationPayload.TryReadOrganization(string.Empty, out _));
        Assert.False(NotificationPayload.TryReadOrganization(s_organization.ToString(), out _));
        Assert.False(NotificationPayload.TryReadOrganization(":x", out _));
        Assert.False(NotificationPayload.TryReadOrganization("not-a-guid:x", out _));
    }

    [Fact]
    public void Outbound_DocumentedCases()
    {
        Assert.True(NotificationPayload.TryReadOutbound($"{s_organization}:{s_job}:{s_account}", out Guid organization, out Guid account));
        Assert.Equal(s_organization, organization);
        Assert.Equal(s_account, account);
        Assert.False(NotificationPayload.TryReadOutbound($"{s_organization}:{s_job}", out Guid organization1, out Guid a1));
        Assert.Equal(Guid.Empty, organization1);
        Assert.Equal(Guid.Empty, a1);
        Assert.False(NotificationPayload.TryReadOutbound($"{s_organization}:{s_job}:", out _, out _));
        Assert.False(NotificationPayload.TryReadOutbound($"{s_organization}:{s_job}:not-a-guid", out _, out _));
        Assert.True(NotificationPayload.TryReadOutbound($"{s_organization}::{s_account}", out _, out _));
        Assert.True(NotificationPayload.TryReadOutbound($"{s_organization}:{s_job}:{s_account}:extra", out _, out _));
    }

    [Theory]
    [MemberData(nameof(Payloads))]
    public void BothReaders_AgreeWithTheSplitReference(string payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        bool expectedOrganization = ReferenceOrganization(payload, out Guid referenceOrganization);
        Assert.Equal(expectedOrganization, NotificationPayload.TryReadOrganization(payload, out Guid organization));
        Assert.Equal(referenceOrganization, organization);

        bool expectedOut = ReferenceOutbound(payload, out Guid referenceOutOrganization, out Guid referenceAccount);
        Assert.Equal(expectedOut, NotificationPayload.TryReadOutbound(payload, out Guid outOrganization, out Guid account));
        Assert.Equal(referenceOutOrganization, outOrganization);
        Assert.Equal(referenceAccount, account);
    }

    [Fact]
    public void Parsing_DoesNotAllocate()
    {
        string valid = $"{s_organization}:{s_job}:{s_account}";
        string invalid = $"not-a-guid:{s_job}:nope";
        Run(valid, invalid);

        // The runtime can allocate once on this thread at any point. An allocation of the code under test
        // shows up in every measurement, so the smallest one is what the calls themselves allocate.
        long smallest = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                Run(valid, invalid);
            }

            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0L, smallest);
    }

    [Fact]
    public void Null_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => NotificationPayload.TryReadOrganization(null!, out _));
        _ = Assert.Throws<ArgumentNullException>(() => NotificationPayload.TryReadOutbound(null!, out _, out _));
    }

    private static void Run(string valid, string invalid)
    {
        _ = NotificationPayload.TryReadOrganization(valid, out _);
        _ = NotificationPayload.TryReadOrganization(invalid, out _);
        _ = NotificationPayload.TryReadOutbound(valid, out _, out _);
        _ = NotificationPayload.TryReadOutbound(invalid, out _, out _);
    }

    private static bool ReferenceOrganization(string payload, out Guid organization)
    {
        string[] parts = payload.Split(':');
        organization = Guid.Empty;
        return parts.Length >= 2 && Guid.TryParse(parts[0], CultureInfo.InvariantCulture, out organization);
    }

    private static bool ReferenceOutbound(string payload, out Guid organization, out Guid account)
    {
        string[] parts = payload.Split(':');
        organization = Guid.Empty;
        account = Guid.Empty;
        if (parts.Length >= 3
            && Guid.TryParse(parts[0], CultureInfo.InvariantCulture, out Guid parsedOrganization)
            && Guid.TryParse(parts[2], CultureInfo.InvariantCulture, out Guid a))
        {
            organization = parsedOrganization;
            account = a;
            return true;
        }

        return false;
    }
}
