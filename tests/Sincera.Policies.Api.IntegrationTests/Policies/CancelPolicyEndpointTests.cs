using System.Net;
using System.Net.Http.Json;
using Moq;
using Sincera.Policies.Application.Policies.Commands.CancelPolicy;
using Sincera.Policies.Domain.Customers;
using Sincera.Policies.Domain.Policies;
using Xunit;

namespace Sincera.Policies.Api.IntegrationTests.Policies;

public class CancelPolicyEndpointTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public CancelPolicyEndpointTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.ResetMocks();
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task POST_cancel_returns_200_with_refund_amount()
    {
        var policy = ActivePolicy();
        _factory.Policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _factory.Claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var response = await _client.PostAsJsonAsync(
            "/api/policies/P-1/cancel",
            new { effectiveCancellationDate = "2026-07-01", reason = "No longer needed" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CancelPolicyResponse>();
        Assert.NotNull(body);
        Assert.Equal("P-1", body!.PolicyId);
        Assert.Equal(new DateOnly(2026, 7, 1), body.EffectiveCancellationDate);
        // 365 * 183/364 (unused days 2026-07-01..2026-12-31) - 35 admin fee, banker's rounding → 149
        Assert.Equal(149m, body.RefundAmount);
        _factory.UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task POST_cancel_returns_409_when_policy_is_not_active()
    {
        var policy = Policy.Rehydrate(
            new PolicyId("P-draft"), new CustomerId("C-1"), PolicyStatus.Draft,
            null, null, null, null, null, null, 0, []);
        _factory.Policies.Setup(r => r.GetByIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync(policy);
        _factory.Claims.Setup(r => r.GetByPolicyIdAsync(policy.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var response = await _client.PostAsJsonAsync(
            "/api/policies/P-draft/cancel",
            new { effectiveCancellationDate = "2026-07-01", reason = "reason" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task POST_cancel_returns_404_when_policy_not_found()
    {
        _factory.Policies.Setup(r => r.GetByIdAsync(It.IsAny<PolicyId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Policy?)null);

        var response = await _client.PostAsJsonAsync(
            "/api/policies/missing/cancel",
            new { effectiveCancellationDate = "2026-07-01", reason = "reason" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task POST_cancel_returns_400_when_reason_is_empty()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/policies/P-1/cancel",
            new { effectiveCancellationDate = "2026-07-01", reason = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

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
