using System.Diagnostics;
using System.Reflection;

namespace BlazorHMR;

/// <summary>
/// Decides whether hot reload is switched on, for hosts that have no environment of their own to check (desktop apps).
/// </summary>
public static class HotReloadActivation
{
	/// <summary>
	/// Environment variable that turns hot reload off when set to <c>false</c> or <c>0</c>, e.g. to run a Debug build as-is.
	/// </summary>
	public const string EnvironmentVariable = "BLAZOR_HMR";

	/// <summary>
	/// Whether hot reload should be enabled for <paramref name="appAssembly"/>. It is off for optimized (Release) builds: the
	/// server can't patch those (the compiler arguments aren't captured, see build/BlazorHMR.targets), and a shipped app must not
	/// try to connect to a hot reload server. It can also be turned off with the <see cref="EnvironmentVariable"/>.
	/// </summary>
	public static bool IsEnabled(Assembly appAssembly)
	{
		ArgumentNullException.ThrowIfNull(appAssembly);

		if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { } value && IsOff(value))
		{
			return false;
		}

		return !IsOptimized(appAssembly);
	}

	/// <summary>
	/// Debug builds mark the assembly with a <see cref="DebuggableAttribute"/> that disables the JIT optimizer; optimized builds
	/// don't.
	/// </summary>
	private static bool IsOptimized(Assembly assembly) =>
		assembly.GetCustomAttribute<DebuggableAttribute>() is not { IsJITOptimizerDisabled: true };

	private static bool IsOff(string value) =>
		value.Trim() is "0" || value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
}
