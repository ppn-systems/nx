// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Nx.Shell.Platform.Protection;

/// <summary>What a search that unlocks nothing and loads no secret answered.</summary>
internal enum SecretItemSearch
{
    /// <summary>The search ran and no collection, locked or not, holds the item.</summary>
    Nothing,

    /// <summary>A collection holds the item.</summary>
    Found,

    /// <summary>The Secret Service reported an error.</summary>
    Failed,
}

/// <summary>One attribute slot of a <c>SecretSchema</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SecretSchemaAttribute
{
    /// <summary>The attribute name (UTF-8, NUL-terminated) or <c>0</c> for the terminator.</summary>
    public nint Name;

    /// <summary>The attribute type (0 = string).</summary>
    public int Type;
}

/// <summary>The fixed 32-slot attribute array of a <c>SecretSchema</c>.</summary>
[InlineArray(32)]
internal struct SecretSchemaAttributes
{
#pragma warning disable IDE0051, CA1823 // Required by InlineArray.
    private SecretSchemaAttribute _element0;
#pragma warning restore IDE0051, CA1823
}

/// <summary>The blittable <c>SecretSchema</c> struct of libsecret.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SecretSchema
{
    /// <summary>The schema name (UTF-8, NUL-terminated).</summary>
    public nint Name;

    /// <summary>The flags (<c>SECRET_SCHEMA_NONE</c> = 0).</summary>
    public int Flags;

    /// <summary>The attribute slots.</summary>
    public SecretSchemaAttributes Attributes;

    /// <summary>Reserved.</summary>
    public int Reserved;

    /// <summary>Reserved.</summary>
    public nint Reserved1;

    /// <summary>Reserved.</summary>
    public nint Reserved2;

    /// <summary>Reserved.</summary>
    public nint Reserved3;

    /// <summary>Reserved.</summary>
    public nint Reserved4;

    /// <summary>Reserved.</summary>
    public nint Reserved5;

    /// <summary>Reserved.</summary>
    public nint Reserved6;

    /// <summary>Reserved.</summary>
    public nint Reserved7;
}

