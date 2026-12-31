// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Serialization;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

public sealed class WireDtoManifestGoldenTests
{
    [Fact]
    public void WireDtoManifest_MatchesCheckedInGoldenFile()
    {
        string goldenPath = Path.Combine(ContractReflection.FindContractsTestDir(), "wire-dto-manifest.v1.txt");

        Assert.True(File.Exists(goldenPath), $"Golden DTO manifest missing: {goldenPath}");

        string expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        string actual = BuildManifest();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void WireDtos_HaveContiguousSerializeOrdersAndNoUnmarkedProperties()
    {
        IReadOnlyList<Type> dtos = ContractReflection.GetWireDtos();
        Assert.NotEmpty(dtos);
        Assert.NotEmpty(ContractReflection.GetWireEnums());

        List<string> problems = [];
        foreach (Type dto in dtos)
        {
            List<int> orders = [];
            foreach (PropertyInfo prop in dto.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                SerializeOrderAttribute? orderAttr = prop.GetCustomAttribute<SerializeOrderAttribute>();
                if (orderAttr is not null)
                {
                    orders.Add(orderAttr.Order);
                }
                else if (prop.GetCustomAttribute<SerializeIgnoreAttribute>() is null)
                {
                    problems.Add($"{dto.FullName}.{prop.Name} has neither [SerializeOrder] nor [SerializeIgnore].");
                }
            }

            orders.Sort();
            if (!orders.SequenceEqual(Enumerable.Range(0, orders.Count)))
            {
                problems.Add($"{dto.FullName} orders are not exactly 0..{orders.Count - 1}: [{string.Join(",", orders)}].");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    private static string BuildManifest()
        => string.Join(
            "\n",
            ContractReflection.GetWireDtos()
                .Select(static t => $"{t.FullName} | {ContractReflection.DescribeFields(t)}")
                .Concat(ContractReflection.GetWireEnums()
                    .Select(static t => $"enum {t.FullName} : {Enum.GetUnderlyingType(t).Name} | {ContractReflection.DescribeEnum(t)}")));
}
