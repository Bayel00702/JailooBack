using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Notifications;
using Jailoo.Infrastructure.Payments;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jailoo.Tests;

/// <summary>Интеграционные тесты уведомлений и подтверждения. Нужна JAILOO_TEST_DB; без неё пропускаются.</summary>
public class NotificationFlowTests
{
    private const long PartnerChat = 777001;

    private sealed class FakeTelegram : ITelegramClient
    {
        public List<(long Chat, string Text, int Buttons)> Sent { get; } = [];
        public bool IsConfigured => true;
        public string? BotUsername => "test_bot";

        public Task<long?> SendAsync(long chatId, string html, IReadOnlyList<TelegramButton>? buttons, CancellationToken ct)
        {
            Sent.Add((chatId, html, buttons?.Count ?? 0));
            return Task.FromResult<long?>(Sent.Count);
        }
        public Task AnswerCallbackAsync(string callbackId, string? text, CancellationToken ct) => Task.CompletedTask;
        public Task EditTextAsync(long chatId, long messageId, string html, CancellationToken ct) => Task.CompletedTask;
        public Task SetWebhookAsync(string url, string? secret, CancellationToken ct) => Task.CompletedTask;
        public Task DeleteWebhookAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<string> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct) => Task.FromResult("[]");
    }

    private sealed class FakeEmail : IEmailSender
    {
        public List<(string To, string Subject)> Sent { get; } = [];
        public Task SendAsync(string to, string subject, string html, CancellationToken ct)
        {
            Sent.Add((to, subject));
            return Task.CompletedTask;
        }
    }

    private sealed class World : IAsyncDisposable
    {
        public DbContextOptions<AppDbContext> Options { get; private init; } = null!;
        public Guid RegionId, LocationId, PartnerId, PropertyId, UnitId;

        public static async Task<World> CreateAsync(string cs)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
            var tag = Guid.NewGuid().ToString("N")[..8];
            await using var db = new AppDbContext(options);
            var region = new Region { Slug = "n-" + tag, NameRu = "t", NameKy = "t" };
            var location = new Location { Region = region, Slug = "n-" + tag, NameRu = "t", NameKy = "t", IsPublished = true };
            var partner = new Partner
            {
                ProfileId = Guid.NewGuid(), DisplayName = "Тест-партнёр", Phone = "+996700000098",
                Status = PartnerStatus.Active, TelegramChatId = PartnerChat,
            };
            var property = new Property { Partner = partner, Location = location, Type = PropertyType.YurtCamp, NameRu = "t", NameKy = "t", IsPublished = true };
            var unit = new Unit { Property = property, NameRu = "t", NameKy = "t", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 };
            db.AddRange(region, location, partner, property, unit);
            await db.SaveChangesAsync();
            return new World
            {
                Options = options, RegionId = region.Id, LocationId = location.Id,
                PartnerId = partner.Id, PropertyId = property.Id, UnitId = unit.Id,
            };
        }

        public CreateBookingRequestFactory Requests => new(UnitId);

        public async ValueTask DisposeAsync()
        {
            await using var db = new AppDbContext(Options);
            var bookingIds = await db.BookingItems.Where(i => i.UnitId == UnitId).Select(i => i.BookingId).ToListAsync();
            await db.AuditLogs.Where(a => bookingIds.Contains(a.EntityId)).ExecuteDeleteAsync();
            await db.Payments.Where(p => bookingIds.Contains(p.BookingId)).ExecuteDeleteAsync();
            await db.Bookings.Where(b => bookingIds.Contains(b.Id)).ExecuteDeleteAsync(); // booking_notices удалятся каскадом
            await db.Units.Where(u => u.Id == UnitId).ExecuteDeleteAsync();
            await db.Properties.Where(p => p.Id == PropertyId).ExecuteDeleteAsync();
            await db.Partners.Where(p => p.Id == PartnerId).ExecuteDeleteAsync();
            await db.Locations.Where(l => l.Id == LocationId).ExecuteDeleteAsync();
            await db.Regions.Where(r => r.Id == RegionId).ExecuteDeleteAsync();
        }
    }

    private readonly record struct CreateBookingRequestFactory(Guid UnitId)
    {
        public Jailoo.Application.Bookings.CreateBookingRequest For(int daysAhead) => new()
        {
            CheckIn = Clock.Today.AddDays(daysAhead), CheckOut = Clock.Today.AddDays(daysAhead + 2), Adults = 2,
            UnitIds = [UnitId], ContactName = "Тест", ContactPhone = "+996700123456",
        };
    }

    private sealed record Setup(
        BookingService Bookings, PaymentService Payments, MockPaymentProvider Mock, PartnerBookingService Partners);

    private static Setup Build(AppDbContext db)
    {
        var mock = new MockPaymentProvider("test-secret");
        var quotes = new QuoteService(db, new AvailabilityService(db), new PricingService(), new PaymentSettings(PaymentMode.Deposit));
        var bookings = new BookingService(db, quotes, NullLogger<BookingService>.Instance);
        var payments = new PaymentService(db, bookings, mock, NullLogger<PaymentService>.Instance);
        var partners = new PartnerBookingService(db, bookings, payments, NullLogger<PartnerBookingService>.Instance);
        return new Setup(bookings, payments, mock, partners);
    }

    private static async Task<(Guid BookingId, string Code)> PaidBookingAsync(World w, Setup s, int daysAhead)
    {
        var userId = Guid.NewGuid();
        var booking = await s.Bookings.CreateAsync(userId, w.Requests.For(daysAhead), "ru", default);
        var pay = await s.Payments.CreatePaymentAsync(userId, booking.Id, default);
        var body = JsonSerializer.Serialize(new { providerRef = pay.ProviderRef, status = "succeeded", amount = pay.Amount });
        await s.Payments.ProcessWebhookAsync("mock", body, new Dictionary<string, string> { ["X-Signature"] = s.Mock.Sign(body) }, default);
        return (booking.Id, booking.Code);
    }

    private static string? ConnectionString => Environment.GetEnvironmentVariable("JAILOO_TEST_DB");

    [SkippableFact]
    public async Task Partner_gets_one_telegram_message_with_buttons_and_no_duplicates()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var s = Build(db);
        var (_, code) = await PaidBookingAsync(w, s, 30);

        var tg = new FakeTelegram();
        var notifications = new NotificationService(db, tg, new FakeEmail(),
            new TelegramSettings { BotToken = "x" }, NullLogger<NotificationService>.Instance);

        await notifications.RunAsync(default);
        await notifications.RunAsync(default); // повторный запуск не должен дублировать

        var mine = tg.Sent.Where(m => m.Chat == PartnerChat && m.Text.Contains(code)).ToList();
        Assert.Single(mine);
        Assert.Equal(2, mine[0].Buttons);
    }

    [SkippableFact]
    public async Task Confirm_moves_booking_to_confirmed_once_and_foreign_partner_gets_404()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var s = Build(db);
        var (bookingId, _) = await PaidBookingAsync(w, s, 40);

        await Assert.ThrowsAsync<NotFoundException>(() => s.Partners.ConfirmAsync(bookingId, Guid.NewGuid(), null, default));

        var status = await s.Partners.ConfirmAsync(bookingId, w.PartnerId, null, default);
        Assert.Equal(BookingStatus.Confirmed, status);
        Assert.Equal(PartnerItemStatus.Confirmed, await db.BookingItems
            .Where(i => i.BookingId == bookingId).Select(i => i.PartnerStatus).FirstAsync());

        await Assert.ThrowsAsync<ConflictException>(() => s.Partners.ConfirmAsync(bookingId, w.PartnerId, null, default));
    }

    [SkippableFact]
    public async Task Reject_refunds_the_guest_automatically()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var s = Build(db);
        var (bookingId, _) = await PaidBookingAsync(w, s, 50);

        var status = await s.Partners.RejectAsync(bookingId, w.PartnerId, null, default);

        Assert.Equal(BookingStatus.Refunded, status);
        var paid = await db.Payments.Where(p => p.BookingId == bookingId && p.RefundOfPaymentId == null).SumAsync(p => p.Amount);
        var refunded = await db.Payments
            .Where(p => p.BookingId == bookingId && p.RefundOfPaymentId != null && p.Status == PaymentStatus.Refunded)
            .SumAsync(p => p.Amount);
        Assert.True(paid > 0);
        Assert.Equal(paid, refunded);
    }
}
