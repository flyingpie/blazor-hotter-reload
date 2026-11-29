using System.Net;

namespace BlazorHMR.Server.Server;

/// <summary>
/// Which web pages may talk to the hot reload server. It only listens on localhost, but any page in the developer's browser can
/// still reach localhost: without this, any website could download the app's assemblies and PDBs, read the patches, or trigger
/// restarts.
/// <para>
/// Allowed: requests without an Origin header (desktop hosts connect from .NET, not from a page), pages served from localhost
/// (the WebAssembly dev server, on any port), and the configured dev server URL (which may use another host name).
/// </para>
/// </summary>
internal sealed class OriginPolicy(Uri? devServerUrl)
{
	private readonly string? _devServerOrigin = devServerUrl is null ? null : GetOrigin(devServerUrl);

	public bool IsAllowed(string? origin)
	{
		if (string.IsNullOrEmpty(origin))
		{
			return true;
		}

		if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
		{
			return false;
		}

		return IsLoopback(uri.Host) || string.Equals(GetOrigin(uri), _devServerOrigin, StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsLoopback(string host) =>
		string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
		|| host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
		|| (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));

	private static string GetOrigin(Uri uri) => uri.GetLeftPart(UriPartial.Authority);
}
