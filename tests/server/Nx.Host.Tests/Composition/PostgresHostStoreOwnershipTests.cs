// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Nx.Host.Composition;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>
/// Every store has one owner. This counts, in the compiled code of the host and of the store bundles it composes, how often
/// each PostgreSQL store class is built: every construction, once for each place that calls the method it stands in.
/// </summary>
public sealed class PostgresHostStoreOwnershipTests
{
    // Classes that are no store. A listener holds one connection and one subscription, so each worker that listens has its
    // own; the data source options are settings, built with their default.
    private static readonly string[] s_notStores = ["PostgresNotificationListener", "PostgresDataSourceOptions"];

    private static readonly Dictionary<short, OpCode> s_opCodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    [Fact]
    public void EveryStoreClass_IsBuiltOnce()
    {
        Assembly infrastructure = typeof(PostgresDataSourceFactory).Assembly;
        List<(MethodBase Caller, MethodBase Callee)> calls = [.. new[] { typeof(HostServices).Assembly, infrastructure }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(Methods)
            .SelectMany(caller => Callees(caller).Select(callee => (caller, callee)))];
        ILookup<(Module, int), MethodBase> callers = calls.ToLookup(call => Key(call.Callee), call => call.Caller);

        Dictionary<string, int> builds = calls
            .Where(call => call.Callee is ConstructorInfo
                && call.Callee.DeclaringType!.Assembly == infrastructure
                && call.Callee.DeclaringType.Name.StartsWith("Postgres", StringComparison.Ordinal)
                && !s_notStores.Contains(call.Callee.DeclaringType.Name))
            .GroupBy(call => call.Callee.DeclaringType!.Name, StringComparer.Ordinal)
            .ToDictionary(store => store.Key, store => store.Sum(call => Runs(call.Caller, callers, [])), StringComparer.Ordinal);

        // Guards the count itself: a store of a bundle and a store the host composition names.
        Assert.Contains("PostgresAuditLogWriter", builds.Keys);
        Assert.Contains("PostgresStaffFileStore", builds.Keys);
        string[] twice = [.. builds.Where(b => b.Value > 1).OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => $"{b.Key}: {b.Value} times")];
        Assert.True(
            twice.Length == 0,
            "Build each store once, in PostgresStores or one of its bundles, and pass it on: " + string.Join(", ", twice));
    }

    // How often a method runs while the host is composed: the sum over the places that call it, or once for an entry point.
    private static int Runs(MethodBase method, ILookup<(Module, int), MethodBase> callers, HashSet<(Module, int)> path)
    {
        if (!path.Add(Key(method)))
        {
            return 0;
        }

        int runs = callers[Key(method)].Sum(caller => Runs(caller, callers, path));
        _ = path.Remove(Key(method));
        return Math.Max(runs, 1);
    }

    private static int OperandSize(OperandType operand)
    {
        if (operand is OperandType.InlineNone)
        {
            return 0;
        }

        if (operand is OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar)
        {
            return 1;
        }

        if (operand is OperandType.InlineVar)
        {
            return 2;
        }

        return operand is OperandType.InlineI8 or OperandType.InlineR ? 8 : 4;
    }

    private static (Module, int) Key(MethodBase method) => (method.Module, method.MetadataToken);

    private static IEnumerable<MethodBase> Methods(Type type)
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All));
    }

    // Every method the body calls, constructs or takes as a delegate; for an async method, its state machine too.
    private static IEnumerable<MethodBase> Callees(MethodBase method)
    {
        if (method.GetCustomAttribute<AsyncStateMachineAttribute>() is { } machine)
        {
            yield return machine.StateMachineType.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic)!;
        }

        byte[] body = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } generic ? generic.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int at = 0;
        while (at < body.Length)
        {
            short value = body[at++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | body[at++]));
            }

            OpCode code = s_opCodes[value];
            if (code.OperandType == OperandType.InlineMethod)
            {
                yield return method.Module.ResolveMethod(BitConverter.ToInt32(body, at), typeArguments, methodArguments)!;
            }

            // A switch carries its count and then as many targets.
            at += code.OperandType == OperandType.InlineSwitch ? 4 + (4 * BitConverter.ToInt32(body, at)) : OperandSize(code.OperandType);
        }
    }
}
