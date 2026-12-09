using System.Text.Json;
using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Application.Cabinet;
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

/// <summary>Интеграционные тесты кабинета хозяина. Нужна JAILOO_TEST_DB; без неё пропускаются.</summary>
public class PartnerCabinetFlowTests
{
    private sealed class World : IAsyncDisposable
    {
        public DbContextOptions<AppDbContext> Options { get; private init; } = null!;
        public Guid RegionId, LocationId, PartnerId, PropertyId, UnitId;
        public Guid ProfileId { get; private init; }

        public static async Task<World> CreateAsync(string cs)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
            var tag = Guid.NewGuid().ToString("N")[..8];
            await using var db = new AppDbContext(options);
            var region = new Region { Slug = "c-" + tag, NameRu = "t", NameKy = "t" };
            var location = new Location { Region = region, Slug = "c-" + tag, NameRu = "Тест", NameKy = "Тест", IsPublished = true };
            var partner = new Partner { ProfileId = Guid.NewGuid(), DisplayName = "Кабинет-тест", Phone = "+996700000097", Status = PartnerStatus.Active };
            var property = new Property { Partner = partner, Location = location, Type = PropertyType.YurtCamp, NameRu = "t", NameKy = "t", IsPublished = true };
            var unit = new Unit { Property = property, NameRu = "t", NameKy = "t", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 };
            db.AddRange(region, location, partner, property, unit);
            await db.SaveChangesAsync();
            return new World
            {
                Options = options, RegionId = region.Id, LocationId = location.Id, PartnerId = partner.Id,
                PropertyId = property.Id, UnitId = unit.Id, ProfileId = partner.ProfileId,
            };
        }

        public CreateBookingRequest Request(int daysAhead) => new()
        {
            CheckIn = Clock.Today.AddDays(daysAhead), CheckOut = Clock.Today.AddDays(daysAhead + 2), Adults = 2,
            UnitIds = [UnitId], ContactName = "Тест", ContactPhone = "+996700123456",
        };

