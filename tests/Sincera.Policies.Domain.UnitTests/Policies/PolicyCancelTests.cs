using Sincera.Policies.Domain.Customers;
using Sincera.Policies.Domain.Exceptions;
using Sincera.Policies.Domain.Policies;
using Sincera.Policies.Domain.Policies.Events;
using Sincera.Policies.Domain.UnitTests.TestDoubles;
using Xunit;

namespace Sincera.Policies.Domain.UnitTests.Policies;

public class PolicyCancelTests
{
    private static readonly DateOnly Today = new(2026, 5, 20);
    private static readonly CustomerId CustomerId = new("C-T");
    private static readonly FixedClock Clock = new(Today);

    [Fact]
    public void Cancel_transitions_active_policy_to_cancelled()
    {
        var policy = ActivePolicy();

        policy.Cancel(Today, "No longer needed", 100m, Clock);

        Assert.Equal(PolicyStatus.Cancelled, policy.Status);
    }

    [Fact]
    public void Cancel_records_refund_reason_and_timestamp()
    {
        var policy = ActivePolicy();

        policy.Cancel(Today, "No longer needed", 150m, Clock);

        Assert.Equal(150m, policy.CancellationRefund);
        Assert.Equal("No longer needed", policy.CancellationReason);
        Assert.Equal(Clock.UtcNow, policy.CancelledAtUtc);
    }

    [Fact]
    public void Cancel_raises_PolicyCancelled_event()
    {
        var policy = ActivePolicy();

        policy.Cancel(Today, "No longer needed", 100m, Clock);

        var ev = Assert.Single(policy.DomainEvents.OfType<PolicyCancelled>());
        Assert.Equal(policy.Id, ev.PolicyId);
        Assert.Equal(policy.CustomerId, ev.CustomerId);
        Assert.Equal(Today, ev.EffectiveCancellationDate);
        Assert.Equal(100m, ev.RefundAmount);
        Assert.Equal("No longer needed", ev.Reason);
    }

    [Theory]
    [InlineData(PolicyStatus.Draft)]
    [InlineData(PolicyStatus.Cancelled)]
    [InlineData(PolicyStatus.Expired)]
    public void Cancel_throws_InvalidPolicyTransitionException_when_not_active(PolicyStatus status)
    {
        var policy = PolicyWithStatus(status);

        var ex = Assert.Throws<InvalidPolicyTransitionException>(
            () => policy.Cancel(Today, "reason", 0m, Clock));

        Assert.Equal(PolicyStatus.Cancelled, ex.ToStatus);
    }

    private static Policy ActivePolicy() =>
        Policy.Rehydrate(
            id: new PolicyId("P-T"),
            customerId: CustomerId,
            status: PolicyStatus.Active,
            effectiveDate: new DateOnly(2026, 1, 1),
            expiryDate: new DateOnly(2026, 12, 31),
            annualPremium: 365m,
            cancellationRefund: null,
            cancelledAtUtc: null,
            cancellationReason: null,
            renewalCount: 0,
            coverages: []);

    private static Policy PolicyWithStatus(PolicyStatus status) =>
        Policy.Rehydrate(
            id: new PolicyId("P-T"),
            customerId: CustomerId,
            status: status,
            effectiveDate: status == PolicyStatus.Draft ? null : new DateOnly(2026, 1, 1),
            expiryDate: status == PolicyStatus.Draft ? null : new DateOnly(2026, 12, 31),
            annualPremium: status == PolicyStatus.Draft ? null : 365m,
            cancellationRefund: null,
            cancelledAtUtc: null,
            cancellationReason: null,
            renewalCount: 0,
            coverages: []);
}
