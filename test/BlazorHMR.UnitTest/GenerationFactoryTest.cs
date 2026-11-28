using BlazorHMR.FullSwap;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Threading.Tasks;

namespace BlazorHMR.UnitTest;

[TestClass]
public class GenerationFactoryTest
{
	[TestMethod]
	public async Task ForwardsHostServicesAsTheSameInstancesInRegistrationOrder()
	{
		await using var host = new HostTier(new ServiceProviderOptions());
		var hostServices = new ServiceCollection();
		hostServices.AddSingleton<IGreeter>(_ => new Greeter("first"));
		hostServices.AddSingleton<IGreeter>(_ => new Greeter("second"));
		hostServices.AddSingleton(_ => new Counter());
		host.InitializeWithHostServices(hostServices);

		var factory = new GenerationFactory(
			new AppEntryPoint(typeof(TestStartup).FullName!, nameof(TestStartup.ConfigureServices)),
			host,
			new ServiceProviderOptions()
		);
		var assembly = typeof(TestStartup).Assembly;

		await using var generation = factory.Build(
			0,
			assembly,
			new Dictionary<string, Assembly> { [assembly.GetName().Name!] = assembly }
		);

		// The host resolves the registrations in order, and the generation gets those exact instances (registered as
		// instances, so the generation's container doesn't own them).
		var hostGreeters = host.Services.GetServices<IGreeter>().ToList();
		var generationGreeters = generation.Services.GetServices<IGreeter>().ToList();
		CollectionAssert.AreEqual(new[] { "first", "second" }, generationGreeters.Select(g => g.Name).ToList());
		Assert.AreEqual(hostGreeters.Count, generationGreeters.Count);
		for (var i = 0; i < hostGreeters.Count; i++)
		{
			Assert.AreSame(hostGreeters[i], generationGreeters[i]);
		}

		Assert.AreSame(host.Services.GetRequiredService<Counter>(), generation.Services.GetRequiredService<Counter>());
	}

	[TestMethod]
	public async Task ValidatesScopesWhenTheHostAsksForIt()
	{
		var options = new ServiceProviderOptions { ValidateScopes = true };
		await using var host = new HostTier(options);
		host.InitializeWithHostServices(new ServiceCollection());

		var factory = new GenerationFactory(
			new AppEntryPoint(typeof(ScopedStartup).FullName!, nameof(ScopedStartup.ConfigureServices)),
			host,
			options
		);
		var assembly = typeof(ScopedStartup).Assembly;
		await using var generation = factory.Build(
			0,
			assembly,
			new Dictionary<string, Assembly> { [assembly.GetName().Name!] = assembly }
		);

		// A singleton that captures a scoped service: the default WebAssembly container rejects this in Development.
		Assert.ThrowsExactly<InvalidOperationException>(() => generation.Services.GetRequiredService<Counter>());
	}
}

public static class ScopedStartup
{
	public static void ConfigureServices(IServiceCollection services)
	{
		services.AddScoped<Greeter>(_ => new Greeter("scoped"));
		services.AddSingleton(sp => { _ = sp.GetRequiredService<Greeter>(); return new Counter(); });
	}
}

public interface IGreeter
{
	string Name { get; }
}

public sealed class Greeter(string name) : IGreeter
{
	public string Name { get; } = name;
}

public sealed class Counter
{
}

public static class TestStartup
{
	public static void ConfigureServices(IServiceCollection services) { }
}
