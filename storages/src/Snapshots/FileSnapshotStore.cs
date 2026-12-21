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

using System.Globalization;
using System.Runtime.CompilerServices;

using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Storages.Snapshots;

/// <summary>基于本地文件系统的不可覆盖快照存储。根目录应只允许受信工作器访问。</summary>
public sealed partial class FileSnapshotStore : ISnapshotStore
{
	#region 静态变量
	private static readonly IO.IFileSystem _system = IO.LocalFileSystem.Instance;
	private static readonly byte[] _marker = "S1"u8.ToArray();
	#endregion

	#region 私有变量
	private readonly string _root;
	#endregion

	#region 构造函数
	/// <summary>指定固定的本地私有目录。支持本地绝对路径和 zfs.local 虚拟路径。</summary>
	public FileSnapshotStore(string root)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(root);

		if(root.StartsWith("zfs.local:", StringComparison.OrdinalIgnoreCase))
			root = IO.LocalFileSystem.GetLocalPath(root);

		if(!Path.IsPathFullyQualified(root) || OperatingSystem.IsWindows() && Path.GetPathRoot(root)?.Length != 3)
			throw new ArgumentException(Properties.Resources.Snapshot_Root_Message, nameof(root));

		var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

		if(path == Path.GetPathRoot(path))
			throw new ArgumentException(Properties.Resources.Snapshot_Root_Message, nameof(root));

		_root = OperatingSystem.IsWindows() ? "/" + path.Remove(1, 1).Replace('\\', '/') : path;

		if(!string.Equals(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(IO.LocalFileSystem.GetLocalPath(_root))),
			OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
			throw new ArgumentException(Properties.Resources.Snapshot_Root_Message, nameof(root));

		CheckDirectory(_root);
	}
	#endregion

	#region 公共方法
	/// <inheritdoc/>
	public async ValueTask<ISnapshotStore.IWriter> CreateAsync(ISnapshotStore.Key key, CancellationToken cancellation = default)
	{
		key.Validate();
		cancellation.ThrowIfCancellationRequested();
		var directory = $"{_root}/{key}";

		if(CheckDirectory(directory))
			throw new IOException(Properties.Resources.Snapshot_Conflict_Message);

		await _system.Directory.CreateAsync(directory, cancellation);

		// 并发创建目录可能同时成功，只有独占创建标记的写端才能继续。
		await PutAsync(directory, "owner", _marker, cancellation);
		return new Writer(directory);
	}

	/// <inheritdoc/>
	public ValueTask<Stream> OpenAsync(ISnapshotStore.Key key, int part, CancellationToken cancellation = default)
	{
		key.Validate();
		ArgumentOutOfRangeException.ThrowIfNegative(part);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(part, ISnapshotStore.MAXIMUM_PARTS);
		cancellation.ThrowIfCancellationRequested();
		var directory = $"{_root}/{key}";
		CheckDirectory(directory);
		var path = directory + "/" + GetName(part);
		CheckFile(File.GetAttributes(IO.LocalFileSystem.GetLocalPath(path)));
		return _system.File.OpenAsync(path, FileMode.Open, FileAccess.Read, FileShare.Read, null, cancellation);
	}

	/// <inheritdoc/>
	public async IAsyncEnumerable<ISnapshotStore.Key> ScanAsync(Guid workspaceId, [EnumeratorCancellation] CancellationToken cancellation = default)
	{
		if(workspaceId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Snapshot_Unsafe_Message, nameof(workspaceId));

		cancellation.ThrowIfCancellationRequested();
		var directory = $"{_root}/{workspaceId:N}";

		if(!CheckDirectory(directory))
			yield break;

		await foreach(var item in _system.Directory.GetDirectoriesAsync(directory, null, false, cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			var fields = item.Name.Split('-');

			if(fields.Length != 3 || !Guid.TryParseExact(fields[0], "N", out var run) || run == Guid.Empty ||
				!int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int attempt) || attempt < 1 ||
				!Guid.TryParseExact(fields[2], "N", out var id) || id == Guid.Empty)
				continue;

			var key = new ISnapshotStore.Key(workspaceId, run, attempt, id);

			if($"{workspaceId:N}/{item.Name}" == key.ToString() && CheckDirectory($"{_root}/{key}"))
				yield return key;
		}

		cancellation.ThrowIfCancellationRequested();
	}

	/// <inheritdoc/>
	public async ValueTask DeleteAsync(ISnapshotStore.Key key, CancellationToken cancellation = default)
	{
		key.Validate();
		cancellation.ThrowIfCancellationRequested();
		var directory = $"{_root}/{key}";

		if(!CheckDirectory(directory))
			return;

		// 先验证整个目录。禁止递归清理，任何未知对象均保留现场。
		var local = new DirectoryInfo(IO.LocalFileSystem.GetLocalPath(directory));
		var parts = new List<int>();

		foreach(var item in local.EnumerateFileSystemInfos())
		{
			cancellation.ThrowIfCancellationRequested();
			CheckFile(item.Attributes);

			if(item.Name == "owner")
				continue;

			if(item.Name.Length != 12 || !item.Name.EndsWith(".bin", StringComparison.Ordinal) ||
				!int.TryParse(item.Name.AsSpan(0, 8), NumberStyles.None, CultureInfo.InvariantCulture, out int part) ||
				part >= ISnapshotStore.MAXIMUM_PARTS || item.Name != GetName(part))
				throw new InvalidDataException(Properties.Resources.Snapshot_Unsafe_Message);

			parts.Add(part);
		}

		foreach(int part in parts)
			await _system.File.DeleteAsync(directory + "/" + GetName(part), cancellation);

		await _system.File.DeleteAsync(directory + "/owner", cancellation);
		cancellation.ThrowIfCancellationRequested();

		try
		{
			local.Delete(false);
		}
		catch(DirectoryNotFoundException) { }
	}
	#endregion

	#region 私有方法
	private static string GetName(int part) => FormattableString.Invariant($"{part:D8}.bin");

	private static bool CheckDirectory(string path)
	{
		var directory = new DirectoryInfo(IO.LocalFileSystem.GetLocalPath(path));
		bool exists = directory.Exists;

		for(var current = directory; current != null; current = current.Parent)
		{
			if(current.LinkTarget != null || current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
				throw new InvalidDataException(Properties.Resources.Snapshot_Unsafe_Message);
		}

		return exists;
	}

	private static void CheckFile(FileAttributes attributes)
	{
		if((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
			throw new InvalidDataException(Properties.Resources.Snapshot_Unsafe_Message);
	}

	private static async ValueTask PutAsync(string directory, string name, ReadOnlyMemory<byte> content, CancellationToken cancellation)
	{
		if(!CheckDirectory(directory))
			throw new DirectoryNotFoundException();

		await using var stream = await _system.File.OpenAsync(directory + "/" + name,
			FileMode.CreateNew, FileAccess.Write, FileShare.None, null, cancellation);
		await stream.WriteAsync(content, cancellation);
		await stream.FlushAsync(cancellation);

		if(stream is FileStream file)
			file.Flush(true);
	}
	#endregion
}
