using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Payments;
using Jailoo.Infrastructure.Payments;
using Xunit;

namespace Jailoo.Tests;

public class PaymentProviderTests
{
    private readonly MockPaymentProvider _sut = new("test-secret");

    private static string Body(string providerRef, string status, int? amount = null) =>
        JsonSerializer.Serialize(new { providerRef, status, amount });

    private Dictionary<string, string> Headers(string body) => new() { ["x-signature"] = _sut.Sign(body) };

    [Fact]
    public async Task Valid_signature_succeeded_event_is_parsed()
    {
        var body = Body("mock_1", "succeeded", 1798);
        var ev = await _sut.HandleWebhookAsync(body, Headers(body), CancellationToken.None);
        Assert.Equal("mock_1", ev.ProviderRef);
        Assert.Equal(ProviderPaymentStatus.Succeeded, ev.Status);
        Assert.Equal(1798, ev.Amount);
    }

    [Fact]
    public async Task Failed_status_is_parsed_and_amount_is_optional()
    {
        var body = JsonSerializer.Serialize(new { providerRef = "mock_2", status = "failed" });
        var ev = await _sut.HandleWebhookAsync(body, Headers(body), CancellationToken.None);
        Assert.Equal(ProviderPaymentStatus.Failed, ev.Status);
        Assert.Null(ev.Amount);
    }

    [Fact]
    public async Task Wrong_or_missing_signature_is_rejected_with_401()
    {
        var body = Body("mock_1", "succeeded", 1798);
        var bad = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _sut.HandleWebhookAsync(body, new Dictionary<string, string> { ["X-Signature"] = "deadbeef" }, CancellationToken.None));
        Assert.Equal(401, bad.Status);
        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _sut.HandleWebhookAsync(body, new Dictionary<string, string>(), CancellationToken.None));
    }

    [Fact]
    public async Task Tampered_body_is_rejected()
    {
        var body = Body("mock_1", "succeeded", 1798);
        var headers = Headers(body);
        var tampered = Body("mock_1", "succeeded", 1);
        await Assert.ThrowsAsync<UnauthorizedException>(() => _sut.HandleWebhookAsync(tampered, headers, CancellationToken.None));
    }

    [Fact]
    public async Task Signed_garbage_gives_validation_error()
    {
        const string body = "not json";
        await Assert.ThrowsAsync<ValidationException>(() => _sut.HandleWebhookAsync(body, Headers(body), CancellationToken.None));
    }

    [Fact]
    public async Task Create_and_refund_return_references()
    {
        var created = await _sut.CreatePaymentAsync(new CreatePaymentCommand(Guid.NewGuid(), Guid.NewGuid(), "JL-27-0612-AAAA", 1798), CancellationToken.None);
        Assert.StartsWith("mock_", created.ProviderRef);
        var refund = await _sut.RefundAsync(created.ProviderRef, 1798, CancellationToken.None);
        Assert.StartsWith("mockrefund_", refund.RefundRef);
    }
}
