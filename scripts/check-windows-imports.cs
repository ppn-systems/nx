// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

// Checks that a finished Windows folder asks nothing of Windows that the oldest supported build does not have.
//
//   dotnet run scripts/check-windows-imports.cs -- --arch x86 [--floor 10.0.14393] [--expect <function>]... <folder>...
//
// For every .exe and .dll of the folders, and every file bundled into a single-file program:
//   - the file is built for --arch (an assembly of IL only runs as either);
//   - every import and delayed import, and on x86 every P/Invoke, is a function Windows has at --floor.
// What Windows has comes from the SupportedOSPlatform data of Microsoft.Windows.SDK.Win32Metadata, pinned below.
// A function that is newer, that the data lacks, or of another module fails, unless
// check-windows-imports.exceptions.txt names it with the reason.
//
// --expect turns the run into the check's proof of itself: it passes only when each named function is reported.
//
// It cannot show that the program works on that Windows, nor what a native library looks up while it runs.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

internal static class CheckWindowsImports
{
    private const string PackageId = "microsoft.windows.sdk.win32metadata";
    private const string PackageVersion = "71.0.60-preview";
    private const string PackageSha256 = "4ed9996a959a819b6e81b86f6a394319aec0cc4d0e54c216daef12e95694c712";

    private static async Task<int> Main(string[] args)
    {
        string arch = string.Empty;
        Version floor = new(10, 0, 14393);
        List<string> expected = [];
        List<string> folders = [];
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--arch":
                    arch = args[++i];
                    break;
                case "--floor":
                    floor = Version.Parse(args[++i]);
                    break;
                case "--expect":
                    expected.Add(args[++i]);
                    break;
                default:
                    folders.Add(args[i]);
                    break;
            }
        }

        Machine machine = arch switch
        {
            "x86" => Machine.I386,
            "x64" => Machine.Amd64,
            _ => throw new ArgumentException("--arch is x86 or x64"),
        };
        if (folders.Count == 0)
        {
            throw new ArgumentException("Name at least one folder.");
        }

        Dictionary<(string Module, string Function), Version?> windows = await ReadWindowsAsync().ConfigureAwait(false);
        HashSet<string> knownModules = [.. windows.Keys.Select(static k => k.Module)];
        Dictionary<(string Module, string Function), string> exceptions = ReadExceptions();

        // What the folders hold, by file name: a program's own libraries are not Windows'.
        List<(string Name, byte[] Image)> files = [];
        foreach (string folder in folders)
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                byte[] image = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                string name = Path.GetRelativePath(folder, path);
                files.Add((name, image));
                List<(string Name, byte[] Image)> bundled = Unbundle(image);
                files.AddRange(bundled.Select(f => ($"{name}>{f.Name}", f.Image)));
                if (bundled.Count > 0)
                {
                    Console.WriteLine($"{name} is one file holding {bundled.Count} programs and libraries.");
                }
            }
        }

        if (files.Count == 0)
        {
            Console.WriteLine($"No program or library was found in {string.Join(' ', folders)}.");
            return 1;
        }

        HashSet<string> own = new(files.Select(static f => Module(Path.GetFileName(f.Name.Split('>')[^1]))), StringComparer.Ordinal);

        // Linked into the .NET runtime, so no file of their own holds them.
        string[] linkedIn = ["qcall", "system.io.compression.native", "system.globalization.native", "system.native"];

        SortedDictionary<string, SortedSet<string>> wrong = new(StringComparer.OrdinalIgnoreCase);
        SortedSet<string> noPlatform = new(StringComparer.OrdinalIgnoreCase);
        SortedSet<string> excepted = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(string Module, string Function)> used = [];
        int checkedImports = 0;

        // For each one-file program: what its type SystemLibraries declares, the assembly that holds it, and every
        // library the other assemblies name.
        HashSet<(string Program, string Library)> loadedFirst = [];
        HashSet<string> loaders = new(StringComparer.Ordinal);
        List<(string Program, string Assembly, string Library)> named = [];

        foreach ((string name, byte[] image) in files)
        {
            using PEReader pe = new(new MemoryStream(image, writable: false));
            PEHeaders headers = pe.PEHeaders;
            bool ilOnly = headers.CorHeader is { } cor
                && (cor.Flags & CorFlags.ILOnly) != 0
                && (cor.Flags & CorFlags.Requires32Bit) == 0
                && headers.CoffHeader.Machine == Machine.I386;
            if (headers.CoffHeader.Machine != machine && !ilOnly)
            {
                Report($"{name} is built for {headers.CoffHeader.Machine}, not {machine}", name);
            }

            foreach ((string module, string function) in NativeImports(headers, image))
            {
                Judge(name, module, [function]);
            }

            // A Native AOT program binds its P/Invokes itself, so only the x86 edition still names them.
            if (arch == "x86" && pe.HasMetadata)
            {
                MetadataReader metadata = pe.GetMetadataReader();
                foreach (MethodDefinitionHandle handle in metadata.MethodDefinitions)
                {
                    MethodDefinition method = metadata.GetMethodDefinition(handle);
                    if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0)
                    {
                        continue;
                    }

                    MethodImport import = method.GetImport();
                    if (import.Module.IsNil)
                    {
                        continue;
                    }

                    string module = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
                    string function = metadata.GetString(import.Name.IsNil ? method.Name : import.Name);

                    // Unless the spelling is exact, the runtime also tries the name Windows gives the text variant.
                    string[] names = (import.Attributes & MethodImportAttributes.ExactSpelling) != 0
                        ? [function]
                        : (import.Attributes & MethodImportAttributes.CharSetMask) == MethodImportAttributes.CharSetUnicode
                            ? [function + "W", function]
                            : [function, function + "A"];
                    Judge(name, module, names);

                    if (name.Split('>') is [string program, _])
                    {
                        string type = metadata.GetString(metadata.GetTypeDefinition(method.GetDeclaringType()).Name);
                        if (type == "SystemLibraries")
                        {
                            _ = loadedFirst.Add((program, module));
                            _ = loaders.Add(name);
                        }
                        else
                        {
                            named.Add((program, name, module));
                        }
                    }
                }
            }
        }

        // .NET's assemblies search the folder of a one-file program first. A library is safe from that only when the
        // program has loaded it from System32 before, under the very same name (installer/.../SystemLibraries.cs).
        foreach ((string program, string assembly, string module) in named)
        {
            string lower = Module(module);
            if (!loaders.Contains(assembly) && !linkedIn.Contains(lower[..^".dll".Length]) && !loadedFirst.Contains((program, module)))
            {
                Report($"{module} is named in a one-file program and not declared in its SystemLibraries", assembly);
            }
        }

        Console.WriteLine($"{files.Count} programs and libraries, {checkedImports} imports of Windows, floor {floor}.");
        foreach (string line in noPlatform)
        {
            Console.WriteLine($"no platform in the data: {line}");
        }

        foreach (string line in excepted)
        {
            Console.WriteLine($"excepted: {line}");
        }

        foreach ((string Module, string Function) entry in exceptions.Keys.Where(k => !used.Contains(k)).Order())
        {
            Console.WriteLine($"exception not used by these folders: {entry.Module}!{entry.Function}");
        }

        foreach ((string line, SortedSet<string> importers) in wrong)
        {
            Console.WriteLine($"{(expected.Count > 0 ? "reported" : "FAILED")}: {line} ({string.Join(", ", importers.Take(4))})");
        }

        if (expected.Count > 0)
        {
            string[] missing = [.. expected.Where(f => !wrong.Keys.Any(line => line.Contains($"!{f} ", StringComparison.OrdinalIgnoreCase)))];
            Console.WriteLine(missing.Length == 0
                ? $"The check reports {string.Join(" and ", expected)}."
                : $"The check does not report {string.Join(", ", missing)}.");
            return missing.Length == 0 ? 0 : 1;
        }

        return wrong.Count == 0 ? 0 : 1;

        void Report(string line, string importer)
        {
            if (!wrong.TryGetValue(line, out SortedSet<string>? importers))
            {
                wrong[line] = importers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            _ = importers.Add(importer);
        }

        void Judge(string importer, string moduleName, string[] names)
        {
            string module = Module(moduleName);
            string bare = module[..^".dll".Length];
            if (linkedIn.Contains(bare) || own.Contains(module))
            {
                return;
            }

            checkedImports++;

            // The C runtime that is part of Windows 10.
            if (bare.StartsWith("api-ms-win-crt-", StringComparison.Ordinal) || bare == "ucrtbase")
            {
                return;
            }

            foreach (string candidate in names)
            {
                if (!windows.TryGetValue((module, candidate), out Version? since))
                {
                    continue;
                }

                if (since is null)
                {
                    _ = noPlatform.Add($"{module}!{candidate}");
                }
                else if (since > floor)
                {
                    Judged(module, candidate, $"needs Windows {since}", importer);
                }

                return;
            }

            Judged(module, names[0], knownModules.Contains(module) ? "is not in the Windows data" : "is of a module the Windows data does not know", importer);
        }

        void Judged(string module, string function, string what, string importer)
        {
            (string, string) key = exceptions.ContainsKey((module, function)) ? (module, function)
                : (module, function.StartsWith('#') ? "#*" : "*");

            // The proof of the check reads past the exceptions.
            if (expected.Count == 0 && exceptions.TryGetValue(key, out string? reason))
            {
                _ = used.Add(key);
                _ = excepted.Add($"{module}!{function} {what}: {reason}");
                return;
            }

            Report($"{module}!{function} {what}", importer);
        }
    }

    private static string Module(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower.EndsWith(".dll", StringComparison.Ordinal) || lower.EndsWith(".exe", StringComparison.Ordinal) || lower.EndsWith(".drv", StringComparison.Ordinal)
            ? Path.ChangeExtension(lower, ".dll")
            : lower + ".dll";
    }

    private static Dictionary<(string Module, string Function), string> ReadExceptions([CallerFilePath] string script = "")
    {
        Dictionary<(string Module, string Function), string> exceptions = [];
        foreach (string line in File.ReadAllLines(Path.ChangeExtension(script, ".exceptions.txt")))
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            string[] parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
            string[] import = parts[0].Split('!');
            if (import.Length != 2 || parts.Length != 2 || parts[1].Length == 0)
            {
                throw new InvalidDataException($"An exception is 'module!function reason': {line}");
            }

            exceptions.Add((Module(import[0]), import[1]), parts[1]);
        }

        return exceptions;
    }

    // Each function of the Windows API with the Windows that first had it, when the data says.
    private static async Task<Dictionary<(string Module, string Function), Version?>> ReadWindowsAsync()
    {
        string cache = Path.Combine(Path.GetTempPath(), $"{PackageId}.{PackageVersion}.nupkg");
        if (!File.Exists(cache) || Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(cache).ConfigureAwait(false))) != PackageSha256)
        {
            using HttpClient http = new();
            byte[] downloaded = await http.GetByteArrayAsync(new Uri(
                $"https://api.nuget.org/v3-flatcontainer/{PackageId}/{PackageVersion}/{PackageId}.{PackageVersion}.nupkg")).ConfigureAwait(false);
            if (Convert.ToHexStringLower(SHA256.HashData(downloaded)) != PackageSha256)
            {
                throw new InvalidDataException($"{PackageId} {PackageVersion} is not the pinned file.");
            }

            await File.WriteAllBytesAsync(cache, downloaded).ConfigureAwait(false);
        }

        using MemoryStream winmd = new();
        ZipArchive package = await ZipFile.OpenReadAsync(cache).ConfigureAwait(false);
        await using (package.ConfigureAwait(false))
        {
            Stream entry = await package.GetEntry("Windows.Win32.winmd")!.OpenAsync().ConfigureAwait(false);
            await using (entry.ConfigureAwait(false))
            {
                await entry.CopyToAsync(winmd).ConfigureAwait(false);
            }
        }

        winmd.Position = 0;
        using PEReader pe = new(winmd);
        MetadataReader metadata = pe.GetMetadataReader();
        Dictionary<(string Module, string Function), Version?> windows = [];
        foreach (MethodDefinitionHandle handle in metadata.MethodDefinitions)
        {
            MethodDefinition method = metadata.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0)
            {
                continue;
            }

            MethodImport import = method.GetImport();
            string module = Module(metadata.GetString(metadata.GetModuleReference(import.Module).Name));
            string function = metadata.GetString(import.Name.IsNil ? method.Name : import.Name);
            Version? since = SupportedSince(metadata, method);

            // One function is listed once for each processor it differs on: the earliest says when Windows had it.
            if (!windows.TryGetValue((module, function), out Version? known) || known is null || (since is not null && since < known))
            {
                windows[(module, function)] = since;
            }
        }

        return windows;
    }

    private static Version? SupportedSince(MetadataReader metadata, MethodDefinition method)
    {
        foreach (CustomAttributeHandle handle in method.GetCustomAttributes())
        {
            CustomAttribute attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            MemberReference constructor = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference
                || metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)constructor.Parent).Name) != "SupportedOSPlatformAttribute")
            {
                continue;
            }

            BlobReader value = metadata.GetBlobReader(attribute.Value);
            _ = value.ReadUInt16();
            string platform = value.ReadSerializedString()!;
            return platform.ToLowerInvariant() switch
            {
                "windowsserver2000" => new Version(5, 0),
                "windowsserver2003" => new Version(5, 2),
                "windowsserver2008" => new Version(6, 0),
                "windowsserver2012" => new Version(6, 2),
                "windowsserver2016" => new Version(10, 0, 14393),
                "windowsserver2019" => new Version(10, 0, 17763),
                "windowsserver2022" => new Version(10, 0, 20348),
                _ => Version.TryParse(platform.AsSpan("windows".Length), out Version? version) ? version : throw new InvalidDataException($"Unknown platform '{platform}'."),
            };
        }

        return null;
    }

    // The import and delayed import tables of a program or library.
    private static List<(string Module, string Function)> NativeImports(PEHeaders headers, byte[] image)
    {
        List<(string Module, string Function)> imports = [];
        PEHeader header = headers.PEHeader!;
        bool plus = header.Magic == PEMagic.PE32Plus;

        int? Offset(int rva)
        {
            foreach (SectionHeader section in headers.SectionHeaders)
            {
                if (rva >= section.VirtualAddress && rva < section.VirtualAddress + Math.Max(section.VirtualSize, section.SizeOfRawData))
                {
                    return rva - section.VirtualAddress + section.PointerToRawData;
                }
            }

            return null;
        }

        uint U32(int offset) => BitConverter.ToUInt32(image, offset);

        string Text(int offset) => Encoding.ASCII.GetString(image, offset, Array.IndexOf(image, (byte)0, offset) - offset);

        void Table(int directoryRva, int descriptorSize, int nameAt, int thunksAt, int thunksElseAt)
        {
            if (directoryRva == 0 || Offset(directoryRva) is not { } descriptor)
            {
                return;
            }

            for (; U32(descriptor + nameAt) != 0; descriptor += descriptorSize)
            {
                string module = Text(Offset((int)U32(descriptor + nameAt))!.Value);
                uint thunks = U32(descriptor + thunksAt) != 0 ? U32(descriptor + thunksAt) : U32(descriptor + thunksElseAt);
                for (int at = Offset((int)thunks)!.Value; ; at += plus ? 8 : 4)
                {
                    ulong thunk = plus ? BitConverter.ToUInt64(image, at) : U32(at);
                    if (thunk == 0)
                    {
                        break;
                    }

                    bool byOrdinal = (thunk & (plus ? 1UL << 63 : 1UL << 31)) != 0;
                    imports.Add((module, byOrdinal ? $"#{thunk & 0xFFFF}" : Text(Offset((int)thunk)!.Value + 2)));
                }
            }
        }

        // IMAGE_IMPORT_DESCRIPTOR: the name table, or in its absence the address table.
        Table(header.ImportTableDirectory.RelativeVirtualAddress, 20, 12, 0, 16);

        // IMAGE_DELAYLOAD_DESCRIPTOR.
        Table(header.DelayImportTableDirectory.RelativeVirtualAddress, 32, 4, 16, 16);
        return imports;
    }

    // The programs and libraries inside a single-file program of .NET, which names them in a list the file ends with.
    private static List<(string Name, byte[] Image)> Unbundle(byte[] image)
    {
        // The host finds its list by this mark, with the list's offset in the eight bytes before it.
        ReadOnlySpan<byte> mark =
        [
            0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
            0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
        ];
        List<(string Name, byte[] Image)> files = [];
        int found = image.AsSpan().IndexOf(mark);
        long offset = found < 8 ? 0 : BitConverter.ToInt64(image, found - 8);
        if (offset == 0)
        {
            return files;
        }

        using BinaryReader reader = new(new MemoryStream(image, writable: false), Encoding.UTF8);
        reader.BaseStream.Position = offset;
        uint major = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        int count = reader.ReadInt32();
        _ = reader.ReadString();
        if (major >= 2)
        {
            reader.BaseStream.Position += 5 * sizeof(long);
        }

        for (int i = 0; i < count; i++)
        {
            long start = reader.ReadInt64();
            long size = reader.ReadInt64();
            long compressed = major >= 6 ? reader.ReadInt64() : 0;
            _ = reader.ReadByte();
            string name = reader.ReadString();
            if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            byte[] content = image.AsSpan((int)start, (int)(compressed > 0 ? compressed : size)).ToArray();
            if (compressed > 0)
            {
                using DeflateStream inflate = new(new MemoryStream(content), CompressionMode.Decompress);
                using MemoryStream whole = new();
                inflate.CopyTo(whole);
                content = whole.ToArray();
            }

            files.Add((name, content));
        }

        return files;
    }
}
