# AOT patterns and warning triage

## Sidecar JSON (System.Text.Json source generation)

```csharp
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PresignUploadRequest))]
[JsonSerializable(typeof(PresignUploadResponse))]
[JsonSerializable(typeof(DiscoveryDocument))]
internal sealed partial class NxSidecarJsonContext : JsonSerializerContext;
```

- Register the context first in `TypeInfoResolverChain`. Set `JsonSerializerIsReflectionEnabledByDefault=false` in the sidecar `.csproj`, so a forgotten type fails loudly instead of falling back to reflection.
- Facebook webhook payloads: model only the fields Nx consumes, keep `JsonUnmappedMemberHandling.Skip`, and read the raw body bytes **before** deserializing so the `X-Hub-Signature-256` HMAC is computed over the exact bytes.
- Never return entity or row types as JSON. Use dedicated `sealed record` DTOs.

## Dapper.AOT

- In `Nx.Infrastructure`, `[module: DapperAot]` goes in one file, and the `.csproj` sets `<InterceptorsNamespaces>$(InterceptorsNamespaces);Dapper.AOT</InterceptorsNamespaces>`.
- Results map to `sealed record` / `sealed class` types with settable or constructor-bound members. Do not use `dynamic`, tuples-as-rows, or `Query<object>`.
- Parameters are anonymous objects or named types. Each SQL statement is a `const string` in a per-aggregate static class, which keeps it greppable for the tenant-scope guard test (`testing`).
- `NpgsqlDataSource` is a singleton built with `NpgsqlDataSourceBuilder`. Use `NpgsqlSlimDataSourceBuilder` if AOT size or warnings require it, and enable only the features you use (verify feature methods in the Npgsql docs).
- Bulk paths (import, search reindex) may use Npgsql `COPY` binary import directly.
- Every tenant-data statement has `organization_id = @OrgId` in its `WHERE`/`JOIN` clause, or inserts `organization_id`. No exceptions without an allowlist entry and a reason.

## Configuration binding

- Options classes are `sealed`, with `init` or settable properties, and are validated at startup (`ValidateOnStart` with source-generated `[OptionsValidator]`).
- Turn on `EnableConfigurationBindingGenerator=true` in AOT projects so `services.Configure<T>(section)` / `Bind` is intercepted.
- Secrets come from environment variables or a secret store and never from a committed `appsettings*.json`.

## Avalonia client

- `<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>`. Every view declares `x:DataType`.
- ViewModel → View mapping goes through an explicit `switch`/dictionary `ViewLocator`. Never use the template's `Type.GetType(name.Replace("ViewModel","View"))` locator.
- MVVM: CommunityToolkit.Mvvm source generators (`[ObservableProperty]`, `[RelayCommand]`), which `avalonia-client` decided. Do not add ReactiveUI or reflection-based MVVM frameworks.
- Client-side JSON (settings and cache) also uses a `JsonSerializerContext`.

## Warning triage

| Warning | Meaning | Fix |
|:--|:--|:--|
| IL2026 | Calls a `[RequiresUnreferencedCode]` member | Use the source-generated alternative. Never suppress |
| IL3050 | Calls a `[RequiresDynamicCode]` member | Same as IL2026 |
| IL2070–IL2075, IL2087–IL2091 | Reflection over a `Type` without DAM annotation | Annotate with `[DynamicallyAccessedMembers]` or remove the reflection |
| IL2104 / IL3053 | A referenced assembly produced warnings | Identify the package and replace or isolate it (admission checklist) |
| DAP0xx (Dapper.AOT) | A call cannot be intercepted | Make the row type concrete and the SQL constant |
| SYSLIB1xxx (STJ / LoggerMessage gen) | Generator cannot handle the shape | Fix the type shape. Do not fall back to reflection |

Suppression (`UnconditionalSuppressMessage`) is allowed only when you can prove the members are preserved. Write that proof in the `Justification` and get a reviewer to sign off on it.
