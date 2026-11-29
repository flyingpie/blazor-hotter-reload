using BlazorHMR.FullSwap;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

namespace BlazorHMR.UnitTest;

[TestClass]
public class HotReloadRuntimeTest
{
	[TestInitialize]
	public void Reset() => CountingStartup.Initialized = 0;

	[TestMethod]
	public async Task FirstPageScopeTakesOverTheInitialGeneration()
	{
		await using var runtime = CreateRuntime();
		runtime.InitializeWithHostServices(new ServiceCollection());
		var initial = runtime.Current;

		// What WebAssemblyHostBuilder.Build() (and PhotinoX's first page) does right after creating the provider.
		runtime.CreateHostScope();

		Assert.AreSame(initial, runtime.Current);
		Assert.AreEqual(1, CountingStartup.Initialized);
	}

	[TestMethod]
	public async Task LaterPageScopesRebuildTheGeneration()
	{
		await using var runtime = CreateRuntime();
		runtime.InitializeWithHostServices(new ServiceCollection());
		runtime.CreateHostScope();
		var first = runtime.Current;

		// A desktop page reload.
		runtime.CreateHostScope();

		Assert.AreNotSame(first, runtime.Current);
		Assert.AreEqual(2, CountingStartup.Initialized);
	}

	private static HotReloadRuntime CreateRuntime() =>
		new(
			new AppEntryPoint(
				typeof(CountingStartup).FullName!,
				nameof(CountingStartup.ConfigureServices),
				nameof(CountingStartup.Initialize)
			),
			typeof(CountingStartup).Assembly
		);
}

public static class CountingStartup
{
	public static int Initialized { get; set; }

	public static void ConfigureServices(IServiceCollection services) { }

	public static void Initialize(IServiceProvider services) => Initialized++;
}
