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

using Zongsoft.Common;

// 第 76 稿直接在 State 比较草稿条件与完整发布条件。回执仍核实原始请求。
internal sealed partial class ReportPublisher
{
	#region 期望与请求
	public sealed class State(Guid workspaceId, string reportId, long draftVersion, Checksum draftDigest, int publicationVersion) : IEquatable<State>
	{
		#region 公共属性
		public Guid WorkspaceId { get; } = workspaceId != Guid.Empty ? workspaceId : throw new ArgumentException(nameof(workspaceId));
		public string ReportId { get; } = !string.IsNullOrWhiteSpace(reportId) ? reportId : throw new ArgumentException(nameof(reportId));
		public long DraftVersion { get; } = draftVersion > 0 ? draftVersion : throw new ArgumentOutOfRangeException(nameof(draftVersion));
		public Checksum DraftDigest { get; } = Validate(draftDigest);
		public int PublicationVersion { get; } = publicationVersion >= 0 ? publicationVersion : throw new ArgumentOutOfRangeException(nameof(publicationVersion));
		#endregion

		#region 公共方法
		public bool HasSameDraft(State? other) => other != null && this.WorkspaceId == other.WorkspaceId &&
			this.ReportId == other.ReportId && this.DraftVersion == other.DraftVersion && this.DraftDigest == other.DraftDigest;
		#endregion

		#region 重写方法
		public bool Equals(State? other) => other != null && this.PublicationVersion == other.PublicationVersion && this.HasSameDraft(other);
		public override bool Equals(object? obj) => obj is State other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.ReportId, this.DraftVersion, this.DraftDigest, this.PublicationVersion);
		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.DraftVersion}/{this.PublicationVersion}";
		#endregion
	}

	private static Checksum Validate(Checksum value) => value.Name == "SHA256" && value.Value.Length == 32 ?
		value : throw new ArgumentException(nameof(value));

	public sealed class Request(State expected, Guid operationId, Checksum? expectedDependencyDigest = null) : IEquatable<Request>
	{
		public State Expected { get; } = expected ?? throw new ArgumentNullException(nameof(expected));
		public Guid OperationId { get; } = operationId != Guid.Empty ? operationId : throw new ArgumentException(nameof(operationId));
		public Checksum? ExpectedDependencyDigest { get; } = expectedDependencyDigest.HasValue ? Validate(expectedDependencyDigest.Value) : null;

		public bool Equals(Request? other) => other != null && this.OperationId == other.OperationId &&
			this.Expected.Equals(other.Expected) && this.ExpectedDependencyDigest == other.ExpectedDependencyDigest;
		public override bool Equals(object? obj) => obj is Request other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.OperationId, this.Expected, this.ExpectedDependencyDigest);

		public override string ToString() => $"{this.OperationId:D} {this.Expected}";
	}
	#endregion

	#region 成功回执
	public sealed class Receipt
	{
		private readonly Request _request;
		private Receipt(Request request, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			_request = request;
			this.PublicationVersion = publicationVersion;
			this.DependencyDigest = dependencyDigest;
			this.PublishedTime = publishedTime;
		}

		public Guid OperationId => _request.OperationId;
		public Guid WorkspaceId => _request.Expected.WorkspaceId;
		public string ReportId => _request.Expected.ReportId;
		public int PublicationVersion { get; }
		public Checksum DependencyDigest { get; }
		public DateTimeOffset PublishedTime { get; }

		public static Receipt Restore(Request original, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			if(publicationVersion <= 0 || publicationVersion != checked(original.Expected.PublicationVersion + 1) ||
				dependencyDigest.Name != "SHA256" || dependencyDigest.Value.Length != 32 ||
				original.ExpectedDependencyDigest is { } expected && expected != dependencyDigest ||
				publishedTime == default || publishedTime.Offset != TimeSpan.Zero)
				throw new InvalidDataException();

			return new Receipt(original, publicationVersion, dependencyDigest, publishedTime);
		}

		public bool Matches(Request request) => _request.Equals(request);
		public override string ToString() => $"{this.OperationId:D} @{this.PublicationVersion}";
	}
	#endregion
}
