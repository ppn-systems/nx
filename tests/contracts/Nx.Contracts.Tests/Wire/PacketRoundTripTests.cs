// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

public sealed class PacketRoundTripTests
{
    private const int MaxDepth = 4;

    private delegate IPacket DeserializeSpan(ReadOnlySpan<byte> data);

    [Fact]
    public void AllPackets_RoundTripThroughSerializeAndDeserialize_PreserveEveryProperty()
    {
        IReadOnlyList<Type> packets = ContractReflection.GetPackets();
        Assert.NotEmpty(packets);

        foreach (Type packet in packets)
        {
            object original = Activator.CreateInstance(packet)!;
            try
            {
                Fill(original, packet.FullName!, 0);

                byte[] bytes = (byte[])Invoke(original, "Serialize");
                DeserializeSpan deserialize = FindDeserialize(packet);
                object copy = deserialize(bytes);
                try
                {
                    AssertSame(original, copy, packet.FullName!);
                    Assert.Equal(bytes, (byte[])Invoke(copy, "Serialize"));
                }
                finally
                {
                    (copy as IDisposable)?.Dispose();
                }
            }
            finally
            {
                (original as IDisposable)?.Dispose();
            }
        }
    }

    [Fact]
    public void EveryContractArea_ContributesRoundTrippedPackets()
    {
        string[] areas = ["Common", "Identity", "Chat", "Omnichannel", "Storage"];
        IReadOnlyList<Type> packets = ContractReflection.GetPackets();

        foreach (string area in areas)
        {
            string prefix = $"Nx.Contracts.{area}.";
            Assert.True(
                packets.Any(t => t.FullName!.StartsWith(prefix, StringComparison.Ordinal)),
                $"No packets found for contract area {area}.");
        }
    }

    [Fact]
    public void Fillers_CoverEveryWireDto()
    {
        IReadOnlyList<Type> dtos = ContractReflection.GetWireDtos();
        Assert.NotEmpty(dtos);

        foreach (Type dto in dtos)
        {
            object a = CreateDto(dto);
            object b = CreateDto(dto);
            Fill(a, dto.FullName!, 0);
            Fill(b, dto.FullName!, 0);
            AssertSame(a, b, dto.FullName!);
        }
    }

    private static DeserializeSpan FindDeserialize(Type packet)
    {
        MethodInfo? method = packet.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .FirstOrDefault(m => m.Name == "Deserialize"
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(ReadOnlySpan<byte>)
                && packet.IsAssignableFrom(m.ReturnType));
        Assert.True(method is not null, $"{packet.FullName} has no static Deserialize(ReadOnlySpan<byte>).");
        return method.CreateDelegate<DeserializeSpan>();
    }

    private static object Invoke(object target, string name)
        => target.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)!.Invoke(target, null)!;

    private static object CreateDto(Type type)
        => type.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)?.Invoke(null, null)
           ?? Activator.CreateInstance(type)!;

    private static IEnumerable<PropertyInfo> Orderable(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(static p => p.GetCustomAttribute<SerializeOrderAttribute>() is not null)
            .OrderBy(static p => p.GetCustomAttribute<SerializeOrderAttribute>()!.Order);

    private static void Fill(object target, string path, int depth)
    {
        foreach (PropertyInfo prop in Orderable(target.GetType()))
        {
            int order = prop.GetCustomAttribute<SerializeOrderAttribute>()!.Order;
            prop.SetValue(target, Make(prop.PropertyType, order, $"{path}.{prop.Name}", depth));
        }
    }

    private static object? Make(Type type, int order, string path, int depth)
    {
        if (type == typeof(Guid))
        {
            return new Guid($"01930000-0000-7000-8000-{order + 1:D12}");
        }

        if (type == typeof(string))
        {
            return $"s{order}";
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type.IsEnum)
        {
            Array values = Enum.GetValues(type);
            object? pick = null;
            foreach (object v in values)
            {
                if (Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture) != 0)
                {
                    pick = v;
                    break;
                }
            }

            return pick ?? values.GetValue(0);
        }

        if (type == typeof(byte[]))
        {
            return new byte[] { 1, 2, 3 };
        }

        if (type.IsArray)
        {
            Type element = type.GetElementType()!;
            Array arr = Array.CreateInstance(element, 2);
            for (int i = 0; i < 2; i++)
            {
                arr.SetValue(Make(element, order + i, $"{path}[{i}]", depth), i);
            }

            return arr;
        }

        Type? numeric = Nullable.GetUnderlyingType(type) ?? type;
        if (numeric == typeof(byte) || numeric == typeof(sbyte) || numeric == typeof(short) || numeric == typeof(ushort)
            || numeric == typeof(int) || numeric == typeof(uint) || numeric == typeof(long) || numeric == typeof(ulong))
        {
            return Convert.ChangeType(order + 1, numeric, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (numeric == typeof(float))
        {
            return (float)(order + 1);
        }

        if (numeric == typeof(double))
        {
            return (double)(order + 1);
        }

        if (numeric == typeof(DateTime))
        {
            return new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        }

        if (numeric == typeof(DateTimeOffset))
        {
            return new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        }

        if (numeric == typeof(TimeSpan))
        {
            return TimeSpan.FromSeconds(order + 1);
        }

        if (ContractReflection.IsWireDto(type) && depth < MaxDepth)
        {
            object dto = CreateDto(type);
            Fill(dto, path, depth + 1);
            return dto;
        }

        throw new InvalidOperationException($"Round-trip filler does not support {path} of CLR type {type.FullName}; add an explicit case.");
    }

    private static void AssertSame(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && actual is null, $"{path}: null mismatch.");
            return;
        }

        Type type = expected.GetType();
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum || type == typeof(Guid)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan))
        {
            Assert.True(expected.Equals(actual), $"{path}: expected '{expected}' but was '{actual}'.");
            return;
        }

        if (expected is IEnumerable ea && actual is IEnumerable aa)
        {
            object[] el = [.. ea.Cast<object>()];
            object[] al = [.. aa.Cast<object>()];
            Assert.True(el.Length == al.Length, $"{path}: length {el.Length} vs {al.Length}.");
            for (int i = 0; i < el.Length; i++)
            {
                AssertSame(el[i], al[i], $"{path}[{i}]");
            }

            return;
        }

        foreach (PropertyInfo prop in Orderable(type))
        {
            AssertSame(prop.GetValue(expected), prop.GetValue(actual), $"{path}.{prop.Name}");
        }
    }
}
