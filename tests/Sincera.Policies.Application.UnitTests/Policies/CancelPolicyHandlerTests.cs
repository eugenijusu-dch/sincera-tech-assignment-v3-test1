using Microsoft.Extensions.Options;
using Moq;
using Sincera.Policies.Application.Abstractions;
using Sincera.Policies.Application.Policies.Commands.CancelPolicy;
using Sincera.Policies.Application.UnitTests.TestDoubles;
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
    public async Task Cancels_active_policy_and_persists_changes()
    {
        var policy = ActivePolicy();
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var response = await NewHandler().Handle(
            new CancelPolicyCommand(policy.Id, CancellationDate, "No longer needed"),
            CancellationToken.None);

        Assert.Equal(policy.Id.Value, response.PolicyId);
        Assert.Equal(CancellationDate, response.EffectiveCancellationDate);
        Assert.Equal(PolicyStatus.Cancelled, policy.Status);
        Assert.Equal(response.RefundAmount, policy.CancellationRefund);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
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
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Bubbles_ConcurrentUpdateException_when_save_detects_conflict()
    {
        var policy = ActivePolicy();
        _policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrentUpdateException("Policy", policy.Id.Value));

        await Assert.ThrowsAsync<ConcurrentUpdateException>(
            () => NewHandler().Handle(
                new CancelPolicyCommand(policy.Id, CancellationDate, "reason"),
                CancellationToken.None));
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

        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private CancelPolicyCommandHandler NewHandler() =>
        new(_policies.Object, _claims.Object, _uow.Object, _clock,
            _cancellationPolicy, _renewalCreditCalculator, _options);

    private static Policy ActivePolicy() =>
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
            renewalCount: 0,
            coverages: []);
}
