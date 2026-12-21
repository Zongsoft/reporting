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

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Zongsoft.Common;
using Zongsoft.Reporting;
using Zongsoft.Reporting.Definitions;
using static ReportPublisher;

// 两个泛型和专用包装器只用于同条件对照，仓储直接实现专用接口。
internal static class DescriptorChecks
{
	#region 契约检查
	public static async Task VerifyAsync(IReportRepository.IDraft draft, IReportRepository.IPublication publication, State before)
	{
		var state = draft.State;
		var manifest = publication.Manifest;
		Ensure(draft.Key == state.ReportId && publication.Key == manifest.ReportId);
		Ensure(state.HasSameDraft(before) && !state.Equals(before));
		Ensure(before.PublicationVersion + 1 == state.PublicationVersion);
		Ensure(!typeof(IReportDescriptor).IsAssignableFrom(typeof(State)));
		Ensure(!typeof(IReportDescriptor).IsAssignableFrom(typeof(ReportManifest)));
		Ensure(!typeof(IReportRepository.IDraft).IsAssignableFrom(typeof(IReportRepository.IPublication)));
		Ensure(!typeof(IReportRepository.IPublication).IsAssignableFrom(typeof(IReportRepository.IDraft)));

		// 两个版本的描述符使用同一来源和同一扁平状态，单独比较属性命名与分派。
		IGeneric<State> genericDraft = new Generic<State>(draft, state);
		IGeneric<ReportManifest> genericPublication = new Generic<ReportManifest>(publication, manifest);
		IReportRepository.IDraft namedDraft = new NamedDraft(draft, state);
		IReportRepository.IPublication namedPublication = new NamedPublication(publication, manifest);
		Ensure(genericDraft.Metadata.Equals(namedDraft.State));
		Ensure(ReferenceEquals(genericPublication.Metadata, namedPublication.Manifest));
		Ensure(ReferenceEquals(Erased(genericDraft), state) && ReferenceEquals(Erased(genericPublication), manifest));

		foreach(var descriptor in new IReportDescriptor[] { genericDraft, namedDraft, genericPublication, namedPublication })
		{
			var result = await ReportDefinitionReader.ReadAsync(descriptor);
			Ensure(result.Definition?.Name == "stores" && result.Format == ReportDefinitionFormat.Xml);
		}

		VerifyState(state);
		Console.WriteLine("PASS descriptors: generic and specialized roles use the same reader; state identity verified");
		CompareAllocations(draft, state);
	}

	private static object Erased(IGeneric<object> descriptor) => descriptor.Metadata;

	private static void VerifyState(State state)
	{
		var copy = new State(state.WorkspaceId, state.ReportId, state.DraftVersion,
			new Checksum("SHA256", state.DraftDigest.Value.ToArray()), state.PublicationVersion);
		Ensure(state.Equals(copy) && copy.Equals(state) && state.GetHashCode() == copy.GetHashCode());

		State[] changed =
		[
			new(Guid.NewGuid(), state.ReportId, state.DraftVersion, state.DraftDigest, state.PublicationVersion),
			new(state.WorkspaceId, state.ReportId.ToUpperInvariant(), state.DraftVersion, state.DraftDigest, state.PublicationVersion),
			new(state.WorkspaceId, state.ReportId, state.DraftVersion + 1, state.DraftDigest, state.PublicationVersion),
			new(state.WorkspaceId, state.ReportId, state.DraftVersion, Checksum.Compute("SHA256", "different"u8), state.PublicationVersion),
		];

		foreach(var another in changed)
			Ensure(!state.HasSameDraft(another) && !state.Equals(another));

		var next = new State(state.WorkspaceId, state.ReportId, state.DraftVersion, state.DraftDigest, state.PublicationVersion + 1);
		var request = new Request(state, Guid.NewGuid());
		Ensure(next.HasSameDraft(state) && !request.Equals(new Request(next, request.OperationId)));
		Ensure(request.Equals(new Request(copy, request.OperationId)));
		Ensure(!request.Equals(new Request(copy, request.OperationId, state.DraftDigest)));
		Ensure(!state.HasSameDraft(null) && !state.Equals(null));
	}
	#endregion

	#region 分配对照
	private static void CompareAllocations(IReportDescriptor source, State state)
	{
		// 固定相同的摘要、字符串和正文来源，仅统计逃逸的对象，不执行数据库访问或文件读取。
		var generic = Measure(() => new Generic<State>(source, state));
		var named = Measure(() => new NamedDraft(source, state));
		var pair = Measure(() => new PreviousState(new PreviousDraft(state.WorkspaceId, state.ReportId,
			state.DraftVersion, state.DraftDigest), state.PublicationVersion));
		var flat = Measure(() => new State(state.WorkspaceId, state.ReportId, state.DraftVersion, state.DraftDigest, state.PublicationVersion));
		Console.WriteLine($"Allocation B/item ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, {Environment.Version}): generic={generic}, named={named}, pair={pair}, flat={flat}");
	}

	private static long Measure(Func<object> create)
	{
		var buffer = new object[8192];
		var samples = new long[5];

		for(int pass = -1; pass < samples.Length; pass++)
		{
			var start = GC.GetAllocatedBytesForCurrentThread();

			for(int i = 0; i < buffer.Length; i++)
				buffer[i] = create();

			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;

			if(pass >= 0)
				samples[pass] = allocated;
		}

		GC.KeepAlive(buffer);
		Array.Sort(samples);
		return samples[samples.Length / 2] / buffer.Length;
	}

	private static void Ensure(bool value)
	{
		if(!value)
			throw new InvalidOperationException();
	}
	#endregion

	#region 对照类型
	private interface IGeneric<out T> : IReportDescriptor where T : class
	{
		T Metadata { get; }
	}

	private sealed class Generic<T>(IReportDescriptor source, T metadata) :
		ReportDescriptorBase(source.Key, source.Name, source.Type, source.Url), IGeneric<T> where T : class
	{
		public T Metadata { get; } = metadata;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) => source.OpenAsync(cancellation);
	}

	private sealed class NamedDraft(IReportDescriptor source, State state) :
		ReportDescriptorBase(source.Key, source.Name, source.Type, source.Url), IReportRepository.IDraft
	{
		public State State { get; } = state;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) => source.OpenAsync(cancellation);
	}

	private sealed class NamedPublication(IReportDescriptor source, ReportManifest manifest) :
		ReportDescriptorBase(source.Key, source.Name, source.Type, source.Url), IReportRepository.IPublication
	{
		public ReportManifest Manifest { get; } = manifest;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) => source.OpenAsync(cancellation);
	}

	private sealed class PreviousDraft(Guid workspaceId, string reportId, long version, Checksum digest)
	{
		public Guid WorkspaceId { get; } = workspaceId;
		public string ReportId { get; } = reportId;
		public long Version { get; } = version;
		public Checksum Digest { get; } = digest;
	}

	private sealed class PreviousState(PreviousDraft draft, int publicationVersion)
	{
		public PreviousDraft Draft { get; } = draft;
		public int PublicationVersion { get; } = publicationVersion;
	}
	#endregion
}
