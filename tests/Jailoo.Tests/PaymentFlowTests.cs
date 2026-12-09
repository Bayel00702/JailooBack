using System.Text.Json;
using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Payments;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jailoo.Tests;

/// <summary>Интеграционные тесты оплаты. Нужна JAILOO_TEST_DB (см. DoubleBookingTests); без неё пропускаются.</summary>
public class PaymentFlowTests
{
    private sealed class World : IAsyncDisposable
    {
        public DbContextOptions<AppDbContext> Options { get; private init; } = null!;
        public Guid RegionId, LocationId, PartnerId, PropertyId, UnitId;

        public static async Task<World> CreateAsync(string cs)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
            var tag = Guid.NewGuid().ToString("N")[..8];
            await using var db = new AppDbContext(options);
            var region = new Region { Slug = "t-" + tag, NameRu = "t", NameKy = "t" };
            var location = new Location { Region = region, Slug = "t-" + tag, NameRu = "t", NameKy = "t", IsPublished = true };
            var partner = new Partner { ProfileId = Guid.NewGuid(), DisplayName = "t", Phone = "+996700000099", Status = PartnerStatus.Active };
            var property = new Property { Partner = partner, Location = location, Type = PropertyType.YurtCamp, NameRu = "t", NameKy = "t", IsPublished = true };
            var unit = new Unit { Property = property, NameRu = "t", NameKy = "t", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 };
            db.AddRange(region, location, partner, property, unit);
            await db.SaveChangesAsync();
            return new World
            {
                Options = options, RegionId = region.Id, LocationId = location.Id,
                PartnerId = partner.Id, PropertyId = property.Id, UnitId = unit.Id
            };
        }

        public (BookingService Bookings, PaymentService Payments, MockPaymentProvider Mock) Services(AppDbContext db)
        {
            var mock = new MockPaymentProvider("test-secret");
            var quotes = new QuoteService(db, new AvailabilityService(db), new PricingService(), new PaymentSettings(PaymentMode.Deposit));
            var bookings = new BookingService(db, quotes, NullLogger<BookingService>.Instance);
            var payments = new PaymentService(db, bookings, mock, NullLogger<PaymentService>.Instance);
            return (bookings, payments, mock);
        }

        public CreateBookingRequest Request(int daysAhead) => new()
        {
            CheckIn = Clock.Today.AddDays(daysAhead), CheckOut = Clock.Today.AddDays(daysAhead + 2), Adults = 2,
            UnitIds = [UnitId], ContactName = "Тест", ContactPhone = "+996700123456"
        };

