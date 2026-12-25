// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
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
    public void ConversationWire_CarriesNoPhoneOrProviderProperty()
    {
        string[] names = [.. typeof(ConversationWire).GetProperties().Select(static p => p.Name)];

        Assert.NotEmpty(names);
        Assert.DoesNotContain(names, static n => n.Contains("Phone", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Uid", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Provider", StringComparison.OrdinalIgnoreCase));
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
            .Where(static t => t.IsAbstract && t.IsSealed && !DeclaresOnlyConstants(t))
            .Select(static t => t.Name)
            .Order(StringComparer.Ordinal)];

        // A class of constants holds no logic. ChannelCapabilitiesTable is a pure data table with lookups and no I/O.
        Assert.Equal([nameof(ChannelCapabilitiesTable)], staticClasses);
    }

    [Theory]
    [InlineData(typeof(OnlyConstants), true)]
    [InlineData(typeof(WithAMethod), false)]
    [InlineData(typeof(WithAStaticField), false)]
    [InlineData(typeof(WithAProperty), false)]
    [InlineData(typeof(WithANestedType), false)]
    public void OnlyAClassOfConstants_NeedsNoEntry(Type type, bool constantsOnly)
    {
        ArgumentNullException.ThrowIfNull(type);
        Assert.Equal(constantsOnly, DeclaresOnlyConstants(type));
    }

    private static bool DeclaresOnlyConstants(Type type)
        => type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .All(static m => m is FieldInfo { IsLiteral: true });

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

    private static class OnlyConstants
    {
        public const string Word = "word";
    }

    private static class WithAMethod
    {
        public const string Word = "word";

        public static string Read() => Word;
    }

    private static class WithAStaticField
    {
        public static readonly string Word = "word";
    }

    private static class WithAProperty
    {
        public static string Word => "word";
    }

    private static class WithANestedType
    {
        public static class Inner
        {
        }
    }
}
