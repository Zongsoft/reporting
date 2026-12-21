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

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Storages.Snapshots;

namespace Zongsoft.Reporting.Storages.Tests.Snapshots;

public class FileSnapshotStoreTests : IDisposable
{
	#region 私有变量
	private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("reporting-store-");
	private readonly ISnapshotStore.Key _key = new(Guid.NewGuid(), Guid.NewGuid(), 2, Guid.NewGuid());
	#endregion

	#region 文件存储
	[Fact]
	public async Task ReservesBeforeWritingAndReopensOnlyTheExactCandidate()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		var next = new ISnapshotStore.Key(_key.WorkspaceId, _key.RunId, 3, _key.SnapshotId);
		await using var writer = await store.CreateAsync(_key, token);
		await Assert.ThrowsAsync<IOException>(() => store.CreateAsync(_key, token).AsTask());
		Assert.Equal(_key, Assert.Single(await store.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
		Assert.Empty(await store.ScanAsync(Guid.NewGuid(), token).ToListAsync(token));

		await using(var empty = await store.CreateAsync(next, token))
			await empty.SealAsync(token);

		await writer.WriteAsync(0, "abc"u8.ToArray(), token);
		await writer.WriteAsync(1, "def"u8.ToArray(), token);
		await writer.SealAsync(token);
		await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WriteAsync(2, new byte[1], token).AsTask());

		var reopened = new FileSnapshotStore(_home.FullName);

		await using(var first = await reopened.OpenAsync(_key, 0, token))
		await using(var second = await reopened.OpenAsync(_key, 0, token))
		{
			Assert.Equal('a', first.ReadByte());
			Assert.Equal('b', first.ReadByte());
			Assert.Equal('a', second.ReadByte());
		}

		Assert.Equal(2, await reopened.ScanAsync(_key.WorkspaceId, token).CountAsync(token));
		await reopened.DeleteAsync(_key, token);
		await reopened.DeleteAsync(_key, token);
		Assert.Equal(next, Assert.Single(await reopened.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
		await reopened.DeleteAsync(next, token);
		Assert.Empty(await reopened.ScanAsync(_key.WorkspaceId, token).ToListAsync(token));
	}

	[Fact]
	public async Task RefusesOverwriteAndUnexpectedObjectsWithoutRemovingValidParts()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		await using var writer = await store.CreateAsync(_key, token);
		await writer.WriteAsync(0, new byte[2], token);
		var folder = Path.Combine(_home.FullName, _key.ToString());
		var existing = Path.Combine(folder, "00000001.bin");
		await File.WriteAllTextAsync(existing, "existing", token);
		await Assert.ThrowsAnyAsync<IOException>(() => writer.WriteAsync(1, new byte[1], token).AsTask());
		await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SealAsync(token).AsTask());
		Assert.Equal("existing", await File.ReadAllTextAsync(existing, token));
		var unrelated = Path.Combine(folder, "notes.txt");
		await File.WriteAllTextAsync(unrelated, "keep", token);
		await Assert.ThrowsAsync<InvalidDataException>(() => store.DeleteAsync(_key, token).AsTask());
		Assert.True(File.Exists(unrelated));
		Assert.True(File.Exists(existing));
		Assert.True(File.Exists(Path.Combine(folder, "owner")));
		Assert.True(File.Exists(Path.Combine(folder, "00000000.bin")));
	}

	[Fact]
	public async Task InvalidNumbersAndCancellationStopTheWriterAndLeaveDiscoverableCandidates()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		await using var writer = await store.CreateAsync(_key, token);
		await Assert.ThrowsAsync<InvalidDataException>(() => writer.WriteAsync(1, new byte[1], token).AsTask());
		await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SealAsync(token).AsTask());
		await writer.DisposeAsync();
		await store.DeleteAsync(_key, token);

		await using var other = await store.CreateAsync(_key, token);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => other.WriteAsync(0, new byte[1], new CancellationToken(true)).AsTask());
		await Assert.ThrowsAsync<InvalidOperationException>(() => other.SealAsync(token).AsTask());
		await other.DisposeAsync();
		Assert.Equal(_key, Assert.Single(await store.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
	}

	[Fact]
	public async Task ScansOnlyCanonicalNamesAndFindsAnInterruptedCreation()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		Directory.CreateDirectory(Path.Combine(_home.FullName, _key.ToString()));
		Directory.CreateDirectory(Path.Combine(_home.FullName, _key.ToString().Replace("-2-", "-02-")));
		Directory.CreateDirectory(Path.Combine(_home.FullName, _key.WorkspaceId.ToString("N"), "unrelated"));
		Assert.Equal(_key, Assert.Single(await store.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
		await Assert.ThrowsAsync<IOException>(() => store.CreateAsync(_key, token).AsTask());
		await store.DeleteAsync(_key, token);
		Assert.Empty(await store.ScanAsync(_key.WorkspaceId, token).ToListAsync(token));
	}

	[Fact]
	public void RegisteredStoreRequiresAnExplicitPrivateRoot()
	{
		Assert.Throws<ArgumentException>(() => new FileSnapshotStore("relative"));
		Assert.Throws<ArgumentException>(() => new FileSnapshotStore(Path.GetPathRoot(_home.FullName)!));
		var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Reporting:Storage:Snapshots"] = _home.FullName,
		}).Build();
		var services = new ServiceCollection();
		new StorageRegistration().Register(services, configuration);
		using var provider = services.BuildServiceProvider();
		var store = Assert.IsType<FileSnapshotStore>(provider.GetRequiredService<ISnapshotStore>());
		Assert.Same(store, provider.GetRequiredService<ISnapshotStore>());
	}
	#endregion

	#region 资源释放
	public void Dispose() => _home.Delete(true);
	#endregion
}
