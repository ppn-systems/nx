// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Immutable;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Avalonia.Headless;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// An async body handed to the headless session is awaited only when it returns a value. Without one the compiler picks
/// <c>Dispatch&lt;Task&gt;</c>, which returns at the body's first pause, and an assertion after it is lost.
/// </summary>
public sealed class HeadlessDispatchGuardTests
{
    [Fact]
    public void NoBodyIsDispatchedAsATaskNobodyAwaits()
    {
        string[] results = [.. DispatchResultTypes(typeof(HeadlessDispatchGuardTests).Assembly.Location)];

        // The bodies that are awaited are found, so the scan sees the calls.
        Assert.Contains("Boolean", results);
        Assert.False(
            results.Contains("Task"),
            "A test passes an async body without a result to HeadlessUnitTestSession.Dispatch. End it with 'return true;'.");
    }

    // The type argument of every Dispatch<T> the assembly calls, read from its metadata.
    private static List<string> DispatchResultTypes(string assembly)
    {
        using FileStream file = File.OpenRead(assembly);
        using PEReader pe = new(file);
        MetadataReader metadata = pe.GetMetadataReader();
        List<string> results = [];
        for (int row = 1; row <= metadata.GetTableRowCount(TableIndex.MethodSpec); row++)
        {
            MethodSpecification spec = metadata.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row));
            if (spec.Method.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            MemberReference method = metadata.GetMemberReference((MemberReferenceHandle)spec.Method);
            if (method.Parent.Kind == HandleKind.TypeReference
                && metadata.StringComparer.Equals(method.Name, nameof(HeadlessUnitTestSession.Dispatch))
                && metadata.StringComparer.Equals(metadata.GetTypeReference((TypeReferenceHandle)method.Parent).Name, nameof(HeadlessUnitTestSession)))
            {
                results.AddRange(spec.DecodeSignature(new TypeNames(), null));
            }
        }

        return results;
    }

    private sealed class TypeNames : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            => reader.GetString(reader.GetTypeDefinition(handle).Name);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            => reader.GetString(reader.GetTypeReference(handle).Name);

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType;

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[]";

        public string GetByReferenceType(string elementType) => elementType;

        public string GetPointerType(string elementType) => elementType;

        public string GetPinnedType(string elementType) => elementType;

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

        public string GetGenericMethodParameter(object? genericContext, int index) => "!!";

        public string GetGenericTypeParameter(object? genericContext, int index) => "!";

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }
}
