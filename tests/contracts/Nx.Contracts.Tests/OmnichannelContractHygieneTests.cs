// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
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
            .Select(static t => t.Name)
            .Where(static n => n != nameof(OmnichannelOpCode) && n.Contains("Omni", StringComparison.Ordinal))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void OmnichannelContracts_NamespaceMatchesFeatureLayout()
    {
        const string Root = "Nx.Contracts.Omnichannel";
        Type[] exported = s_contractsAssembly.GetExportedTypes();

        string[] atRoot = [.. exported.Where(static t => t.Namespace == Root).Select(static t => t.Name).Order(StringComparer.Ordinal)];
        Assert.Equal([nameof(ChannelKind), nameof(OmnichannelOpCode)], atRoot);

        Type[] packets = [.. ContractReflection.GetPackets().Where(static t => t.Assembly == s_contractsAssembly)];
        Assert.NotEmpty(packets);
        Assert.All(packets, static t =>
        {
            string[] segments = t.Namespace!.Split('.');
            Assert.True(
                segments.Length == 5 && segments[^1] is "C2S" or "S2C",
                $"{t.FullName} is not in {Root}.<Feature>.C2S or .S2C.");
        });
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

        // ChannelCapabilitiesTable is a pure data table with lookups and no I/O.
        Assert.Equal([nameof(ChannelCapabilitiesTable), nameof(OmnichannelOpCode)], staticClasses);
    }

    [Fact]
    public void CapabilityTypes_ReferenceNoTaskTypes()
    {
        Type[] types = [typeof(ChannelCapabilitiesTable), typeof(ChannelCapabilities), typeof(RecallCapability)];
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