        public async ValueTask DisposeAsync()
        {
            await using var db = new AppDbContext(Options);
            var bookingIds = await db.BookingItems.Where(i => i.UnitId == UnitId).Select(i => i.BookingId).ToListAsync();
            await db.AuditLogs.Where(a => bookingIds.Contains(a.EntityId)).ExecuteDeleteAsync();
            await db.Payments.Where(p => bookingIds.Contains(p.BookingId)).ExecuteDeleteAsync();
            await db.Bookings.Where(b => bookingIds.Contains(b.Id)).ExecuteDeleteAsync();
            await db.Units.Where(u => u.Id == UnitId).ExecuteDeleteAsync();
            await db.Properties.Where(p => p.Id == PropertyId).ExecuteDeleteAsync();
            await db.Partners.Where(p => p.Id == PartnerId).ExecuteDeleteAsync();
            await db.Locations.Where(l => l.Id == LocationId).ExecuteDeleteAsync();
            await db.Regions.Where(r => r.Id == RegionId).ExecuteDeleteAsync();
        }
    }

    private static string? ConnectionString => Environment.GetEnvironmentVariable("JAILOO_TEST_DB");

    private static string SucceededBody(string? providerRef, int amount) =>
        JsonSerializer.Serialize(new { providerRef, status = "succeeded", amount });

    [SkippableFact]
    public async Task Repeated_webhook_is_idempotent_and_bad_signature_is_rejected()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var (bookings, payments, mock) = w.Services(db);

        var userId = Guid.NewGuid();
        var booking = await bookings.CreateAsync(userId, w.Request(30), "ru", default);
        var pay = await payments.CreatePaymentAsync(userId, booking.Id, default);
        Assert.Equal(booking.AmountDueOnline, pay.Amount);

        // повторный клик «Оплатить» возвращает тот же платёж
        var again = await payments.CreatePaymentAsync(userId, booking.Id, default);
        Assert.Equal(pay.ProviderRef, again.ProviderRef);

        var body = SucceededBody(pay.ProviderRef, pay.Amount);
        var headers = new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) };
        await payments.ProcessWebhookAsync("mock", body, headers, default);
        await payments.ProcessWebhookAsync("mock", body, headers, default); // повтор

        Assert.Equal("paid", (await bookings.GetAsync(userId, booking.Id, "ru", default)).Status);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.EntityId == booking.Id && a.ToValue == "paid"));
        Assert.Equal(1, await db.Payments.CountAsync(p => p.BookingId == booking.Id));

        await Assert.ThrowsAsync<UnauthorizedException>(() => payments.ProcessWebhookAsync(
            "mock", body, new Dictionary<string, string> { ["X-Signature"] = "bad" }, default));
    }

    [SkippableFact]
    public async Task Late_payment_after_expiry_is_refunded_when_dates_are_taken()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var (bookings, payments, mock) = w.Services(db);

        var user1 = Guid.NewGuid();
        var first = await bookings.CreateAsync(user1, w.Request(40), "ru", default);
        var pay = await payments.CreatePaymentAsync(user1, first.Id, default);

        await bookings.TransitionAsync(first.Id, BookingStatus.Expired, null, null, default); // удержание истекло
        var second = await bookings.CreateAsync(Guid.NewGuid(), w.Request(40), "ru", default); // даты заняли другие

        var body = SucceededBody(pay.ProviderRef, pay.Amount);
        await payments.ProcessWebhookAsync("mock", body, new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) }, default);

        Assert.Equal("refunded", (await bookings.GetAsync(user1, first.Id, "ru", default)).Status);
        Assert.Equal(pay.Amount, await db.Payments
            .Where(p => p.BookingId == first.Id && p.RefundOfPaymentId != null && p.Status == PaymentStatus.Refunded)
            .SumAsync(p => p.Amount));
        Assert.Equal("pending_payment", await db.Bookings.Where(b => b.Id == second.Id)
            .Select(b => b.Status == BookingStatus.PendingPayment ? "pending_payment" : "other").FirstAsync());
    }

    [SkippableFact]
    public async Task Late_payment_after_expiry_restores_booking_when_dates_are_free()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var (bookings, payments, mock) = w.Services(db);

        var userId = Guid.NewGuid();
        var booking = await bookings.CreateAsync(userId, w.Request(50), "ru", default);
        var pay = await payments.CreatePaymentAsync(userId, booking.Id, default);
        await bookings.TransitionAsync(booking.Id, BookingStatus.Expired, null, null, default);

        var body = SucceededBody(pay.ProviderRef, pay.Amount);
        await payments.ProcessWebhookAsync("mock", body, new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) }, default);

        Assert.Equal("paid", (await bookings.GetAsync(userId, booking.Id, "ru", default)).Status);
        Assert.Equal(0, await db.Payments.CountAsync(p => p.BookingId == booking.Id && p.RefundOfPaymentId != null));
    }

    [SkippableFact]
    public async Task Manual_refund_after_cancel_returns_money_once()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var (bookings, payments, mock) = w.Services(db);

        var userId = Guid.NewGuid();
        var booking = await bookings.CreateAsync(userId, w.Request(60), "ru", default);
        var pay = await payments.CreatePaymentAsync(userId, booking.Id, default);
        var body = SucceededBody(pay.ProviderRef, pay.Amount);
        await payments.ProcessWebhookAsync("mock", body, new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) }, default);

        var cancel = await bookings.CancelAsync(userId, booking.Id, default);
        Assert.Equal(booking.AmountDueOnline, cancel.RefundAmount); // за 60 дней — полный возврат

        // возврат до отмены недоступен, после — работает; лишнее превышает остаток
        var refund = await payments.RefundBookingAsync(booking.Id, null, Guid.NewGuid(), "test", default);
        Assert.Equal(booking.AmountDueOnline, refund.RefundedAmount);
        Assert.Equal("refunded", refund.BookingStatus);

        await Assert.ThrowsAsync<ValidationException>(() => payments.RefundBookingAsync(booking.Id, 1, Guid.NewGuid(), "again", default));
    }
}
