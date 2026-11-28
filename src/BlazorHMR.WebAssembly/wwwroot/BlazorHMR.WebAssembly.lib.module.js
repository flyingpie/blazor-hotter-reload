// Blazor WebAssembly "JavaScript initializer": loaded automatically because of its name ({AssemblyName}.lib.module.js),
// so only in builds that reference the BlazorHMR.WebAssembly package (which should be Debug builds only).
//
// Makes the .NET runtime accept in-place updates (Edit-and-Continue deltas, see BlazorHMR's PatchApplier).
// The SDK only does this when dotnet watch's browser-refresh script is on the page.
//
// Like UseHotReload(), only in the Development environment: a published app must not run with modifiable assemblies.
export function onRuntimeConfigLoaded(config) {
	if (config.applicationEnvironment && config.applicationEnvironment !== "Development") {
		return;
	}

	config.environmentVariables ??= {};
	config.environmentVariables["DOTNET_MODIFIABLE_ASSEMBLIES"] ??= "debug";
}
