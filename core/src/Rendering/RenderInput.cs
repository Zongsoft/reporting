/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   Zongsoft Studio
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;

namespace Zongsoft.Reporting.Rendering;

/// <summary>Local readers bound by the trusted host to one claimed output and its snapshot.</summary>
public sealed class RenderInput
{
	private readonly Guid _leaseId;
	private readonly Func<CancellationToken, ValueTask<OutputLease?>> _getLeaseAsync;

	/// <param name="snapshot">The authorized snapshot manifest.</param>
	/// <param name="leaseId">The lease ID returned when the host claimed this output.</param>
	/// <param name="getLeaseAsync">Check current report viewing permission and return the active lease, or null if either has been revoked.</param>
	/// <param name="readResultAsync">Read only results authorized for this snapshot and lease.</param>
	public RenderInput(SnapshotManifest snapshot, Guid leaseId, Func<CancellationToken, ValueTask<OutputLease?>> getLeaseAsync,
		Func<string, CancellationToken, IAsyncEnumerable<RecordBatch>> readResultAsync)
	{
		ArgumentNullException.ThrowIfNull(snapshot);
		ArgumentNullException.ThrowIfNull(getLeaseAsync);
		ArgumentNullException.ThrowIfNull(readResultAsync);

		if(leaseId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Output_InvalidLease_Message, nameof(leaseId));

		this.Snapshot = snapshot;
		this.ReadResultAsync = readResultAsync;
		_leaseId = leaseId;
		_getLeaseAsync = getLeaseAsync;
	}

	public SnapshotManifest Snapshot { get; }
	public Func<string, CancellationToken, IAsyncEnumerable<RecordBatch>> ReadResultAsync { get; }

	internal RenderInput WithReader(Func<string, CancellationToken, IAsyncEnumerable<RecordBatch>> read) =>
		new(this.Snapshot, _leaseId, _getLeaseAsync, read);

	internal async ValueTask ValidateAsync(RenderRequest request, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		var current = await _getLeaseAsync(cancellation);

		cancellation.ThrowIfCancellationRequested();
		request.Validate(this.Snapshot, _leaseId, current);
	}
}
