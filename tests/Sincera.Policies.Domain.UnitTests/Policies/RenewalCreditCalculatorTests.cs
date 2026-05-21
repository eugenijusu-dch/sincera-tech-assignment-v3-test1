using Sincera.Policies.Domain.Claims;
using Sincera.Policies.Domain.Customers;
using Sincera.Policies.Domain.Policies;
using Sincera.Policies.Domain.UnitTests.TestDoubles;
using Xunit;

namespace Sincera.Policies.Domain.UnitTests.Policies;

public class RenewalCreditCalculatorTests
{
    private static readonly CustomerId CustomerId = new("C-T");
    private static readonly PolicyId PolicyId = new("P-T");

    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 125)]
    [InlineData(3, 175)]
    [InlineData(5, 225)]
    [InlineData(7, 225)]
    [InlineData(20, 225)]
    public void Tenure_credit_capped_at_five_renewals(int renewalCount, decimal expectedCredit)
    {
        var calc = new RenewalCreditCalculator();
        var policy = SeededPolicy(renewalCount: renewalCount);

        var credit = calc.ComputeRenewalCredit(policy, 5_000m, []);

        Assert.Equal(expectedCredit, credit);
    }

    [Fact]
    public void No_credit_when_new_premium_below_minimum()
    {
        var calc = new RenewalCreditCalculator();
        var policy = SeededPolicy(renewalCount: 3);

        var credit = calc.ComputeRenewalCredit(policy, 200m, []);

        Assert.Equal(0m, credit);
    }

    [Fact]
    public void Claim_inside_term_removes_claim_free_credit()
    {
        var calc = new RenewalCreditCalculator();
        var policy = SeededPolicy(renewalCount: 3);
        var claim = new Claim(
            new ClaimId("C-1"), PolicyId, policy.EffectiveDate!.Value.AddDays(50), 1_000m,
            "test", false, new FixedClock(new DateOnly(2026, 5, 20)));

        var credit = calc.ComputeRenewalCredit(policy, 5_000m, [claim]);

        Assert.Equal(3 * 25m, credit);
    }

    [Theory]
    // (renewalCount, recentClaimCount, expectedWaive) — "recent" = within last 12 months
    [InlineData(0, 0, false)] // no renewals, no claims → denied (below threshold)
    [InlineData(1, 0, false)] // 1 renewal, no claims → denied (below threshold)
    [InlineData(2, 0, true)]  // 2 renewals (at threshold), no claims → waived
    [InlineData(3, 0, true)]  // above threshold, no claims → waived
    [InlineData(5, 0, true)]  // many renewals, no claims → waived
    [InlineData(2, 1, false)] // at threshold but one recent claim → denied
    [InlineData(3, 1, false)] // above threshold, single recent claim → denied
    [InlineData(5, 3, false)] // many renewals, multiple recent claims → denied
    [InlineData(1, 1, false)] // both conditions fail → denied
    public void ComputeRefundEligibility_by_renewals_and_recent_claim_count(
        int renewalCount, int recentClaimCount, bool expectedWaive)
    {
        var calc = new RenewalCreditCalculator();
        var clock = new FixedClock(new DateOnly(2026, 5, 20));
        var policy = SeededPolicy(renewalCount: renewalCount);
        var claims = Enumerable.Range(0, recentClaimCount)
            .Select(i => new Claim(
                new ClaimId($"C-{i}"), PolicyId, clock.Today.AddMonths(-3), 1_000m,
                "recent claim", false, clock))
            .ToList();

        var eligibility = calc.ComputeRefundEligibility(policy, claims, clock);

        Assert.Equal(expectedWaive, eligibility.WaiveAdminFee);
    }

    private static Policy SeededPolicy(int renewalCount)
    {
        var today = new DateOnly(2026, 5, 20);
        return Policy.Rehydrate(
            id: PolicyId,
            customerId: CustomerId,
            status: PolicyStatus.Active,
            effectiveDate: today.AddDays(-180),
            expiryDate: today.AddDays(185),
            annualPremium: 1_000m,
            cancellationRefund: null,
            cancelledAtUtc: null,
            cancellationReason: null,
            renewalCount: renewalCount,
            coverages: []);
    }
}
