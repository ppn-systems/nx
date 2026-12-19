# Solution layout, MVVM, AOT/trim settings

Locked client repository layout. There is no root `.slnx` file; build and test target `.csproj`
files directly.

## Projects and dependency rules

```
Directory.Build.props            # Nullable, LangVersion latest, TreatWarningsAsErrors for IL warnings
Directory.Packages.props         # Central package management
contracts/
  Nx.Contracts.*/                # Common (WireProtocol.Version, SharedOpCode), Identity, Chat, Omnichannel, Storage
client/
  Nx.Socket/                     # net10.0; refs Nalix.SDK + Nx.Contracts.*. NO Avalonia.
  Nx.Client.Sessions/            # client/Nx.Client.Sessions   session lifecycle state machine (sign-in, restore with rotation, reconnect, revocation, sign-out) behind ISessionTokenVault / ISessionTransport; no Nalix, no Avalonia
app/
  Nx.Shell/                      # net10.0; shared Avalonia Application, DI, FluentTheme, Inter font.
  Nx.Desktop/                    # net10.0 WinExe; Avalonia.Desktop; PublishAot=true (win-x64, win-arm64, osx-arm64, osx-x64)
  Nx.Android/                    # net10.0-android; Avalonia.Android
  Nx.iOS/                        # net10.0-ios; Avalonia.iOS
ui/
  Nx.UI.Core/                    # net10.0; interfaces, models, text, localization. NO SQLite, NO demo, NO Avalonia.
  Nx.UI.Storage/                 # net10.0; refs Nx.UI.Core. SQLite local store, media/avatar disk cache, JSON file stores. Only project with the SQLite package; referenced by Nx.Shell.
  Nx.UI.Showcase/                # net10.0; refs Nx.UI.Core, Nx.UI.Storage. Offline demo backend and in-memory fakes. Referenced only by Nx.Desktop (--showcase) and tests.
  Nx.UI.ViewModels/              # net10.0; refs Nx.UI.Core, CommunityToolkit.Mvvm. NO Avalonia controls.
  Nx.UI.Components/              # net10.0; refs Nx.UI.ViewModels, Avalonia, Avalonia.Themes.Fluent. Views/Controls/Themes.
tests/
  client/
    Nx.Socket.Tests/             # xunit 2.9.x; Nx.Socket unit and protocol tests
    Nx.Client.Sessions.Tests/    # xunit 2.9.x; session lifecycle state machine tests
  app/
    Nx.UI.Tests/                 # xunit 2.9.x + Avalonia.Headless + Avalonia.Skia; ViewModel and headless view tests
```

- **Dependencies point one way only:** heads (`Nx.Desktop`, `Nx.Android`, `Nx.iOS`) → `Nx.Shell`
  → `Nx.UI.Components` → `Nx.UI.ViewModels` → `Nx.UI.Core` → `Nx.Contracts.*`; `Nx.Shell` also references `Nx.Socket`, `Nx.Client.Sessions` and `Nx.UI.Storage`.
  Nothing references a head.
- **Platform code lives only in heads.** That covers the secure store, push, deep links,
  notifications, file pickers that need platform glue, and the OAuth redirect listener.
- `Nx.UI.Core` declares the interface. The head registers the implementation.
- Use central package management (`Directory.Packages.props`) for all versions. Pin all
  `Avalonia*` packages to one version.
- Every client package must declare `IsTrimmable`/`IsAotCompatible`. Before adding a NuGet
  dependency, check that it does. If it does not, wrap it behind an interface in a head-only
  project, or reject it.

## Composition (no reflection DI scanning)

- Wire services by hand in a composition root per head (`AppComposition`). Alternatively, use
  `Microsoft.Extensions.DependencyInjection` with explicit `AddSingleton<IFoo, Foo>()` lines.
  Never use assembly scanning.
- **Two scopes:**
  - **App scope:** server registry, global settings, theme, localization, push registrar,
    badge aggregator.
  - **Server scope (`ServerScope`):** created per (serverId, orgId, accountId). It holds the
    `Nx.Socket` session (wrapping Nalix `TcpSession`/`WebSocketSession`), `LocalStore`,
    `MediaCache`, `SyncEngine`, a `StrongReferenceMessenger` instance, and every room/inbox
    ViewModel.
  - Disposing a `ServerScope` must dispose the session subscriptions (Nalix `On<T>()` handles
    are `IDisposable`; group them via `CompositeSubscription`), close the DB, and cancel work.
