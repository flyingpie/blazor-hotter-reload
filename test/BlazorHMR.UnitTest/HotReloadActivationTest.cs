namespace BlazorHMR.UnitTest;

[TestClass]
public class HotReloadActivationTest
{
	private string? _previous;

	[TestInitialize]
	public void Initialize()
	{
		_previous = Environment.GetEnvironmentVariable(HotReloadActivation.EnvironmentVariable);
		Environment.SetEnvironmentVariable(HotReloadActivation.EnvironmentVariable, null);
	}

	[TestCleanup]
	public void Cleanup() => Environment.SetEnvironmentVariable(HotReloadActivation.EnvironmentVariable, _previous);

	[TestMethod]
	public void EnabledForDebugBuilds()
	{
		// The test assembly is built in Debug, unless the tests themselves run in Release.
#if DEBUG
		Assert.IsTrue(HotReloadActivation.IsEnabled(typeof(HotReloadActivationTest).Assembly));
#else
		Assert.IsFalse(HotReloadActivation.IsEnabled(typeof(HotReloadActivationTest).Assembly));
#endif
	}

	[TestMethod]
	public void DisabledForOptimizedAssemblies() =>
		// The runtime's own assemblies are always optimized.
		Assert.IsFalse(HotReloadActivation.IsEnabled(typeof(object).Assembly));

	[TestMethod]
	[DataRow("false")]
	[DataRow("FALSE")]
	[DataRow(" 0 ")]
	public void DisabledByEnvironmentVariable(string value)
	{
		Environment.SetEnvironmentVariable(HotReloadActivation.EnvironmentVariable, value);

		Assert.IsFalse(HotReloadActivation.IsEnabled(typeof(HotReloadActivationTest).Assembly));
	}

	[TestMethod]
	[DataRow("true")]
	[DataRow("1")]
	public void OtherEnvironmentValuesDontDisable(string value)
	{
		Environment.SetEnvironmentVariable(HotReloadActivation.EnvironmentVariable, value);

#if DEBUG
		Assert.IsTrue(HotReloadActivation.IsEnabled(typeof(HotReloadActivationTest).Assembly));
#endif
	}
}
