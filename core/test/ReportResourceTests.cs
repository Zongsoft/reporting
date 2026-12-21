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

namespace Zongsoft.Reporting.Tests;

public class ReportResourceTests
{
	[Fact]
	public void ResourceIdentityUsesNameAndTypeOnly()
	{
		var resource = new ReportResource("Logo", "Image");
		var other = new ReportResource("Logo", "image", "Alternative");
		Assert.True(resource == other);
		Assert.Equal(resource.GetHashCode(), other.GetHashCode());
		Assert.NotEqual(resource, new ReportResource("Logo", "Font"));
		Assert.False(null == resource);
		Assert.False(resource.Equals(null));
		resource.Dictionary.Add("small", new ReportResourceEntry("small", "image/png", new byte[] { 1 }));
		Assert.Empty(other.Dictionary);
		Assert.Throws<ArgumentException>(() => new ReportResource(" ", "Image"));
	}

	[Fact]
	public void ResourceNamesAndEntryKeysUseOrdinalIdentity()
	{
		var logo = new ReportResource("Logo", "image");
		var alternate = new ReportResource("logo", "image");
		var resources = new HashSet<ReportResource> { logo, alternate, new("Logo", "IMAGE") };
		Assert.NotEqual(logo, alternate);
		Assert.Equal(2, resources.Count);

		logo.Dictionary.Add("Logo", new ReportResourceEntry("Logo", "image/png", 1));
		Assert.False(logo.Dictionary.ContainsKey("logo"));
		logo.Dictionary.Add("logo", new ReportResourceEntry("logo", "image/png", 2));
		Assert.Equal(2, logo.Dictionary.Count);
	}

	[Fact]
	public void MissingArchiveCannotBeReportedAsAHit()
	{
		using var stream = new MemoryStream();
		Assert.Throws<ArgumentException>("archive", () => new ReportArchiveResult(default));
		Assert.Throws<ArgumentException>("archive", () => new ReportArchiveResult(default, stream));
		Assert.True(stream.CanRead);
	}

	[Fact]
	public async Task DescriptorOpensIndependentReadOnlyStreams()
	{
		var file = Path.GetTempFileName();
		var token = TestContext.Current.CancellationToken;

		try
		{
			await File.WriteAllTextAsync(file, "sample", token);
			var report = new FileReportDescriptor(file);
			var explicitKey = new FileReportDescriptor("daily", null, "xml", file);
			Assert.Equal("daily", explicitKey.Key);
			Assert.Equal("xml", explicitKey.Type);
			Assert.Equal(report.FilePath, report.Key);
			Assert.Equal(Path.GetFileName(file), report.Name);

			await using var first = await report.OpenAsync(token);
			Assert.False(first.CanWrite);
			Assert.Equal('s', first.ReadByte());
			await using var second = await explicitKey.OpenAsync(token);
			Assert.Equal('s', second.ReadByte());
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.OpenAsync(new CancellationToken(true)).AsTask());
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task ArchiveDistinguishesNotFoundMetadataAndStream()
	{
		Assert.Null(default(ReportArchiveResult).Archive);
		Assert.Null(default(ReportArchiveResult).Stream);
		var archive = new ReportArchive("daily", "Daily", "pdf");
		var metadata = new ReportArchiveResult(archive);
		Assert.Equal(archive, metadata.Archive);
		Assert.Null(metadata.Stream);
		var stream = new MemoryStream();
		var result = new ReportArchiveResult(archive, stream);

		await using(result.Stream)
			Assert.Same(stream, result.Stream);

		Assert.Throws<ArgumentException>("stream", () => new ReportArchiveResult(archive, stream));
	}
}
