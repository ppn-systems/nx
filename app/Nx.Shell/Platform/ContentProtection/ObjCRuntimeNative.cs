// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>Source-generated Objective-C runtime bindings; one typed entry per message-send shape.</summary>
internal static partial class ObjCRuntimeNative
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(LibObjC, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint sel_registerName(string name);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidNuint(nint receiver, nint selector, nuint argument);
}
