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

using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Security;
using Zongsoft.Reporting.Rendering;
using Zongsoft.Reporting.Subscriptions;
using Zongsoft.Reporting.Subscriptions.Scheduling;

namespace Zongsoft.Reporting.Tests.Runtime;

public class DomainRepositoryTests
{
	[Fact]
	public void PolicyKeysSeparateWorkspacesResourcesAndActions()
	{
		var workspace = Guid.NewGuid();
		var key = new IPolicyBindingRepository.Key(workspace, "reports/daily", "View");
		var same = new IPolicyBindingRepository.Key(workspace, "reports/daily", "View");
		var binding = new IPolicyBindingRepository.Binding(key, "policies/regional", 7);

		Assert.Equal(key, same);
		Assert.Equal(key.GetHashCode(), same.GetHashCode());
		Assert.NotEqual(key, new IPolicyBindingRepository.Key(Guid.NewGuid(), key.Resource, key.Action));
		Assert.NotEqual(key, new IPolicyBindingRepository.Key(workspace, "reports/Daily", key.Action));
		Assert.NotEqual(key, new IPolicyBindingRepository.Key(workspace, key.Resource, "view"));
		Assert.Equal(same, binding.Key);
		Assert.Equal("policies/regional", binding.Policy);
		Assert.Equal(7, binding.Version);
		Assert.DoesNotContain(binding.Policy, binding.ToString());
	}

	[Fact]
	public void RejectsInvalidPolicyReferencesAndIncompleteKeys()
	{
		var workspace = Guid.NewGuid();
		var key = new IPolicyBindingRepository.Key(workspace, "reports/daily", "View");

		Assert.Throws<ArgumentOutOfRangeException>(() => new IPolicyBindingRepository.Key(Guid.Empty, key.Resource, key.Action));
		Assert.Throws<ArgumentException>(() => new IPolicyBindingRepository.Key(workspace, "*", key.Action));
		Assert.Throws<ArgumentException>(() => new IPolicyBindingRepository.Key(workspace, key.Resource, "View/Export"));
		Assert.Throws<ArgumentNullException>(() => new IPolicyBindingRepository.Binding(null!, "regional", 1));
		Assert.Throws<ArgumentException>(() => new IPolicyBindingRepository.Binding(key, " ", 1));
	}

	[Fact]
	public void SubscriptionTriggersPreserveDisabledStateAndSubjectIdentity()
	{
		var key = new SubscriptionKey(Guid.NewGuid(), Guid.NewGuid());
		var disabled = new ISubscriptionRepository.Trigger(key, "daily", "employee@site", false, 9);
		var enabled = new ISubscriptionRepository.Trigger(key, "daily", "employee@site", true, 10);

		Assert.Equal(key, disabled.Key);
		Assert.NotEqual(new SubscriptionKey(Guid.NewGuid(), key.SubscriptionId), disabled.Key);
		Assert.Equal("daily", disabled.ReportId);
		Assert.Equal("employee@site", disabled.SubjectId);
		Assert.False(disabled.Enabled);
		Assert.Equal(9, disabled.Version);
		Assert.True(enabled.Enabled);
		Assert.Equal(10, enabled.Version);
		Assert.DoesNotContain(disabled.SubjectId, disabled.ToString());
	}

	[Fact]
	public void RejectsIncompleteSubscriptionAndSubjectIdentities()
	{
		var key = new SubscriptionKey(Guid.NewGuid(), Guid.NewGuid());

		Assert.Throws<ArgumentNullException>(() => new ISubscriptionRepository.Trigger(null!, "daily", "user", true, 1));
		Assert.Throws<ArgumentException>(() => new ISubscriptionRepository.Trigger(new(Guid.Empty, key.SubscriptionId), "daily", "user", true, 1));
		Assert.Throws<ArgumentException>(() => new ISubscriptionRepository.Trigger(new(key.WorkspaceId, Guid.Empty), "daily", "user", true, 1));
		Assert.Throws<ArgumentException>(() => new ISubscriptionRepository.Trigger(key, "bad report", "user", true, 1));
		Assert.Throws<ArgumentException>(() => new ISubscriptionRepository.Trigger(key, "daily", " ", true, 1));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ISubscriptionRepository.Trigger(key, "daily", new string('a', 129), true, 1));
	}

	[Theory]
	[InlineData(0L)]
	[InlineData(-1L)]
	public void RejectsNonPositiveConcurrencyVersions(long version)
	{
		var workspace = Guid.NewGuid();
		var policy = new IPolicyBindingRepository.Key(workspace, "reports/daily", "View");
		var subscription = new SubscriptionKey(workspace, Guid.NewGuid());

		Assert.Throws<ArgumentOutOfRangeException>(() => new IPolicyBindingRepository.Binding(policy, "regional", version));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ISubscriptionRepository.Trigger(subscription, "daily", "user", false, version));
	}

	[Fact]
	public async Task RenderingRechecksTheOriginalLeaseAndAttemptBeforeReading()
	{
		var cancellation = TestContext.Current.CancellationToken;
		var snapshot = new SnapshotManifest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "daily", 3, []);
		var request = new RenderRequest(snapshot.WorkspaceId, snapshot.RunId, Guid.NewGuid(), snapshot.SnapshotId, "daily", 3, "pdf", 1);
		var retry = new RenderRequest(snapshot.WorkspaceId, snapshot.RunId, request.OutputId, snapshot.SnapshotId, "daily", 3, "pdf", 2);
		var other = new RenderRequest(Guid.NewGuid(), snapshot.RunId, request.OutputId, snapshot.SnapshotId, "daily", 3, "pdf", 1);
		var original = new OutputLease(Guid.NewGuid(), request, DateTimeOffset.UtcNow.AddMinutes(5));
		var repository = new Outputs { Current = original };
		var input = Bind(repository);

		await input.ValidateAsync(request, cancellation);
		await Assert.ThrowsAsync<InvalidOperationException>(() => input.ValidateAsync(retry, cancellation).AsTask());
		await Assert.ThrowsAsync<InvalidOperationException>(() => input.ValidateAsync(other, cancellation).AsTask());

		repository.Current = new OutputLease(Guid.NewGuid(), request, original.ExpiresAt);
		await Assert.ThrowsAsync<InvalidOperationException>(() => input.ValidateAsync(request, cancellation).AsTask());

		repository.Current = null;
		await Assert.ThrowsAsync<InvalidOperationException>(() => input.ValidateAsync(request, cancellation).AsTask());

		RenderInput Bind(IOutputRepository outputs) => new(snapshot, original.Id,
			token => outputs.GetLeaseAsync(request, token), (_, _) => throw new InvalidOperationException());
	}

	private sealed class Outputs : IOutputRepository
	{
		public OutputLease? Current { get; set; }

		public ValueTask<OutputLease?> GetLeaseAsync(RenderRequest request, CancellationToken cancellation = default)
		{
			cancellation.ThrowIfCancellationRequested();
			var lease = this.Current;

			return ValueTask.FromResult(lease != null && lease.Request == request && lease.ExpiresAt > DateTimeOffset.UtcNow ? lease : null);
		}
	}
}
