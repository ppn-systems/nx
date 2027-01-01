// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using NSubstitute;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>Storage items whose told size need not take real memory.</summary>
internal static class FakeStorageFile
{
    /// <summary>A file that tells <paramref name="told"/> bytes, or nothing, and holds <paramref name="actual"/> bytes.</summary>
    public static IStorageFile File(string name, long? told, int actual)
    {
        IStorageFile file = Substitute.For<IStorageFile>();
        _ = file.Name.Returns(name);
        _ = file.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties((ulong?)told, null, null)));
        _ = file.OpenReadAsync().Returns(_ => Task.FromResult<Stream>(new MemoryStream(new byte[actual])));
        return file;
    }
}
