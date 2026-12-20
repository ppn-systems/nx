// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OmnichannelContractHygieneTests
{
    private static readonly Assembly s_contractsAssembly = typeof(OmnichannelOpCode).Assembly;

    [Fact]
    public void NoOmnichannelContractTypeHasOmniPrefix()
    {
        string[] offenders = [.. s_contractsAssembly
            .GetExportedTypes()
            .Where(static t => t.Namespace is not null
                && (t.Namespace == "Nx.Contracts.Omnichannel"
                    || t.Namespace == "Nx.Contracts.Omnichannel.C2S"
                    || t.Namespace == "Nx.Contracts.Omnichannel.S2C"))
            .Select(static t => t.Name)
            .Where(static n => n != nameof(OmnichannelOpCode) && n.Contains("Omni", StringComparison.Ordinal))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void DeliveryState_PartiallySent_HasWireValue4AndKeepsExistingValues()
    {
        Assert.Equal((byte)4, (byte)DeliveryState.PartiallySent);
        Assert.Equal((byte)2, (byte)DeliveryState.Sent);
        Assert.Equal((byte)3, (byte)DeliveryState.Failed);
    }

    [Fact]
    public void OmnichannelContractsHaveNoLogicClasses()
    {
        string[] staticClasses = [.. s_contractsAssembly
            .GetExportedTypes()
            .Where(static t => t.IsAbstract && t.IsSealed)
            .Select(static t => t.Name)
            .Order(StringComparer.Ordinal)];

        // ChannelAttachmentCapabilities and ChannelCapabilitiesTable are pure data tables with lookups and no I/O.
        Assert.Equal([nameof(ChannelAttachmentCapabilities), nameof(ChannelCapabilitiesTable), nameof(OmnichannelOpCode)], staticClasses);
    }

    [Fact]
    public void CapabilityTypes_ReferenceNoTaskTypes()
    {
        Type[] types = [typeof(ChannelCapabilitiesTable), typeof(ChannelCapabilities), typeof(RecallCapability), typeof(ChannelAttachmentCapabilities)];
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (Type type in types)
        {
            foreach (MethodBase member in type.GetMembers(All).OfType<MethodBase>())
            {
                List<Type> used = [.. member.GetParameters().Select(static p => p.ParameterType)];
                if (member is MethodInfo method)
                {
                    used.Add(method.ReturnType);
                }

                Assert.DoesNotContain(used, static t => t == typeof(Task) || t == typeof(ValueTask) || (t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(Task<>) || t.GetGenericTypeDefinition() == typeof(ValueTask<>))));
            }
        }
    }
}
