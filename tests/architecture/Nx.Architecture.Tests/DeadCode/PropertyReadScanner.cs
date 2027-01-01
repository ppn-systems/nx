// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>
/// Finds properties that no compiled production code reads. It reads the IL, so a property that is only written is found,
/// a compiled XAML binding, a Razor view and a generated JSON context count as readers, and a test does not.
/// </summary>
internal static class PropertyReadScanner
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // Every other operand has four bytes; a switch has its own length.
    private static readonly Dictionary<OperandType, int> s_operandSizes = new()
    {
        [OperandType.InlineNone] = 0,
        [OperandType.ShortInlineBrTarget] = 1,
        [OperandType.ShortInlineI] = 1,
        [OperandType.ShortInlineVar] = 1,
        [OperandType.InlineVar] = 2,
        [OperandType.InlineI8] = 8,
        [OperandType.InlineR] = 8,
    };

    private static readonly Dictionary<short, OpCode> s_opCodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode)field.GetValue(null)!)
        .ToDictionary(static code => code.Value);

    /// <summary>Returns <c>Namespace.Type.Property</c> for each property of <paramref name="types"/> whose getter nothing in <paramref name="types"/> calls.</summary>
    public static IReadOnlyList<string> FindUnread(IReadOnlyCollection<Type> types, IReadOnlyDictionary<string, string> allowList, Func<Type, string, bool>? allowsByRule = null)
    {
        HashSet<string> allowed = AllowListKeys.Covered(allowList, types
            .Where(static t => !IsCompilerMade(t))
            .SelectMany(static t => t.GetProperties(Declared).Select(p => (t.Name + "." + p.Name, FullName(t, p.Name)))));

        HashSet<MethodKey> read = [];
        HashSet<string> literals = new(StringComparer.Ordinal);
        List<MethodBase> deconstructors = [];
        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(Declared).Concat<MethodBase>(type.GetConstructors(Declared)))
            {
                // A record's own printing and equality read every property; none of that is a use.
                if (method.Name == "Deconstruct" && method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                {
                    deconstructors.Add(method);
                }
                else if (!IsRecordPlumbing(type, method))
                {
                    AddCalls(method, read, literals);
                }
            }
        }

        // A positional record's deconstructor reads its properties only for the code that deconstructs it.
        foreach (MethodBase method in deconstructors.Where(m => read.Contains(Key(m))))
        {
            AddCalls(method, read, literals);
        }

        HashSet<Type> own = [.. types];
        Spread(types, own, read);

        List<string> unread = [];
        foreach (Type type in types)
        {
            if (IsCompilerMade(type) || type.IsSubclassOf(typeof(JsonSerializerContext)))
            {
                continue;
            }

            foreach (PropertyInfo property in type.GetProperties(Declared))
            {
                MethodInfo? getter = property.GetGetMethod(nonPublic: true);
                string name = FullName(type, property.Name);
                if (getter is not null
                    && !property.Name.Contains('.', StringComparison.Ordinal)
                    && property.Name != "EqualityContract"
                    && !property.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                    && !IsStyledProperty(type, property)
                    && !read.Contains(Key(getter))
                    && !(type.Name == "LocalizationService" && literals.Contains(property.Name))
                    && !allowed.Contains(name)
                    && allowsByRule?.Invoke(type, property.Name) != true)
                {
                    unread.Add(name);
                }
            }
        }

        unread.Sort(StringComparer.Ordinal);
        return unread;
    }

    private static string FullName(Type type, string property) => $"{type.FullName!.Replace('+', '.')}.{property}";

    // A read through an interface or a base type reads the implementation, and the other way round; what a
    // framework's interface or base type declares, the framework reads.
    private static void Spread(IReadOnlyCollection<Type> types, HashSet<Type> own, HashSet<MethodKey> read)
    {
        List<(MethodInfo Declaration, MethodInfo Body)> pairs = [];
        foreach (Type type in types)
        {
            foreach (MethodInfo method in type.GetMethods(Declared).Where(static m => m.IsVirtual))
            {
                MethodInfo root = method.GetBaseDefinition();
                if (root != method)
                {
                    pairs.Add((root, method));
                }
            }

            if (type.IsInterface)
            {
                continue;
            }

            foreach (Type contract in type.GetInterfaces())
            {
                InterfaceMapping map = type.GetInterfaceMap(contract);
                for (int i = 0; i < map.InterfaceMethods.Length; i++)
                {
                    if (map.TargetMethods[i] is { } body)
                    {
                        pairs.Add((map.InterfaceMethods[i], body));
                    }
                }
            }
        }

        bool added = true;
        while (added)
        {
            added = false;
            foreach ((MethodInfo declaration, MethodInfo body) in pairs)
            {
                if (!own.Contains(Definition(declaration.DeclaringType!)) || read.Contains(Key(declaration)))
                {
                    added |= read.Add(Key(body));
                }

                if (read.Contains(Key(body)) && own.Contains(Definition(declaration.DeclaringType!)))
                {
                    added |= read.Add(Key(declaration));
                }
            }
        }
    }

    private static Type Definition(Type type) => type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : type;

    private static MethodKey Key(MethodBase method) => new(method.Module, method.MetadataToken);

    private static bool IsCompilerMade(Type type)
        => type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || type.Name.Contains('<', StringComparison.Ordinal);

    private static bool IsRecordPlumbing(Type type, MethodBase method)
    {
        if (!method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
        {
            return false;
        }

        return method.Name is "PrintMembers" or "ToString" or "Equals" or "GetHashCode" or "<Clone>$"
            || (method is ConstructorInfo && method.GetParameters() is [{ } only] && only.ParameterType == type);
    }

    // The property system reads a styled or direct property through its field, not through the getter.
    private static bool IsStyledProperty(Type type, PropertyInfo property)
        => type.GetField(property.Name + "Property", Declared) is { IsStatic: true } field
            && field.FieldType.Namespace?.StartsWith("Avalonia", StringComparison.Ordinal) == true;

    private static void AddCalls(MethodBase method, HashSet<MethodKey> read, HashSet<string> literals)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            return;
        }

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null;
        Type[]? methodArguments = method is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericArguments() : null;

        for (int offset = 0; offset < il.Length;)
        {
            short value = il[offset++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | il[offset++]));
            }

            OpCode code = s_opCodes[value];
            // The nameof inside LocalizationService's own accessor is not a use of the string it names.
            if (code.OperandType == OperandType.InlineString
                && !(method.DeclaringType?.Name == "LocalizationService" && method.Name.StartsWith("get_", StringComparison.Ordinal)))
            {
                _ = literals.Add(method.Module.ResolveString(BitConverter.ToInt32(il, offset)));
            }

            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineTok)
            {
                int token = BitConverter.ToInt32(il, offset);
                if (method.Module.ResolveMember(token, typeArguments, methodArguments) is MethodInfo called)
                {
                    _ = read.Add(Key(called));
                }
            }

            offset += code.OperandType == OperandType.InlineSwitch
                ? 4 + (4 * BitConverter.ToInt32(il, offset))
                : s_operandSizes.GetValueOrDefault(code.OperandType, 4);
        }
    }

    private readonly record struct MethodKey(Module Module, int Token);
}
