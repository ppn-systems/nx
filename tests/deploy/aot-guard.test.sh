#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Proves that an AOT publish fails on a method the compiler cannot compile: publishes a generated program that holds one
# and expects IL1005 naming it. The program is written under artifacts/, so it takes the root Directory.Build.props as
# the real projects do. Needs the SDK, clang and NuGet, so tests/deploy/run.sh does not run it; CI runs it next to the
# AOT publishes. Arguments are passed on to dotnet publish.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
dir="$root/artifacts/aot-guard-source"
rm -rf "$dir"
mkdir -p "$dir"

cat > "$dir/AotGuardProbe.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <OutputType>Exe</OutputType>
        <PublishAot>true</PublishAot>
        <!-- artifacts/ is outside the default globs, so the source is listed. -->
        <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    </PropertyGroup>
    <ItemGroup>
        <Compile Include="Program.cs" />
    </ItemGroup>
</Project>
EOF

# The C# compiler accepts a reference that overlaps a number; the runtime cannot load such a type, so the AOT compiler
# gives up on the method that uses it. On its own it reports no warning, unlike a generic recursion, which also gets IL3054.
cat > "$dir/Program.cs" <<'EOF'
// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;

namespace AotGuardProbe;

[StructLayout(LayoutKind.Explicit)]
internal struct Overlap
{
    [FieldOffset(0)]
    internal object? Reference;

    [FieldOffset(0)]
    internal int Number;
}

internal static class Program
{
    private static void Main() => Console.WriteLine(Read());

    private static int Read()
    {
        Overlap overlap = default;
        overlap.Reference = null;
        return overlap.Number;
    }
}
EOF

status=0
out="$(dotnet publish "$dir/AotGuardProbe.csproj" -c Release -r linux-x64 "$@" 2>&1)" || status=$?

if [ "$status" -eq 0 ] || ! grep -q 'error IL1005: .*Program\.\(Main\|Read\)' <<<"$out"; then
  printf '%s\n' "$out"
  echo "FAILED: the publish (exit $status) did not fail with IL1005 naming the method." >&2
  exit 1
fi

grep -m1 'error IL1005' <<<"$out"
echo "ok - an AOT publish fails on a method that can only throw"
