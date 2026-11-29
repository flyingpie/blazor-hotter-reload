using System.Reflection;
using System.Runtime.Loader;
using BlazorHMR.Bcl;
using BlazorHMR.Blazor;
using BlazorHMR.FullSwap;
using BlazorHMR.InPlace;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorHMR;

/// <summary>
/// Owns the current app generation, the host tier, and the shared state between the two ways a change can be applied.
/// <para>
/// The actual work is done by two explicit pipelines:
/// <see cref="FullSwapApplier"/> rebuilds the whole app from a new assembly (losing in-memory state, but able to apply any
/// change), and <see cref="InPlacePatchApplier"/> patches the running assemblies (keeping all state, but only for changes
/// the runtime can apply). They share the <see cref="PatchGate"/>, <see cref="RenderCoordinator"/>, and
/// <see cref="PatchRecoveryState"/> here, but otherwise have nothing in common.
/// </para>
/// </summary>
public sealed class HotReloadRuntime : IAsyncDisposable
{
	private readonly Assembly _initialAssembly;
	private readonly SwappableServiceProvider _rootProvider;
	private readonly HostTier _host;
	private readonly GenerationFactory _generations;

	private AppGeneration? _current;
	private HotReloadClient? _client;

	/// <summary>
	/// Set by <see cref="InitializeWithHostServices"/>: the current generation is built on the initial host scope, and no page has
	/// used it yet. The first <see cref="CreateHostScope"/> takes it over instead of building generation 0 a second time.
	/// </summary>
	private bool _initialScopeUnused;

	/// <param name="entryPoint">Where the app registers (and initializes) its services.</param>
	/// <param name="initialAssembly">The app assembly the process started with.</param>
	/// <param name="serviceProviderOptions">
	/// Options for the containers that hot reload builds (the host tier and every generation), e.g. scope validation, which the
	/// host would otherwise have applied to its own container.
	/// </param>
	public HotReloadRuntime(AppEntryPoint entryPoint, Assembly initialAssembly, ServiceProviderOptions? serviceProviderOptions = null)
	{
		var options = serviceProviderOptions ?? new ServiceProviderOptions();
		_initialAssembly = initialAssembly;
		_host = new HostTier(options);
		_generations = new GenerationFactory(entryPoint, _host, options);
		_rootProvider = new SwappableServiceProvider(this, isRoot: true);
		FullSwap = new FullSwapApplier(this);
		InPlace = new InPlacePatchApplier(this);
	}

	public IServiceProvider RootProvider => _rootProvider;

	/// <summary>
	/// The full-swap pipeline: replaces the app with a complete new generation.
	/// </summary>
	public FullSwapApplier FullSwap { get; }

	/// <summary>
	/// The in-place pipeline: patches the running assemblies and keeps all state.
	/// </summary>
	public InPlacePatchApplier InPlace { get; }

	/// <summary>
	/// Makes sure a full swap and an in-place patch never run at the same time.
	/// </summary>
	internal PatchGate Gate { get; } = new();

	/// <summary>
	/// The attached roots and renderer, shared by both pipelines.
	/// </summary>
	internal RenderCoordinator Render { get; } = new();

	/// <summary>
	/// What an in-place patch leaves behind for a possible recovery full swap.
	/// </summary>
	internal PatchRecoveryState Recovery { get; } = new();

	/// <summary>
	/// Builds generations. The full-swap pipeline uses it to create the next one.
	/// </summary>
	internal GenerationFactory Generations => _generations;

	internal Assembly InitialAssembly => _initialAssembly;

	public event Action? StatusChanged;

	public AppGeneration Current => _current ?? throw new InvalidOperationException("Hot reload has not been initialized yet.");

	/// <summary>
	/// What the overlay shows.
	/// </summary>
	public HotReloadStatus? Status { get; private set; }

	public bool HasOverlayOwner { get; set; }

	/// <summary>
	/// After a full swap: the state of the previous generation's components, for the new components to pick up when they are created.
	/// </summary>
	public StateCarryOver? PendingState { get; internal set; }

	/// <summary>
	/// Stops the client first, then disposes the generation and the host container (in reverse order of creation).
	/// </summary>
	public async ValueTask DisposeAsync()
	{
		if (_client is not null)
		{
			await _client.DisposeAsync().ConfigureAwait(false);
		}

		if (_current is not null)
		{
			await _current.DisposeAsync().ConfigureAwait(false);
		}

		await _host.DisposeAsync().ConfigureAwait(false);

		Gate.Dispose();
	}

	/// <summary>
	/// Called by the container factory of a host that builds the host provider from its service collection (WebAssembly,
	/// PhotinoX): the host tier owns the page scope. Generation 0 is built right away, on the host tier's initial scope, because
	/// the host may resolve services from the root provider before it creates the page scope. The first page scope
	/// (<see cref="CreateHostScope"/>) takes that generation over; later ones (PhotinoX page reloads) rebuild it on a new scope.
	/// </summary>
	public IServiceProvider InitializeWithHostServices(IServiceCollection hostServices)
	{
		_host.InitializeWithHostServices(hostServices);
		var initial = BuildInitialGeneration();
		_generations.Initialize(initial);
		_current = initial;
		_initialScopeUnused = true;

		return _rootProvider;
	}

