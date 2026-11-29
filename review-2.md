# Review 2: improvements from the WTQ GUI integration

## Context
Adding BlazorHMR to `wtq_2/src/30-Host/Wtq.Host.Gui` took more glue than it should have: a hand-written nuget.config, Debug-only package refs, `#if DEBUG` in Program.cs, splitting service registration around a local `platform` instance, and a hand-made launchSettings.json. These suggestions aim to cut that glue. They're ordered by value. The connection/protocol correctness work already listed in `refactor.md` (Phase 1) isn't repeated here.

## Suggestions

### 1. Make the client server URL configurable (small, fixes a real mismatch)
- `src/BlazorHMR/HotReloadOptions.cs` hard-codes `http://127.0.0.1:2009/` (with a TODO). The server accepts `--port`, but the client can't follow, so any port other than 2009 silently does nothing.
- Read `BLAZOR_HMR_URL` (falling back to the current default), and have `DevServerProcess` set it on the child process from `--port`.

### 2. Let the server set `DOTNET_MODIFIABLE_ASSEMBLIES` itself
- WTQ needed a `Properties/launchSettings.json` just for this. In `src/BlazorHMR.Server/Server/DevServerProcess.cs`, set `startInfo.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"] = "debug"` (plus the URL from #1).
- When `MetadataUpdater.IsSupported` is false (`src/BlazorHMR/InPlace/PatchApplier.cs`), show it once in the overlay/log: "in-place patches disabled, set DOTNET_MODIFIABLE_ASSEMBLIES=debug; using full swaps only". People who start the app from an IDE without the profile would otherwise wonder why state gets lost.

### 3. Make `UseHotReload` safe to leave in Release code (desktop hosts)
- WebAssembly already falls back to plain registration outside Development. Photino/PhotinoX have no environment check, so consumers need a conditional `PackageReference` plus `#if DEBUG` / `#else ConfigureServices(...)`.
- In the Photino/PhotinoX `UseHotReload`: if the app assembly is optimized (Release) or `BLAZOR_HMR=false` is set, just call `configureServices(builder.Services)` and return. That removes the `#if`.
- Not doing: leaving the BlazorHMR assemblies out of Release publishes. `UseHotReload` lives in `BlazorHMR.PhotinoX.dll`, so an app that calls it unconditionally would fail to start without that assembly. Apps that don't want the (inert) assemblies in Release keep the conditional `PackageReference` + `#if DEBUG`.

### 4. Give `ConfigureServices` access to host-tier services
- WTQ had to keep `AddConfiguration(platform)` / `AddSingleton(platform)` out of `ConfigureServices`, because a static method can't capture the local `platform`.
- Support an extra signature `(IServiceCollection services, IServiceProvider hostServices)`, validated alongside the current one in `UseHotReload` and invoked in `src/BlazorHMR/FullSwap/GenerationFactory.cs`. Apps can then resolve host objects such as `IPlatformService` when registering app services.

### 5. Fix stale argument validation in `UseHotReload`
- `src/BlazorHMR.PhotinoX/HotReloadExtensions.cs`: the error messages say "needs two parameters (IServiceCollection, IConfiguration)", and the XML doc still describes a `configuration` parameter that no longer exists. Make them match the real signature(s) from #4, and check the Photino and WebAssembly variants too.

### 6. One package reference per app
- Piper and WTQ both reference `BlazorHMR` *and* `BlazorHMR.PhotinoX`. The targets are already packed under `buildTransitive/`, so the host package alone should be enough. Verify that with a sample consumer, then document a single reference.

### 7. Route logging through `ILogger`
- About 20 `Console.WriteLine("[hotreload] ...")` calls (HotReloadClient, HotReloadConnection, FullSwapApplier, PatchApplier, HostTier, ...). Resolve an `ILogger<HotReloadRuntime>` from the host tier when one is registered, with the console as fallback. Apps' own logging (e.g. WTQ's Serilog) would then capture the messages, and they'd be filterable.

### 8. Distribution
- Publish prereleases to nuget.org (`build.sh` already produces `pre.N.g<sha>` versions). Consumers can then drop the absolute-path local feed, and Debug builds work on CI and other machines.
- `pub.sh` duplicates `build.sh`, and `artifacts/` keeps every old version. Keep one script and clean old packages (or write to `artifacts/package` only, as `build.sh` does).
