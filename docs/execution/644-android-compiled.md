# 644 — The Android app ships compiled, not interpreted on the phone

- **Type:** perf (android, ci)
- **Scope:** `app/Nx.Android`, `.github/workflows/`
- **Depends on:** nothing. Prompts 643 (keyboard; owns `MainActivity.cs`) and 645 (hot paths) run at the same time.
- **Declared paths:** `app/Nx.Android/Nx.Android.csproj`, `app/Nx.Android/` linker or profile files (new), `.github/workflows/packages.yml`, `.github/workflows/ci.yml` (Android parts only), `scripts/` (one new script for the emulator check), `tests/deploy/` and `tests/architecture/` where a guard names these files, `docs/deploy/packages.md`

## Findings

- `packages.yml` publishes the APK with `-p:PublishTrimmed=false -p:RunAOTCompilation=false`. Every method of the app, Avalonia and Nalix is therefore compiled by the JIT on the phone, on first use, on the UI thread: first start, first opening of every screen, first scroll.
- The switches were copied from the build-only check in `ci.yml`, whose comment calls a trimmed and compiled publish a follow-up. The reason given there is IL2104 from third-party assemblies (`Avalonia.DesignerSupport`, `Nalix.Codec`) under warnings as errors.
- `Nx.Desktop` already ships the same Avalonia, Nalix and shared projects trimmed and Native AOT, so the shared code is known to survive trimming. How it treats those warnings is the precedent.
- .NET for Android refuses AOT without trimming (XA1030). By default it compiles only the methods of a startup profile (`AndroidEnableProfiledAot`), and that profile does not know Avalonia or this app.
- Nothing starts the APK before it is released. GitHub's Linux runners have `/dev/kvm`, so an emulator is quick there.

These are read in the files. What compiling gains is not measured.

## Decided

1. The released APK is trimmed and AOT compiled. Compile everything (no startup profile) unless the numbers speak against it; a profile made for this app is the alternative. Compare at least: today, trimmed with the default profile, trimmed with everything compiled. LLVM only if it builds in the job's time and gains clearly.
2. Compare APK size, build time, time to the first drawn frame of a cold start and, if the emulator allows it, janky frames (`dumpsys gfxinfo` may not see Avalonia's surface; say so if not). An x86_64 emulator shows the direction, not the phone's numbers.
3. The settings live in the project file for Release, so that a local publish and the release give the same app. `packages.yml` passes no switch that turns them off. The build-only check in `ci.yml` stays quick.
4. Trim warnings from our own projects stay errors. A third-party warning is silenced by assembly and code, never as a whole, with the reason next to it. Anything reflected on is kept by a rooted type and not by switching trimming off.
5. **An APK is released only if it starts.** A script installs an APK in an emulator, starts it, and checks that the first screen is really drawn (not just that a process lives), that it survives opening the server-address field with the keyboard and going to the background and back, and that the log has no managed crash. `packages.yml` runs it on an x86_64 build with the same settings before the signed APK is handed to the release job; it gets no signing secret. `ci.yml` runs it only when the Android head, its workflow part or package versions change.
6. What the trimmer can break and a start does not show is checked by name: SQLite and its native library, the Keystore protector, Firebase start-up, JSON contexts, localization in both languages, sockets and Nalix packet registration. Exercise what can be reached without a server, and list what cannot.

## Definition of done

- The table of points 1 and 2, with the choice and its reason.
- The emulator check fails on a deliberately broken APK (for example a needed type trimmed away) and passes on the real one, shown in the PR.
- The guards that read these workflow files are green, and one of them fails when AOT or trimming is switched off again for the release.
- `docs/deploy/packages.md` says how long the Android build takes now and what the check does.

## Constraints

- Signing secrets: only in the step that signs, never in the emulator job. No new third-party action unless pinned by commit id like the others; plain `sdkmanager`/`avdmanager`/`adb` is preferred.
- `Nx.Android` stays arm64 for release.
- The job stays under 40 minutes.

## Verification

Publish here with the Android workload and an SDK from `sdkmanager`; `Nx.Architecture.Tests`, `Nx.UI.Tests` untouched but the deploy tests run. There is no `/dev/kvm` in this container: the emulator check is proven by a CI run of the PR.

## Out of scope

iOS, the desktop build, code changes for speed (645).