	/// <summary>
	/// Called by a desktop host that already has its provider (Photino): the host provider exists and owns the page scope. That
	/// scope is created lazily (see <see cref="CreateHostScope"/>) because the WebView manager constructs a page scope when the
	/// page attaches.
	/// </summary>
	public void InitializeHost(IServiceProvider hostRoot, IReadOnlyList<ServiceDescriptor> hostDescriptors) =>
		_host.InitializeHost(hostRoot, hostDescriptors);

	/// <summary>
	/// Page attach (WebAssembly: once, when the host is built; desktop: on every attach/reload): the host creates a new scope, so
	/// give it a scope of the real host provider, and rebuild the
	/// current generation on top of it. The assemblies are kept: patches that were applied in place stay applied, and the client keeps
	/// its sequence counters (so it won't try to apply them again).
	/// </summary>
	public SwappableServiceProvider CreateHostScope()
	{
		// The first page of a host that built generation 0 up front: that generation hasn't been used by a page yet, so building
		// it again would only run the app's registrations and initialization twice.
		if (_initialScopeUnused)
		{
			_initialScopeUnused = false;
			return new SwappableServiceProvider(this, isRoot: false);
		}

		var previous = _current;
		var previousScope = _host.ReplaceScope();

		Render.Reset();
		HasOverlayOwner = false;
		PendingState = null;
		Recovery.Reset();
		SetStatus(null);

		try
		{
			// The assemblies stay as they are, and the page's component tree starts over, so the generation count starts over too.
			var next = previous is null
				? BuildInitialGeneration()
				: _generations.Build(0, previous.Assembly, previous.Assemblies);

			// The new page gets new services, so static state that points at them has to be set up again.
			_generations.Initialize(next);
			_current = next;
		}
		catch
		{
			_host.RestoreScope(previousScope);
			_current = previous;
			throw;
		}

		if (previous is not null)
		{
			Console.WriteLine("[hotreload] Page reloaded, current code ready");
			_ = HostTier.DisposeGenerationAsync(previous, previousScope);
		}

		_client?.Reattach(_host.Services);

		return new SwappableServiceProvider(this, isRoot: false);
	}

	/// <summary>
	/// Called when a <see cref="HotReloadRoot"/> attaches. The first root supplies the renderer and starts the server connection;
	/// additional roots only take part in re-renders.
	/// </summary>
	public void Attach(HotReloadRoot root, Renderer renderer)
	{
		if (!Render.Attach(root, renderer))
		{
			return;
		}

		if (_client is null)
		{
			_client = new HotReloadClient(this, _host.Services);
			_client.Start();
		}
	}

	public void Detach(HotReloadRoot root) => Render.Detach(root);

	/// <summary>
	/// Resolves the root component by name in the current generation. Generations load their own copies of the app and changed
	/// libraries, so the type must not be cached: every swap may bring a new version.
	/// </summary>
	public Type GetRootType(string typeName)
	{
		foreach (var assembly in Current.Assemblies.Values)
		{
			if (assembly.GetType(typeName, throwOnError: false) is { } type)
			{
				return type;
			}
		}

		// The root component doesn't have to be in the app assembly: a desktop host's root usually lives in a referenced library.
		foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
		{
			if (assembly.GetType(typeName, throwOnError: false) is { } type)
			{
				return type;
			}
		}

		throw new InvalidOperationException($"Root component '{typeName}' was not found in generation {Current.Number}.");
	}

	public void SetStatus(HotReloadStatus? status)
	{
		Status = status;
		StatusChanged?.Invoke();
	}

	/// <summary>
	/// The "fresh start" button: a full compile of the latest code, then a page reload (see <see cref="HotReloadClient.RequestFreshStartAsync"/>).
	/// </summary>
	public Task RequestFreshStartAsync() => _client?.RequestFreshStartAsync() ?? Task.CompletedTask;

	/// <summary>
	/// Called for exceptions that end up in the app's error boundary.
	/// In-place patches can leave code behind that is out of date: e.g. when a method's signature changes, unchanged callers still call
	/// the old version, which now throws a HotReloadException. A full swap (compiled from scratch) fixes that.
	/// </summary>
	public void OnUnhandledException(Exception exception)
	{
		var isStaleCode = false;
		for (var current = exception; current is not null; current = current.InnerException)
		{
			isStaleCode |= current.GetType().FullName == "System.Runtime.CompilerServices.HotReloadException";
		}

		if (!isStaleCode || _client is null || Recovery.IsRestartRequestedFor(Current.Number))
		{
			return;
		}

		Recovery.RequestRestart(Current.Number);
		Console.WriteLine("[hotreload] Code is out of date after an in-place patch, restarting the app");
		SetStatus(
			new HotReloadStatus(
				HotReloadStatusKind.Compiling,
				"Hot reload: code changed too much to update in place, restarting the app...",
				[]
			)
		);
		_ = _client.RequestRestartAsync();
	}

	/// <summary>
	/// Makes <paramref name="generation"/> the one that service resolutions and renders use. Called by
	/// <see cref="FullSwapApplier"/> after it has built and prepared the new generation.
	/// </summary>
	internal void SetCurrentGeneration(AppGeneration generation) => _current = generation;

	/// <summary>
	/// Generation 0, built from the assembly the app booted with.
	/// </summary>
	private AppGeneration BuildInitialGeneration() =>
		_generations.Build(
			0,
			_initialAssembly,
			new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase)
			{
				[_initialAssembly.GetName().Name!] = _initialAssembly,
			}
		);
}