/// <summary>
/// Source-generated P/Invoke surface for the Secret Service through <c>libsecret-1.so.0</c> and <c>libglib-2.0.so.0</c>.
/// Only the non-variadic entry points are used (C varargs cannot be marshalled portably). The libraries are probed with
/// <see cref="NativeLibrary.TryLoad(string, out nint)"/> so a runner without them reports "unavailable" instead of throwing.
/// Nothing here is logged; secrets are zeroed after use.
/// </summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class LibsecretNative
{
    internal const string SchemaName = "com.ppnsystems.nx.SecretWrap";
    internal const string AttributeName = "purpose";
    private const string SecretLibrary = "libsecret-1.so.0";
    private const string GlibLibrary = "libglib-2.0.so.0";
    private const string GobjectLibrary = "libgobject-2.0.so.0";

    [LibraryImport(SecretLibrary, EntryPoint = "secret_password_storev_sync")]
    private static partial int StoreSync(SecretSchema* schema, nint attributes, byte* collection, byte* label, byte* password, nint cancellable, nint* error);

    [LibraryImport(SecretLibrary, EntryPoint = "secret_password_lookupv_sync")]
    private static partial nint LookupSync(SecretSchema* schema, nint attributes, nint cancellable, nint* error);

    [LibraryImport(SecretLibrary, EntryPoint = "secret_password_searchv_sync")]
    private static partial nint SearchSync(SecretSchema* schema, nint attributes, int flags, nint cancellable, nint* error);

    [LibraryImport(GlibLibrary, EntryPoint = "g_list_free_full")]
    private static partial void ListFreeFull(nint list, nint freeElement);

    [LibraryImport(SecretLibrary, EntryPoint = "secret_password_free")]
    private static partial void PasswordFree(nint password);

    [LibraryImport(GlibLibrary, EntryPoint = "g_hash_table_new")]
    private static partial nint HashTableNew(nint hashFunc, nint equalFunc);

    [LibraryImport(GlibLibrary, EntryPoint = "g_hash_table_insert")]
    private static partial int HashTableInsert(nint table, nint key, nint value);

    [LibraryImport(GlibLibrary, EntryPoint = "g_hash_table_unref")]
    private static partial void HashTableUnref(nint table);

    [LibraryImport(GlibLibrary, EntryPoint = "g_error_free")]
    private static partial void ErrorFree(nint error);

    /// <summary>Returns <see langword="true"/> when both libraries load and a lookup returns without a <c>GError</c> (a missing session bus or keyring returns one).</summary>
    /// <returns>Whether the Secret Service is usable now.</returns>
    internal static bool IsAvailable()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            if (!NativeLibrary.TryLoad(SecretLibrary, out _) || !NativeLibrary.TryLoad(GlibLibrary, out _))
            {
                return false;
            }

            byte[]? found = Lookup("availability-probe", out bool failed);
            if (found is not null)
            {
                CryptographicOperations.ZeroMemory(found);
            }

            return !failed;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>Looks up the password stored for <paramref name="purpose"/>.</summary>
    /// <param name="purpose">The <c>purpose</c> attribute value.</param>
    /// <param name="failed"><see langword="true"/> when the Secret Service reported an error (not the same as "not found").</param>
    /// <returns>The password UTF-8 bytes (caller zeroes), or <see langword="null"/> when none is stored or the call failed.</returns>
    internal static byte[]? Lookup(string purpose, out bool failed)
    {
        nint schemaName = Utf8(SchemaName);
        nint attributeName = Utf8(AttributeName);
        nint attributeValue = Utf8(purpose);
        nint table = 0;
        nint error = 0;
        try
        {
            SecretSchema schema = NewSchema(schemaName, attributeName);
            table = NewAttributeTable(attributeName, attributeValue);
            nint password = LookupSync(&schema, table, 0, &error);
            if (error != 0)
            {
                failed = true;
                return null;
            }

            failed = false;
            if (password == 0)
            {
                return null;
            }

            try
            {
                int length = 0;
                while (((byte*)password)[length] != 0)
                {
                    length++;
                }

                byte[] copy = new byte[length];
                new ReadOnlySpan<byte>((void*)password, length).CopyTo(copy);
                return copy;
            }
            finally
            {
                PasswordFree(password);
            }
        }
        finally
        {
            if (error != 0)
            {
                ErrorFree(error);
            }

            if (table != 0)
            {
                HashTableUnref(table);
            }

            Free(schemaName);
            Free(attributeName);
            Free(attributeValue);
        }
    }

    /// <summary>
    /// Searches for the item of <paramref name="purpose"/> with no flags (<c>SECRET_SEARCH_NONE</c>): nothing is unlocked, no secret is loaded and
    /// no prompt is shown. A locked collection still reports its items.
    /// </summary>
    /// <param name="purpose">The <c>purpose</c> attribute value.</param>
    /// <returns>Whether the item is there.</returns>
    internal static SecretItemSearch Search(string purpose)
    {
        nint schemaName = Utf8(SchemaName);
        nint attributeName = Utf8(AttributeName);
        nint attributeValue = Utf8(purpose);
        nint table = 0;
        nint items = 0;
        nint error = 0;
        try
        {
            SecretSchema schema = NewSchema(schemaName, attributeName);
            table = NewAttributeTable(attributeName, attributeValue);
            items = SearchSync(&schema, table, 0, 0, &error);
            return error != 0 ? SecretItemSearch.Failed : items == 0 ? SecretItemSearch.Nothing : SecretItemSearch.Found;
        }
        finally
        {
            if (items != 0)
            {
                ListFreeFull(items, NativeLibrary.GetExport(NativeLibrary.Load(GobjectLibrary), "g_object_unref"));
            }

            if (error != 0)
            {
                ErrorFree(error);
            }

            if (table != 0)
            {
                HashTableUnref(table);
            }

            Free(schemaName);
            Free(attributeName);
            Free(attributeValue);
        }
    }

    /// <summary>Stores <paramref name="passwordUtf8"/> for <paramref name="purpose"/> in the default collection, replacing an item with the same attributes.</summary>
    /// <param name="purpose">The <c>purpose</c> attribute value.</param>
    /// <param name="label">The human-readable item label.</param>
    /// <param name="passwordUtf8">The password text without a terminator.</param>
    /// <returns><see langword="true"/> when stored.</returns>
    internal static bool Store(string purpose, string label, ReadOnlySpan<byte> passwordUtf8)
    {
        nint schemaName = Utf8(SchemaName);
        nint attributeName = Utf8(AttributeName);
        nint attributeValue = Utf8(purpose);
        nint collection = Utf8("default");
        nint labelPtr = Utf8(label);
        byte* password = (byte*)NativeMemory.AllocZeroed((nuint)passwordUtf8.Length + 1);
        nint table = 0;
        nint error = 0;
        try
        {
            passwordUtf8.CopyTo(new Span<byte>(password, passwordUtf8.Length));
            SecretSchema schema = NewSchema(schemaName, attributeName);
            table = NewAttributeTable(attributeName, attributeValue);
            int stored = StoreSync(&schema, table, (byte*)collection, (byte*)labelPtr, password, 0, &error);
            return stored != 0 && error == 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(new Span<byte>(password, passwordUtf8.Length + 1));
            NativeMemory.Free(password);
            if (error != 0)
            {
                ErrorFree(error);
            }

            if (table != 0)
            {
                HashTableUnref(table);
            }

            Free(schemaName);
            Free(attributeName);
            Free(attributeValue);
            Free(collection);
            Free(labelPtr);
        }
    }

    private static SecretSchema NewSchema(nint schemaName, nint attributeName)
    {
        SecretSchema schema = default;
        schema.Name = schemaName;
        schema.Flags = 0;
        schema.Attributes[0] = new SecretSchemaAttribute { Name = attributeName, Type = 0 };
        return schema;
    }

    private static nint NewAttributeTable(nint attributeName, nint attributeValue)
    {
        nint glib = NativeLibrary.Load(GlibLibrary);
        nint table = HashTableNew(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        _ = HashTableInsert(table, attributeName, attributeValue);
        return table;
    }

    private static nint Utf8(string value)
    {
        int length = Encoding.UTF8.GetByteCount(value);
        byte* buffer = (byte*)NativeMemory.AllocZeroed((nuint)length + 1);
        _ = Encoding.UTF8.GetBytes(value, new Span<byte>(buffer, length));
        return (nint)buffer;
    }

    private static void Free(nint pointer) => NativeMemory.Free((void*)pointer);
}