- `UiServiceContext`-style aggregate objects are fine for app scope. Do not let them become a
  service locator inside ViewModels. Pass dependencies through the constructor.

## ViewModel rules (CommunityToolkit.Mvvm 8.4)

- Use `partial class XxxViewModel : ObservableObject` with `[ObservableProperty] public partial T Name { get; set; }`.
  This is the partial-property form, which C# 14 supports.
- Commands use `[RelayCommand]`. Async commands take a `CancellationToken` and set
  `AllowConcurrentExecutions = false` unless concurrency is intended.
- Cancel per-room work when the room ViewModel deactivates.
- Split large ViewModels into feature partial files (`RoomViewModel.Composer.cs`,
  `RoomViewModel.History.cs`).
- Collections:
  - Use a bulk-capable observable collection (`AddRange`/`InsertRange` raising one `Reset` or
    one ranged `Add`).
  - Mutate only on the UI thread via `IUIDispatcher`.
  - The SDK/store side produces immutable snapshots (`MessageItem` records). The ViewModel
    applies diffs.
- Message item ViewModels are lightweight. They hold a pre-parsed render model (markdown AST,
  mention spans, media descriptors) computed off-thread. Never parse inside a binding converter.
- Validation is explicit code (`INotifyDataErrorInfo` hand-written, or simple `Error`
  properties). Do not use `ObservableValidator`, and do not call `WithDataAnnotationsValidation()`.
- Messaging: use the server-scoped `StrongReferenceMessenger` for intra-server events. App-wide
  events (theme, server added/removed, badge totals) go through an app-scope messenger.
  Unregister on scope dispose.

## Views and view mapping

- **Compiled bindings are the Avalonia 12 default.** Keep it that way. Every `UserControl`,
  `Window`, and `DataTemplate` sets `x:DataType`.
- If a build reports a binding error, fix the type. Never switch to `ReflectionBinding`.
- Map ViewModels to views with explicit `DataTemplate`s in a `DataTemplates` resource file, or a
  hand-written `IDataTemplate` with a `switch` on type. Never use the reflection
  `ViewLocator` template (`Type.GetType(name.Replace("ViewModel","View"))`). It breaks under trimming.
- Code-behind holds only view mechanics: scroll anchoring, focus, IME state, gestures. It holds
  no business logic.
- Reusable controls (`Avatar`, `MessageBubble`, `ReactionBar`, `UnreadBadge`, `ServerRailItem`,
  `MarkdownView`, `RemoteImage`) live in `ui/Nx.UI.Components/Controls`. They use templated or
  code-first controls with `StyledProperty`, no ViewModel dependency.
- The `App` class in `app/Nx.Shell` is code-first. It adds `FluentTheme`, overrides theme
  resources, and picks the lifetime:
  - `IClassicDesktopStyleApplicationLifetime` → desktop (`Nx.Desktop`).
  - `ISingleTopLevelApplicationLifetime` → mobile (`Nx.Android`, `Nx.iOS`). This is the
    Avalonia 12 name; it replaces `ISingleViewApplicationLifetime`. Verify the property name for
    the root control.
- Obtain optional features through `Application.TryGetFeature<T>()`. One example is
  `IActivatableLifetime`.

## AOT / trim build settings

- **Desktop:** `PublishAot=true`, `InvariantGlobalization=false`. Vietnamese collation and
  casing need ICU/NLS; verify the size cost. Also `BuiltInComInteropSupport=false`,
  `TrimMode=full`, and no symbol/xml files in publish.
- **Android/iOS:** trimming on (`TrimMode=full`). TBD: NativeAOT vs Mono AOT; decide by
  measured startup and size.
- Serialization:
  - Nx packets use Nalix codecs.
  - Local JSON (settings, discovery documents) uses source-generated `JsonSerializerContext`.
  - Never call `JsonSerializer.Deserialize<T>(string)` without a type-info overload.
- `Nalix.SDK` itself is `IsAotCompatible=true` and is wrapped inside `client/Nx.Socket` so domain
  and UI layers never reference `Nalix.*` directly. `Nx.Socket` handles `WireHello`/`WireHelloReply`
  (`WireProtocol.Version ==`) before any app opcode.
- Construct `TransportOptions` / `WebSocketTransportOptions` in code from the verified server
  record. Do not rely on INI configuration loading on mobile. Verify that
  `ConfigurationLoader` performs no file I/O when constructed directly.
