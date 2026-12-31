// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

/// <summary>
/// CI gate: every client-to-server <c>string</c> / <c>T[]</c> member must carry a wire bound constant
/// (<c>Max&lt;Property&gt;</c>) enforced by <c>IPacketValidatable.Validate</c>.
/// </summary>
public sealed class C2SBoundsTests
{
    // Number of lines in c2s-bounds.v1.txt (one per bounded field). Changing it requires a golden diff.
    private const int ExpectedBoundedFieldCount = 162;

    private const string UpdateGoldenVariable = "NX_WRITE_C2S_BOUNDS_GOLDEN";

    private enum FieldKind
    {
        Chars,
        Utf8Bytes,
        Array,
        Items,
        Container,
    }

    [Fact]
    public void C2SBounds_MatchesCheckedInGoldenFile()
    {
        string goldenPath = Path.Combine(ContractReflection.FindContractsTestDir(), "c2s-bounds.v1.txt");
        string actual = BuildBounds();

        if (Environment.GetEnvironmentVariable(UpdateGoldenVariable) == "1")
        {
            File.WriteAllText(goldenPath, actual + "\n");
        }

        Assert.True(File.Exists(goldenPath), $"Golden file missing: {goldenPath}");
        string expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EveryC2SStringOrArrayField_HasMaxConstNamedAfterProperty()
    {
        List<string> missing = FindMissingConsts(ContractReflection.GetC2SPackets());
        Assert.True(missing.Count == 0, "Missing wire bound constants: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryBoundedC2SPacket_ImplementsPacketValidatable()
    {
        List<string> offenders = [];
        foreach (Type packet in ContractReflection.GetC2SPackets())
        {
            if (CollectFields(packet).Any(static f => f.Kind != FieldKind.Container) && !typeof(IPacketValidatable).IsAssignableFrom(packet))
            {
                offenders.Add(packet.FullName!);
            }
        }

        Assert.True(offenders.Count == 0, "Bounded packets without IPacketValidatable: " + string.Join(", ", offenders));

        List<string> dtoOffenders = [];
        foreach (Type dto in CollectFields(null).Select(static f => f.Owner).Distinct())
        {
            if (!typeof(IPacket).IsAssignableFrom(dto) && dto.GetMethod("IsWithinBounds", BindingFlags.Public | BindingFlags.Instance) is null)
            {
                dtoOffenders.Add(dto.FullName!);
            }
        }

        Assert.True(dtoOffenders.Count == 0, "Bounded wire DTOs without IsWithinBounds: " + string.Join(", ", dtoOffenders));
    }

    [Fact]
    public void EveryBoundedField_AtMax_Validates_AtMaxPlusOne_Fails()
    {
        foreach (BoundedField field in CollectFields(null).Where(static f => f.Kind != FieldKind.Container))
        {
            foreach (Type packetType in field.Packets)
            {
                Assert.True(
                    Run(packetType, field, field.Max, itemLength: null, out string? atMaxReason),
                    $"{field.Name} at max must validate (reason: {atMaxReason}).");

                bool plusOne = Run(packetType, field, field.Max + 1, itemLength: null, out string? plusOneReason);
                Assert.False(plusOne, $"{field.Name} at max+1 must fail.");
                Assert.False(string.IsNullOrEmpty(plusOneReason), $"{field.Name} must report a failure reason.");

                if (field.Kind == FieldKind.Items)
                {
                    Assert.True(Run(packetType, field, 1, field.ItemMax, out string? itemOk), $"{field.Name} item at max must validate (reason: {itemOk}).");
                    Assert.False(Run(packetType, field, 1, field.ItemMax + 1, out string? itemFail), $"{field.Name} item at max+1 must fail.");
                    Assert.False(string.IsNullOrEmpty(itemFail));
                }
            }
        }
    }

    [Fact]
    public void EveryBoundedField_Null_Fails()
    {
        foreach (BoundedField field in CollectFields(null))
        {
            foreach (Type packetType in field.Packets)
            {
                object packet = BuildPacketWith(packetType, field, null);
                bool ok = Validate(packet, out string? reason);
                Assert.False(ok, $"{field.Name} set to null must fail validation.");
                Assert.False(string.IsNullOrEmpty(reason));
            }
        }
    }

    [Fact]
    public void DefaultConstructedPacket_Validates()
    {
        foreach (Type packetType in ContractReflection.GetC2SPackets().Where(static t => typeof(IPacketValidatable).IsAssignableFrom(t)))
        {
            object packet = Activator.CreateInstance(packetType)!;
            Assert.True(Validate(packet, out string? reason), $"{packetType.FullName} default instance must validate (reason: {reason}).");
        }
    }

    [Fact]
    public void UnsupportedCollectionShapes_Fail_UntilTestIsExtended()
    {
        List<string> unsupported = FindUnsupportedShapes(ContractReflection.GetC2SPackets());
        Assert.True(unsupported.Count == 0, "extend C2SBoundsTests before adding this shape: " + string.Join(", ", unsupported));
    }

    [Fact]
    public void NewC2SPacketWithUnboundedField_WouldFail_Canary()
    {
        List<string> missing = FindMissingConsts([typeof(CanaryUnboundedPacket)]);
        Assert.Contains(typeof(CanaryUnboundedPacket).FullName + ".Body", missing);
        Assert.Contains(typeof(CanaryUnboundedPacket).FullName + ".Ids", missing);

        Assert.Contains(typeof(CanaryListPacket).FullName + ".Values", FindUnsupportedShapes([typeof(CanaryListPacket)]));
    }

    [Fact]
    public void BoundedFieldCount_Equals_InventorySize()
        => Assert.Equal(ExpectedBoundedFieldCount, BuildBounds().Split('\n').Length);

    // ---- enumeration -------------------------------------------------------------------------

    private static string BuildBounds()
        => string.Join(
            "\n",
            CollectFields(null)
                .Where(static f => f.Kind != FieldKind.Container)
                .Select(static f => f.Describe())
                .OrderBy(static l => l, StringComparer.Ordinal));

    private static List<string> FindMissingConsts(IEnumerable<Type> roots)
    {
        List<string> missing = [];
        foreach (Type root in roots)
        {
            WalkMissing(root, [], missing);
        }

        return missing;
    }

    private static void WalkMissing(Type type, HashSet<Type> seen, List<string> missing)
    {
        if (!seen.Add(type))
        {
            return;
        }

        foreach (PropertyInfo prop in WireProperties(type))
        {
            Type propType = prop.PropertyType;
            if (propType == typeof(string))
            {
                if (FindConst(type, prop.Name, byteMeasured: true) is null && FindConst(type, prop.Name, byteMeasured: false) is null)
                {
                    missing.Add($"{type.FullName}.{prop.Name}");
                }

                continue;
            }

            if (propType.IsArray && propType != typeof(byte[]))
            {
                Type element = propType.GetElementType()!;
                if (FindConst(type, prop.Name, byteMeasured: false) is null)
                {
                    missing.Add($"{type.FullName}.{prop.Name}");
                }

                if (element == typeof(string) && type.GetField($"Max{prop.Name}ItemLength", BindingFlags.Public | BindingFlags.Static) is null)
                {
                    missing.Add($"{type.FullName}.{prop.Name}ItemLength");
                }

                if (IsWireDto(element))
                {
                    WalkMissing(element, seen, missing);
                }

                continue;
            }

            if (IsWireDto(propType))
            {
                WalkMissing(propType, seen, missing);
            }
        }
    }

    private static List<string> FindUnsupportedShapes(IEnumerable<Type> roots)
    {
        List<string> unsupported = [];
        HashSet<Type> seen = [];
        Queue<Type> queue = new(roots);
        while (queue.Count > 0)
        {
            Type type = queue.Dequeue();
            if (!seen.Add(type))
            {
                continue;
            }

            foreach (PropertyInfo prop in WireProperties(type))
            {
                Type propType = prop.PropertyType;
                if (propType == typeof(byte[]) || (propType.IsGenericType && Nullable.GetUnderlyingType(propType) is null))
                {
                    unsupported.Add($"{type.FullName}.{prop.Name}");
                    continue;
                }

                Type target = propType.IsArray ? propType.GetElementType()! : propType;
                if (IsWireDto(target))
                {
                    queue.Enqueue(target);
                }
            }
        }

        return unsupported;
    }

    private static IEnumerable<PropertyInfo> WireProperties(Type type)
        => type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(static p => p.GetCustomAttribute<SerializeOrderAttribute>() is not null)
            .OrderBy(static p => p.GetCustomAttribute<SerializeOrderAttribute>()!.Order);

    private static bool IsWireDto(Type type)
        => type.IsClass && type != typeof(string) && !typeof(IPacket).IsAssignableFrom(type) && type.GetCustomAttribute<SerializePackableAttribute>() is not null;

    private static FieldInfo? FindConst(Type type, string property, bool byteMeasured)
        => type.GetField(byteMeasured ? $"Max{property}Utf8Bytes" : $"Max{property}", BindingFlags.Public | BindingFlags.Static);

    private static List<BoundedField> CollectFields(Type? onlyPacket)
    {
        Dictionary<string, BoundedField> byName = new(StringComparer.Ordinal);
        IEnumerable<Type> packets = onlyPacket is null ? ContractReflection.GetC2SPackets() : [onlyPacket];
        foreach (Type packet in packets)
        {
            Collect(packet, packet, [], byName, []);
        }

        return [.. byName.Values.OrderBy(static f => f.Name, StringComparer.Ordinal)];
    }

    private static void Collect(Type packet, Type owner, List<PropertyInfo> path, Dictionary<string, BoundedField> byName, HashSet<Type> chain)
    {
        if (!chain.Add(owner))
        {
            return;
        }

        foreach (PropertyInfo prop in WireProperties(owner))
        {
            Type propType = prop.PropertyType;
            List<PropertyInfo> next = [.. path, prop];

            if (propType == typeof(string))
            {
                FieldInfo? bytes = FindConst(owner, prop.Name, byteMeasured: true);
                FieldInfo? chars = FindConst(owner, prop.Name, byteMeasured: false);
                FieldInfo? constant = bytes ?? chars;
                if (constant is not null)
                {
                    Add(byName, new BoundedField(owner, prop, packet, next, bytes is not null ? FieldKind.Utf8Bytes : FieldKind.Chars, (int)constant.GetRawConstantValue()!, 0));
                }
            }
            else if (propType.IsArray && propType != typeof(byte[]))
            {
                Type element = propType.GetElementType()!;
                FieldInfo? constant = FindConst(owner, prop.Name, byteMeasured: false);
                if (constant is not null)
                {
                    FieldInfo? itemConst = owner.GetField($"Max{prop.Name}ItemLength", BindingFlags.Public | BindingFlags.Static);
                    bool items = element == typeof(string) && itemConst is not null;
                    Add(byName, new BoundedField(owner, prop, packet, next, items ? FieldKind.Items : FieldKind.Array, (int)constant.GetRawConstantValue()!, items ? (int)itemConst!.GetRawConstantValue()! : 0));
                }

                if (IsWireDto(element))
                {
                    Add(byName, new BoundedField(owner, prop, packet, next, FieldKind.Container, 0, 0));
                    Collect(packet, element, next, byName, chain);
                }
            }
            else if (IsWireDto(propType))
            {
                Add(byName, new BoundedField(owner, prop, packet, next, FieldKind.Container, 0, 0));
                Collect(packet, propType, next, byName, chain);
            }
        }

        _ = chain.Remove(owner);
    }

    private static void Add(Dictionary<string, BoundedField> byName, BoundedField field)
    {
        string key = field.Name + "#" + field.Kind + "#" + field.Packet.FullName;
        if (field.Kind != FieldKind.Container && byName.Values.FirstOrDefault(f => f.Name == field.Name && f.Kind == field.Kind) is { } existing)
        {
            existing.Packets.Add(field.Packet);
            existing.Paths[field.Packet] = field.Path;
            return;
        }

        if (field.Kind == FieldKind.Container && byName.Values.FirstOrDefault(f => f.Name == field.Name && f.Kind == FieldKind.Container) is { } existingContainer)
        {
            existingContainer.Packets.Add(field.Packet);
            existingContainer.Paths[field.Packet] = field.Path;
            return;
        }

        byName[key] = field;
    }

    // ---- instance building ------------------------------------------------------------------

    private static bool Run(Type packetType, BoundedField field, int size, int? itemLength, out string? reason)
    {
        object packet = BuildPacketWith(packetType, field, MakeLeaf(field, size, itemLength));
        return Validate(packet, out reason);
    }

    private static object MakeLeaf(BoundedField field, int size, int? itemLength)
    {
        Type type = field.Property.PropertyType;
        if (type == typeof(string))
        {
            return new string('a', size);
        }

        Type element = type.GetElementType()!;
        if (element == typeof(string))
        {
            string[] items = new string[size];
            Array.Fill(items, itemLength is int length ? new string('a', length) : "a");
            return items;
        }

        Array array = Array.CreateInstance(element, size);
        if (element.IsClass)
        {
            for (int i = 0; i < size; i++)
            {
                array.SetValue(Activator.CreateInstance(element), i);
            }
        }

        return array;
    }

    private static object BuildPacketWith(Type packetType, BoundedField field, object? leaf)
    {
        object root = Activator.CreateInstance(packetType)!;
        List<PropertyInfo> path = field.Paths[packetType];
        object current = root;
        for (int i = 0; i < path.Count - 1; i++)
        {
            PropertyInfo step = path[i];
            object child;
            if (step.PropertyType.IsArray)
            {
                Type element = step.PropertyType.GetElementType()!;
                child = Activator.CreateInstance(element)!;
                Array array = Array.CreateInstance(element, 1);
                array.SetValue(child, 0);
                step.SetValue(current, array);
            }
            else
            {
                child = Activator.CreateInstance(step.PropertyType)!;
                step.SetValue(current, child);
            }

            current = child;
        }

        path[^1].SetValue(current, leaf);
        return root;
    }

    private static bool Validate(object packet, out string? reason)
    {
        object?[] args = [null];
        bool ok = (bool)typeof(IPacketValidatable).GetMethod(nameof(IPacketValidatable.Validate))!.Invoke(packet, args)!;
        reason = (string?)args[0];
        return ok;
    }

    // ---- model --------------------------------------------------------------------------------

    private sealed class BoundedField
    {
        public BoundedField(Type owner, PropertyInfo property, Type packet, List<PropertyInfo> path, FieldKind kind, int max, int itemMax)
        {
            this.Owner = owner;
            this.Property = property;
            this.Kind = kind;
            this.Max = max;
            this.ItemMax = itemMax;
            this.Packet = packet;
            this.Path = path;
            this.Packets = [packet];
            this.Paths = new Dictionary<Type, List<PropertyInfo>> { [packet] = path };
        }

        public Type Owner { get; }

        public PropertyInfo Property { get; }

        public FieldKind Kind { get; }

        public int Max { get; }

        public int ItemMax { get; }

        public Type Packet { get; }

        public List<PropertyInfo> Path { get; }

        public List<Type> Packets { get; }

        public Dictionary<Type, List<PropertyInfo>> Paths { get; }

        public string Name => $"{this.Owner.FullName}.{this.Property.Name}";

        public string Describe()
        {
            string kind = this.Kind switch
            {
                FieldKind.Utf8Bytes => "utf8bytes",
                FieldKind.Chars => "chars",
                FieldKind.Array => "array",
                FieldKind.Items => "items",
                FieldKind.Container => "container",
                _ => throw new InvalidOperationException("Unknown field kind."),
            };

            return this.Kind == FieldKind.Items
                ? $"{this.Name} | {kind} | const={this.Max} | itemConst={this.ItemMax}"
                : $"{this.Name} | {kind} | const={this.Max}";
        }
    }

    // Test-only fakes: their namespace has no ".C2S" segment, so the real enumeration never sees them.
    private abstract class CanaryUnboundedPacket
    {
        [SerializeOrder(0)]
        public string Body { get; set; } = string.Empty;

        [SerializeOrder(1)]
        public Guid[] Ids { get; set; } = [];
    }

    private abstract class CanaryListPacket
    {
        [SerializeOrder(0)]
        public List<Guid> Values { get; set; } = [];
    }
}
