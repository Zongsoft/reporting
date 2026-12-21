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

using System.Security.Claims;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Common;
using Zongsoft.Data;
using Zongsoft.Data.SQLite.Configuration;
using Zongsoft.Data.Transactions;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Storages.Catalogs;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Storages.Tests.Catalogs;

partial class ReportRepositoryTests
{
	[Fact]
	public async Task WriteAndRollbackFailuresAreReportedOnce()
	{
		var token = TestContext.Current.CancellationToken;
		var original = new InvalidOperationException();
		var rollback = new IOException();

		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);

		access.Executed += (_, args, _) =>
		{
			if(args.Context.Name == "Reporting.Catalog.CreateDraft")
			{
				Assert.True(Transaction.Current.Context.Enlist(new FaultedParticipant(rollback)));
				throw original;
			}

			return default;
		};

		var failure = await Assert.ThrowsAsync<OperationException>(() =>
			repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), token).AsTask());

		Assert.Equal("ReportCommitUndetermined", failure.Reason);
		var errors = Assert.IsType<AggregateException>(failure.InnerException).Flatten().InnerExceptions;
		Assert.Collection(errors, error => Assert.Same(original, error), error => Assert.Same(rollback, error));
		Assert.Null(Transaction.Current);
		await using var reader = this.CreateAccess();
		Assert.Null(await new ReportRepository(reader, ACTOR).GetDraftAsync(_workspace, REPORT, token));
	}

	[Fact]
	public async Task ScopedCatalogAndAuditUseTheConfiguredDatabase()
	{
		var token = TestContext.Current.CancellationToken;
		var connection = $"DataSource={this.FilePath};Mode=ReadWrite;Pooling=false;ForeignKeys=true";
		var options = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Reporting:Storage:Connection"] = connection,
		}).Build();

		var services = new ServiceCollection();
		var provider = new DataAccessProvider();
		services.AddSingleton<IDataAccessProvider>(provider);
		services.AddScoped(_ => new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, ACTOR)], "host")));
		new StorageRegistration().Register(services, options);
		await using var host = services.BuildServiceProvider(validateScopes: true);
		var settings = SQLiteConnectionSettingsDriver.Instance.GetSettings(Module.Current.Name, connection);
		await using var accessor = provider.GetAccessor(Module.Current.Name, new DataAccessOptions([settings]));
		Request request;

		await using(var scope = host.CreateAsyncScope())
		{
			var repository = scope.ServiceProvider.GetRequiredService<IReportRepository>();
			Assert.Same(repository, scope.ServiceProvider.GetRequiredService<IReportAuditRepository>());
			var state = await repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), token);
			request = new Request(state, Guid.NewGuid());
			var result = await Publisher(repository).PublishAsync(request, token);
			Assert.True(result.Succeeded, result.Code);
		}

		Assert.False(accessor.IsDisposed);
		await using var reader = this.CreateAccess();
		var receipt = await new ReportRepository(reader, ACTOR).FindAsync(request, token);
		Assert.NotNull(receipt);
		await using var next = host.CreateAsyncScope();
		await VerifyAuditAsync(next.ServiceProvider.GetRequiredService<IReportAuditRepository>(), ACTOR, receipt, token);
	}

	[Fact]
	public async Task RefusesAmbientTransactionsBeforeReadingOrWriting()
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		var state = await repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), token);
		var request = new Request(state, Guid.NewGuid());
		var draft = await repository.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);

		await using(var transaction = new Transaction())
		{
			await Assert.ThrowsAsync<InvalidOperationException>(() => draft.OpenAsync(token).AsTask());
			await Assert.ThrowsAsync<InvalidOperationException>(() => repository.GetPublicationAsync(_workspace, REPORT, token).AsTask());
			await Assert.ThrowsAsync<InvalidOperationException>(() => repository.FindAsync(request, token).AsTask());
			await Assert.ThrowsAsync<InvalidOperationException>(() => ((IReportAuditRepository)repository).GetAsync(_workspace, REPORT, 1, token).AsTask());
			await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveAsync(_workspace, REPORT, 1, new Source("unused.rptj"), token).AsTask());
			Assert.Same(transaction, Transaction.Current);
			Assert.Empty((await transaction.RollbackAsync(token)).Enlistments);
		}

		Assert.Null(Transaction.Current);
		Assert.Equal(state, (await repository.GetDraftAsync(_workspace, REPORT, token))?.State);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CancellationRespectsTheTransactionDecision(bool afterCommit)
	{
		var token = TestContext.Current.CancellationToken;
		using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		var state = await repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), token);
		var request = new Request(state, Guid.NewGuid());
		access.Executed += (_, args, _) =>
		{
			if(args.Context.Name == "Reporting.Catalog.AddAudit")
			{
				if(afterCommit)
				{
					Transaction.Current.Context.Completed += (_, _, _) =>
					{
						source.Cancel();
						throw new InvalidOperationException();
					};
				}
				else
					source.Cancel();
			}

			return default;
		};

		if(afterCommit)
		{
			var result = await Publisher(repository).PublishAsync(request, source.Token);
			Assert.True(result.Succeeded, result.Code);
			Assert.NotNull(result.Receipt);
			Assert.Equal(1, result.Receipt.PublicationVersion);
		}
		else
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Publisher(repository).PublishAsync(request, source.Token).AsTask());

		Assert.True(source.IsCancellationRequested);
		Assert.Null(Transaction.Current);
		await using var fresh = this.CreateAccess();
		var reader = new ReportRepository(fresh, ACTOR);
		Assert.Equal(afterCommit, await reader.FindAsync(request, token) != null);
		Assert.Equal(afterCommit, await reader.GetPublicationAsync(_workspace, REPORT, token) != null);
		Assert.Equal(afterCommit, await ((IReportAuditRepository)reader).GetAsync(_workspace, REPORT, 1, token) != null);
	}

	private sealed class FaultedParticipant(Exception error) : IEnlistment
	{
		public ValueTask<EnlistmentResult> OnEnlistAsync(EnlistmentContext context, CancellationToken cancellation = default) =>
			ValueTask.FromException<EnlistmentResult>(error);
	}
}
