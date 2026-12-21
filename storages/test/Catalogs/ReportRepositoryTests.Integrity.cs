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

using Microsoft.Data.Sqlite;

using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Storages.Catalogs;

namespace Zongsoft.Reporting.Storages.Tests.Catalogs;

partial class ReportRepositoryTests
{
	#region 读取校验
	[Theory]
	[InlineData("UPDATE Reporting_ReportDependencyUse SET PathDigest = zeroblob(32)")]
	[InlineData("UPDATE Reporting_ReportDependencyUse SET Ordinal = 1")]
	[InlineData("UPDATE Reporting_ReportDependency SET Digest = zeroblob(32)")]
	[InlineData("INSERT INTO Reporting_ReportDependency SELECT WorkspaceId, ReportId, 1, 'unused', 0, zeroblob(32) FROM Reporting_ReportPublication")]
	public async Task CorruptManifestIsRejectedBeforeReturningDescriptor(string sql)
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		await this.PublishSampleAsync(repository, token);
		await this.ExecuteAsync(sql, token);
		await Assert.ThrowsAsync<InvalidDataException>(() => repository.GetPublicationAsync(_workspace, REPORT, token).AsTask());
	}

	[Fact]
	public async Task OpeningChecksBodyAgainstOriginalDigest()
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		await this.PublishSampleAsync(repository, token);
		var draft = await repository.GetDraftAsync(_workspace, REPORT, token);
		var published = await repository.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		Assert.NotNull(published);

		await this.ExecuteAsync("""
			UPDATE Reporting_Report SET DraftContent = x'00';
			UPDATE Reporting_ReportPublication SET Content = x'00';
			""", token);

		await Assert.ThrowsAsync<InvalidDataException>(() => draft.OpenAsync(token).AsTask());
		await Assert.ThrowsAsync<InvalidDataException>(() => published.OpenAsync(token).AsTask());
	}
	#endregion

	#region 建库约束
	[Fact]
	public async Task SchemaRejectsInvalidVersionsKeysAndRelations()
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		await this.PublishSampleAsync(repository, token);

		string[] statements =
		[
			"UPDATE Reporting_Report SET DraftVersion = 0",
			"UPDATE Reporting_Report SET DraftDigest = zeroblob(31)",
			"UPDATE Reporting_Report SET DraftContent = zeroblob(1048577)",
			"UPDATE Reporting_ReportPublication SET PublicationVersion = 2147483648",
			"UPDATE Reporting_ReportPublication SET Format = 'json'",
			"INSERT INTO Reporting_ReportDependency SELECT WorkspaceId, ReportId, 1, 'query', 1, Digest FROM Reporting_ReportDependency",
			"INSERT INTO Reporting_ReportDependency SELECT WorkspaceId, ReportId, 2, 'function', 0, Digest FROM Reporting_ReportDependency",
			"UPDATE Reporting_ReportDependencyUse SET Ordinal = 4096",
			"UPDATE Reporting_ReportDependencyUse SET DependencyId = 'missing'",
			"UPDATE Reporting_ReportDependencyUse SET Path = zeroblob(16385)",
			"""
			INSERT INTO Reporting_ReportDependencyUse
			SELECT WorkspaceId, ReportId, 1, Kind, DependencyId, DependencyRevision, Path, PathDigest
			FROM Reporting_ReportDependencyUse
			""",
			"UPDATE Reporting_ReportReceipt SET ExpectedPublicationVersion = 2",
			"UPDATE Reporting_ReportReceipt SET ExpectedDependencyDigest = zeroblob(32)",
			"UPDATE Reporting_ReportReceipt SET OperationId = '00000000000000000000000000000000'",
			"UPDATE Reporting_ReportAudit SET PublishedTime = 0",
			"UPDATE Reporting_ReportAudit SET ActorId = ' '",
		];

		foreach(var sql in statements)
		{
			var error = await Assert.ThrowsAsync<SqliteException>(() => this.ExecuteAsync(sql, token));
			Assert.Equal(19, error.SqliteErrorCode);
		}

		await this.VerifyRowsAsync(1, 1, token);
	}
	#endregion

	#region 辅助方法
	private async Task PublishSampleAsync(IReportRepository repository, CancellationToken cancellation)
	{
		var state = await repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), cancellation);
		var result = await Publisher(repository).PublishAsync(state, Guid.NewGuid(), cancellation: cancellation);
		Assert.True(result.Succeeded, result.Code);
	}
	#endregion
}