        public async ValueTask DisposeAsync()
        {
            await using var db = new AppDbContext(Options);
            var unitIds = await db.Units.Where(u => u.Property!.PartnerId == PartnerId).Select(u => u.Id).ToListAsync();
            var bookingIds = await db.BookingItems.Where(i => i.UnitId != null && unitIds.Contains(i.UnitId.Value))
                .Select(i => i.BookingId).ToListAsync();
            await db.AuditLogs.Where(a => bookingIds.Contains(a.EntityId)).ExecuteDeleteAsync();
            await db.Payments.Where(p => bookingIds.Contains(p.BookingId)).ExecuteDeleteAsync();
            await db.Bookings.Where(b => bookingIds.Contains(b.Id)).ExecuteDeleteAsync();
            await db.Services.Where(s => s.PartnerId == PartnerId).ExecuteDeleteAsync();
            await db.Units.Where(u => unitIds.Contains(u.Id)).ExecuteDeleteAsync(); // тарифы и блокировки — каскадом
            await db.Properties.Where(p => p.PartnerId == PartnerId).ExecuteDeleteAsync();
            await db.Partners.Where(p => p.Id == PartnerId).ExecuteDeleteAsync();
            await db.Locations.Where(l => l.Id == LocationId).ExecuteDeleteAsync();
            await db.Regions.Where(r => r.Id == RegionId).ExecuteDeleteAsync();
        }
    }

    private static string? ConnectionString => Environment.GetEnvironmentVariable("JAILOO_TEST_DB");

    private static (BookingService Bookings, PaymentService Payments, MockPaymentProvider Mock) Build(AppDbContext db)
    {
        var mock = new MockPaymentProvider("test-secret");
        var quotes = new QuoteService(db, new AvailabilityService(db), new PricingService(), new PaymentSettings(PaymentMode.Deposit));
        var bookings = new BookingService(db, quotes, NullLogger<BookingService>.Instance);
        var payments = new PaymentService(db, bookings, mock, NullLogger<PaymentService>.Instance);
        return (bookings, payments, mock);
    }

    [SkippableFact]
    public async Task Property_unit_rate_and_service_crud_with_validation_and_ownership()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var cabinet = new PartnerCabinetService(db);
        var me = w.ProfileId;

        // не-партнёр
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.ListPropertiesAsync(Guid.NewGuid(), "ru", default));

        // объект: валидация и создание (в каталог не попадает до проверки)
        var bad = await Assert.ThrowsAsync<ValidationException>(() => cabinet.CreatePropertyAsync(me,
            new PropertyInput { LocationId = w.LocationId, Type = "yurt_camp", NameRu = "" }, "ru", default));
        Assert.Equal("name_invalid", bad.Code);
        await Assert.ThrowsAsync<ValidationException>(() => cabinet.CreatePropertyAsync(me,
            new PropertyInput { LocationId = Guid.NewGuid(), Type = "yurt_camp", NameRu = "Лагерь" }, "ru", default));

        var property = await cabinet.CreatePropertyAsync(me, new PropertyInput
        {
            LocationId = w.LocationId, Type = "guesthouse", NameRu = "Гостевой дом", Amenities = ["wifi", "shower"], CancellationDays = 3,
        }, "ru", default);
        Assert.False(property.IsPublished);
        Assert.Equal("guesthouse", property.Type);
        Assert.Equal(3, property.CancellationDays);

        var updated = await cabinet.UpdatePropertyAsync(me, property.Id,
            new PropertyInput { DescriptionRu = "Тихое место", CancellationDays = 10 }, "ru", default);
        Assert.Equal("Тихое место", updated.DescriptionRu);
        Assert.Equal(10, updated.CancellationDays);
        Assert.Equal("Гостевой дом", updated.NameRu); // не переданные поля не меняются

        // юнит
        var unit = await cabinet.CreateUnitAsync(me, property.Id,
            new UnitInput { NameRu = "Комната 1", CapacityAdults = 2, BasePrice = 2500 }, default);
        Assert.True(unit.IsActive);
        await Assert.ThrowsAsync<ValidationException>(() => cabinet.CreateUnitAsync(me, property.Id,
            new UnitInput { NameRu = "Комната 2", CapacityAdults = 2, BasePrice = 0 }, default));
        var changed = await cabinet.UpdateUnitAsync(me, unit.Id, new UnitInput { BasePrice = 3000, IsActive = false }, default);
        Assert.Equal(3000, changed.BasePrice);
        Assert.False(changed.IsActive);

        // тарифы
        var today = Clock.Today;
        var rate = await cabinet.AddRateAsync(me, unit.Id,
            new RateInput { DateFrom = today.AddDays(10), DateTo = today.AddDays(20), PricePerNight = 4000, MinNights = 2 }, default);
        var badRate = await Assert.ThrowsAsync<ValidationException>(() => cabinet.AddRateAsync(me, unit.Id,
            new RateInput { DateFrom = today.AddDays(20), DateTo = today.AddDays(10), PricePerNight = 4000 }, default));
        Assert.Equal("rate_invalid", badRate.Code);
        Assert.Single(await cabinet.ListRatesAsync(me, unit.Id, default));
        await cabinet.DeleteRateAsync(me, rate.Id, default);
        Assert.Empty(await cabinet.ListRatesAsync(me, unit.Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.DeleteRateAsync(me, rate.Id, default)); // уже удалён

        // чужой пользователь не видит юнит
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.ListRatesAsync(Guid.NewGuid(), unit.Id, default));

        // услуга: привязка к своему объекту; чужой/несуществующий объект — ошибка
        var service = await cabinet.CreateServiceAsync(me, new ServiceInput
        {
            Kind = "meal", NameRu = "Завтрак", Price = 400, PriceUnit = "per_person", PropertyId = property.Id,
        }, default);
        Assert.Equal("meal", service.Kind);
        Assert.Equal("per_person", service.PriceUnit);
        await Assert.ThrowsAsync<ValidationException>(() => cabinet.CreateServiceAsync(me, new ServiceInput
        {
            Kind = "meal", NameRu = "Обед", Price = 500, PriceUnit = "per_person", PropertyId = Guid.NewGuid(),
        }, default));
        await Assert.ThrowsAsync<ValidationException>(() => cabinet.CreateServiceAsync(me, new ServiceInput
        {
            Kind = "meal", NameRu = "Обед", Price = 500, PriceUnit = "per_person",
        }, default)); // нет привязки

        var off = await cabinet.UpdateServiceAsync(me, service.Id, new ServiceInput { IsActive = false, Price = 450 }, default);
        Assert.False(off.IsActive);
        Assert.Equal(450, off.Price);
        Assert.Equal(1, (await cabinet.ListServicesAsync(me, default)).Count);
    }

    [SkippableFact]
    public async Task Blocks_conflict_with_bookings_and_calendar_shows_hold_booking_and_block()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var cabinet = new PartnerCabinetService(db);
        var (bookings, _, _) = Build(db);
        var today = Clock.Today;

        var booking = await bookings.CreateAsync(Guid.NewGuid(), w.Request(30), "ru", default); // удержание на дни 30..32

        var conflict = await Assert.ThrowsAsync<ConflictException>(() => cabinet.AddBlockAsync(w.ProfileId, w.UnitId,
            new BlockInput { DateFrom = today.AddDays(31), DateTo = today.AddDays(33) }, default));
        Assert.Equal("dates_booked", conflict.Code);

        var block = await cabinet.AddBlockAsync(w.ProfileId, w.UnitId,
            new BlockInput { DateFrom = today.AddDays(40), DateTo = today.AddDays(42), Reason = "ремонт" }, default);
        Assert.Equal("ремонт", block.Reason);
        await Assert.ThrowsAsync<ValidationException>(() => cabinet.AddBlockAsync(w.ProfileId, w.UnitId,
            new BlockInput { DateFrom = today.AddDays(-2), DateTo = today.AddDays(2) }, default));

        var calendar = await cabinet.OccupancyAsync(w.ProfileId, w.UnitId, today, today.AddDays(60), default);
        Assert.Equal(2, calendar.Count);
        Assert.Equal("hold", calendar[0].Kind);
        Assert.Equal(booking.Code, calendar[0].BookingCode);
        Assert.Equal("block", calendar[1].Kind);

        // заблокированные даты нельзя забронировать
        await Assert.ThrowsAsync<ConflictException>(() => bookings.CreateAsync(Guid.NewGuid(), w.Request(40), "ru", default));

        await cabinet.DeleteBlockAsync(w.ProfileId, block.Id, default);
        Assert.Empty(await cabinet.ListBlocksAsync(w.ProfileId, w.UnitId, default));
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.DeleteBlockAsync(Guid.NewGuid(), block.Id, default));
    }

    [SkippableFact]
    public async Task Partner_bookings_hide_unpaid_and_show_guest_contact_only_for_active_bookings()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var w = await World.CreateAsync(ConnectionString!);
        await using var db = new AppDbContext(w.Options);
        var cabinet = new PartnerCabinetService(db);
        var (bookings, payments, mock) = Build(db);

        var userId = Guid.NewGuid();
        var booking = await bookings.CreateAsync(userId, w.Request(50), "ru", default);

        // пока не оплачено — хозяин бронь не видит
        var before = await cabinet.ListBookingsAsync(w.ProfileId, new PartnerBookingsQuery(), default);
        Assert.Empty(before.Items);
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.GetBookingAsync(w.ProfileId, booking.Id, "ru", default));

        var pay = await payments.CreatePaymentAsync(userId, booking.Id, default);
        var body = JsonSerializer.Serialize(new { providerRef = pay.ProviderRef, status = "succeeded", amount = pay.Amount });
        await payments.ProcessWebhookAsync("mock", body, new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) }, default);

        var paid = await cabinet.ListBookingsAsync(w.ProfileId, new PartnerBookingsQuery { Status = "paid" }, default);
        var row = Assert.Single(paid.Items);
        Assert.Equal(booking.Code, row.Code);
        Assert.Equal("+996700123456", row.GuestPhone);
        Assert.Equal("pending", row.MyStatus);
        Assert.True(row.MyOnSite > 0);

        var detail = await cabinet.GetBookingAsync(w.ProfileId, booking.Id, "ru", default);
        Assert.Equal(booking.Total, detail.MyTotal);
        Assert.Single(detail.Items);

        await Assert.ThrowsAsync<ValidationException>(() => cabinet.ListBookingsAsync(w.ProfileId, new PartnerBookingsQuery { Status = "expired" }, default));
        await Assert.ThrowsAsync<NotFoundException>(() => cabinet.GetBookingAsync(Guid.NewGuid(), booking.Id, "ru", default));

        // после отмены контакт гостя скрывается
        await bookings.CancelAsync(userId, booking.Id, default);
        var cancelled = await cabinet.GetBookingAsync(w.ProfileId, booking.Id, "ru", default);
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Null(cancelled.GuestPhone);
        Assert.Equal(0, cancelled.MyOnSite);
    }
}
