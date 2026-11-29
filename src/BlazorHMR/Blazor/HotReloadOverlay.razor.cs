using Microsoft.AspNetCore.Components;

namespace BlazorHMR.Blazor;

/// <summary>
/// The overlay that <see cref="HotReloadRoot"/> renders on top of the app: the status toast and the always-available
/// fresh-start button. The error boundary uses the same component (with <see cref="Exception"/> set) for its error panel.
/// Kept out of <see cref="HotReloadRoot"/>, so that component only deals with swapping the generation.
/// The markup lives in HotReloadOverlay.razor.
/// </summary>
public sealed partial class HotReloadOverlay : ComponentBase, IDisposable
{
	private const string FreshStartTitle = "Hot reload: fresh start (recompile everything and reload the page)";

	private static readonly TimeSpan AppliedStatusDuration = TimeSpan.FromSeconds(3);

	private HotReloadStatus? _dismissedStatus;
	private CancellationTokenSource? _hideStatus;
	private bool _disposed;

	/// <summary>
	/// The exception the error boundary caught. When set, the overlay renders the error panel instead of the status toast.
	/// The runtime uses the exception to detect stale code after an in-place update and to request a full swap.
	/// </summary>
	[Parameter]
	public Exception? Exception { get; set; }

	[Inject]
	private HotReloadRuntime Runtime { get; set; } = null!;

	/// <summary>
	/// The current status, unless the user dismissed it.
	/// </summary>
	private HotReloadStatus? VisibleStatus => Runtime.Status is { } status && !ReferenceEquals(status, _dismissedStatus) ? status : null;

	protected override void OnInitialized()
	{
		// The error panel lives inside the error boundary and doesn't need status updates.
		if (Exception is null)
		{
			Runtime.StatusChanged += OnStatusChanged;
		}
	}

	protected override void OnParametersSet()
	{
		// The error boundary may render the same exception more than once; the runtime ignores repeats for one generation.
		if (Exception is { } exception)
		{
			Runtime.OnUnhandledException(exception);
		}
	}

	public void Dispose()
	{
		_disposed = true;
		Runtime.StatusChanged -= OnStatusChanged;
		_hideStatus?.Cancel();
		_hideStatus?.Dispose();
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// The toast's accent: green for applied, blue for compiling, red for errors.
	/// </summary>
	private static string AccentColor(HotReloadStatusKind kind) =>
		kind switch
		{
			HotReloadStatusKind.Applied => "#4caf50",
			HotReloadStatusKind.Compiling => "#2196f3",
			_ => "#f44336",
		};

	/// <summary>
	/// Remember the exact status object that was dismissed, so a new status with the same text is shown again.
	/// </summary>
	private void Dismiss(HotReloadStatus status)
	{
		_dismissedStatus = status;
		StateHasChanged();
	}

	/// <summary>
	/// Called from the runtime's status event. Successful updates disappear after a few seconds; errors stay until the next
	/// status.
	/// </summary>
	private void OnStatusChanged()
	{
		if (_disposed)
		{
			return;
		}

		// A new status replaces the previous one; cancel any pending auto-dismiss.
		_hideStatus?.Cancel();
		_hideStatus?.Dispose();
		_hideStatus = null;

		var status = Runtime.Status;
		if (status?.Kind == HotReloadStatusKind.Applied)
		{
			var cts = _hideStatus = new CancellationTokenSource();
			_ = HideLaterAsync(status, cts.Token);
		}

		_ = InvokeAsync(StateHasChanged);
	}

	/// <summary>
	/// Auto-dismiss an "applied" status, unless another status replaced it in the meantime (which cancels <paramref name="token"/>).
	/// </summary>
	private async Task HideLaterAsync(HotReloadStatus status, CancellationToken token)
	{
		try
		{
			await Task.Delay(AppliedStatusDuration, token).ConfigureAwait(true);
		}
		catch (OperationCanceledException)
		{
			return;
		}

		if (_disposed)
		{
			return;
		}

		await InvokeAsync(() => Dismiss(status)).ConfigureAwait(true);
	}
}
