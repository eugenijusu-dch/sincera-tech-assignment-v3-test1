using Microsoft.Extensions.Options;
using Moq;
using Sincera.Policies.Application.Abstractions;
using Sincera.Policies.Application.Policies.Commands.CancelPolicy;
using Sincera.Policies.Application.UnitTests.TestDoubles;
using Sincera.Policies.Domain.Claims;
using Sincera.Policies.Domain.Customers;
using Sincera.Policies.Domain.Exceptions;
using Sincera.Policies.Domain.Policies;
using Xunit;

namespace Sincera.Policies.Application.UnitTests.Policies;

public class CancelPolicyHandlerTests
{
    private static readonly DateOnly Today = new(2026, 5, 20);
    private static readonly DateOnly CancellationDate = new(2026, 7, 1);

    private readonly Mock<IPolicyRepository> _policies = new();
    private readonly Mock<IClaimRepository> _claims = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly FakeClock _clock = new(Today);
    private readonly CancellationPolicy _cancellationPolicy = new();
    private readonly RenewalCreditCalculator _renewalCreditCalculator = new();
    private readonly IOptions<CancellationOptions> _options = Options.Create(new CancellationOptions { AdminFee = 35m });

    [Fact]
    public async Task Cancels_active_policy_and_returns_response()
    {
        var policy = ActivePolicy(renewalCount: 0);
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var response = await NewHandler().Handle(
            new CancelPolicyCommand(policy.Id, CancellationDate, "No longer needed"),
            CancellationToken.None);

        Assert.Equal(policy.Id.Value, response.PolicyId);
        Assert.Equal(CancellationDate, response.EffectiveCancellationDate);
        Assert.True(response.RefundAmount >= 0);
        Assert.Equal(PolicyStatus.Cancelled, policy.Status);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Admin_fee_is_charged_when_fewer_than_two_renewals()
    {
        var policy = ActivePolicy(renewalCount: 1);
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var responseCharged = await NewHandler().Handle(
            new CancelPolicyCommand(policy.Id, policy.EffectiveDate!.Value, "reason"),
            CancellationToken.None);

        // Full-term cancellation at effective date: refund = premium - adminFee
        Assert.Equal(policy.AnnualPremium!.Value - _options.Value.AdminFee, responseCharged.RefundAmount);
    }

    [Fact]
    public async Task Admin_fee_is_waived_for_two_or_more_renewals_with_no_recent_claims()
    {
        var policy = ActivePolicy(renewalCount: 2);
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var response = await NewHandler().Handle(
            new CancelPolicyCommand(policy.Id, policy.EffectiveDate!.Value, "reason"),
            CancellationToken.None);

        // Full-term cancellation at effective date: refund = full premium (no admin fee)
        Assert.Equal(policy.AnnualPremium!.Value, response.RefundAmount);
    }

    [Fact]
    public async Task Admin_fee_is_charged_when_recent_claim_exists_even_with_two_renewals()
    {
        var policy = ActivePolicy(renewalCount: 2);
        var recentClaim = new Claim(
            new ClaimId("CL-1"), policy.Id,
            Today.AddMonths(-3), 500m, "fender bender", false, _clock);
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([recentClaim]);

        var response = await NewHandler().Handle(
            new CancelPolicyCommand(policy.Id, policy.EffectiveDate!.Value, "reason"),
            CancellationToken.None);

        Assert.Equal(policy.AnnualPremium!.Value - _options.Value.AdminFee, response.RefundAmount);
    }

    [Fact]
    public async Task Throws_DomainException_when_policy_not_found()
    {
        _policies.Setup(r => r.GetByIdAsync(It.IsAny<PolicyId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Policy?)null);

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => NewHandler().Handle(
                new CancelPolicyCommand(new PolicyId("nope"), CancellationDate, "reason"),
                CancellationToken.None));

        Assert.Equal("policy.not_found", ex.Code);
    }

    [Fact]
    public async Task Throws_InvalidPolicyTransitionException_when_policy_is_not_active()
    {
        var policy = Policy.Rehydrate(
            new PolicyId("P-1"), new CustomerId("C-1"), PolicyStatus.Cancelled,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            365m, 100m, DateTime.UtcNow, "prior cancel", 0, []);
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);

        await Assert.ThrowsAsync<InvalidPolicyTransitionException>(
            () => NewHandler().Handle(
                new CancelPolicyCommand(policy.Id, CancellationDate, "reason"),
                CancellationToken.None));
    }

    [Fact]
    public async Task Does_not_save_when_policy_not_found()
    {
        _policies.Setup(r => r.GetByIdAsync(It.IsAny<PolicyId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Policy?)null);

        await Assert.ThrowsAsync<DomainException>(
            () => NewHandler().Handle(
                new CancelPolicyCommand(new PolicyId("nope"), CancellationDate, "reason"),
                CancellationToken.None));

        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private CancelPolicyCommandHandler NewHandler() =>
        new(_policies.Object, _claims.Object, _uow.Object, _clock,
            _cancellationPolicy, _renewalCreditCalculator, _options);

    private static Policy ActivePolicy(int renewalCount) =>
        Policy.Rehydrate(
            id: new PolicyId("P-1"),
            customerId: new CustomerId("C-1"),
            status: PolicyStatus.Active,
            effectiveDate: new DateOnly(2026, 1, 1),
            expiryDate: new DateOnly(2026, 12, 31),
            annualPremium: 365m,
            cancellationRefund: null,
            cancelledAtUtc: null,
            cancellationReason: null,
            renewalCount: renewalCount,
            coverages: []);
}
