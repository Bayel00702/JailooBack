using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jailoo.Tests;

/// <summary>
/// Интеграционный тест (ТЗ, раздел 13): 10 параллельных броней на одну юрту и даты -> создана ровно одна.
/// Нужна база PostgreSQL с применёнными миграциями: задайте переменную окружения JAILOO_TEST_DB
/// (строка подключения Npgsql). Тест создаёт собственные данные и удаляет их в конце.
/// Без переменной тест пропускается.
/// </summary>
public class DoubleBookingTests
{
    [SkippableFact]
    public async Task Ten_parallel_bookings_create_exactly_one()
    {
        var cs = Environment.GetEnvironmentVariable("JAILOO_TEST_DB");
        Skip.If(string.IsNullOrWhiteSpace(cs), "Задайте JAILOO_TEST_DB, чтобы запустить интеграционный тест");

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionId, locationId, partnerId, propertyId, unitId;

        await using (var db = new AppDbContext(options))
        {
            var region = new Region { Slug = "t-" + tag, NameRu = "t", NameKy = "t" };
            var location = new Location { Region = region, Slug = "t-" + tag, NameRu = "t", NameKy = "t", IsPublished = true };
            var partner = new Partner { ProfileId = Guid.NewGuid(), DisplayName = "t", Phone = "+996700000099", Status = PartnerStatus.Active };
            var property = new Property { Partner = partner, Location = location, Type = PropertyType.YurtCamp, NameRu = "t", NameKy = "t", IsPublished = true };
            var unit = new Unit { Property = property, NameRu = "t", NameKy = "t", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 };
            db.AddRange(region, location, partner, property, unit);
            await db.SaveChangesAsync();
            (regionId, locationId, partnerId, propertyId, unitId) = (region.Id, location.Id, partner.Id, property.Id, unit.Id);
        }

        try
        {
            var checkIn = Clock.Today.AddDays(30);
            var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
            {
                await using var db = new AppDbContext(options);
                var quotes = new QuoteService(db, new AvailabilityService(db), new PricingService(), new PaymentSettings(PaymentMode.Deposit));
                var svc = new BookingService(db, quotes, NullLogger<BookingService>.Instance);
                var req = new CreateBookingRequest
                {
                    CheckIn = checkIn, CheckOut = checkIn.AddDays(2), Adults = 2, UnitIds = [unitId],
                    ContactName = "Тест", ContactPhone = "+996700123456"
                };
                try { await svc.CreateAsync(Guid.NewGuid(), req, "ru", CancellationToken.None); return true; }
                catch (ConflictException) { return false; }
            })));

            Assert.Equal(1, results.Count(r => r));
            Assert.Equal(9, results.Count(r => !r));

            await using var check = new AppDbContext(options);
            Assert.Equal(1, await check.BookingItems.CountAsync(i => i.UnitId == unitId && i.IsActive));
        }
        finally
        {
            await using var db = new AppDbContext(options);
            var bookingIds = await db.BookingItems.Where(i => i.UnitId == unitId).Select(i => i.BookingId).ToListAsync();
            await db.AuditLogs.Where(a => bookingIds.Contains(a.EntityId)).ExecuteDeleteAsync();
            await db.Bookings.Where(b => bookingIds.Contains(b.Id)).ExecuteDeleteAsync(); // строки брони удалятся каскадом
            await db.Units.Where(u => u.Id == unitId).ExecuteDeleteAsync();
            await db.Properties.Where(p => p.Id == propertyId).ExecuteDeleteAsync();
            await db.Partners.Where(p => p.Id == partnerId).ExecuteDeleteAsync();
            await db.Locations.Where(l => l.Id == locationId).ExecuteDeleteAsync();
            await db.Regions.Where(r => r.Id == regionId).ExecuteDeleteAsync();
        }
    }
}
