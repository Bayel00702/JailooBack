using Jailoo.Application.Admin;
using Jailoo.Application.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Jailoo.Tests;

/// <summary>Интеграционные тесты админ-кабинета. Нужна JAILOO_TEST_DB; без неё пропускаются.</summary>
public class AdminCabinetFlowTests
{
    private static string? ConnectionString => Environment.GetEnvironmentVariable("JAILOO_TEST_DB");

    private static DbContextOptions<AppDbContext> Options(string cs) =>
        new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;

    [SkippableFact]
    public async Task Moderation_requires_active_partner_and_units()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        var options = Options(ConnectionString!);
        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionId, locationId, partnerId, propertyId;

        await using (var seed = new AppDbContext(options))
        {
            var region = new Region { Slug = "m-" + tag, NameRu = "t", NameKy = "t" };
            var location = new Location { Region = region, Slug = "m-" + tag, NameRu = "Тест", NameKy = "Тест", IsPublished = true };
            var partner = new Partner { ProfileId = Guid.NewGuid(), DisplayName = "Модерация-тест", Phone = "+996700000096", Status = PartnerStatus.Pending };
            var property = new Property { Partner = partner, Location = location, Type = PropertyType.Guesthouse, NameRu = "t", NameKy = "t", IsPublished = false };
            seed.AddRange(region, location, partner, property);
            await seed.SaveChangesAsync();
            (regionId, locationId, partnerId, propertyId) = (region.Id, location.Id, partner.Id, property.Id);
        }

        try
        {
            await using var db = new AppDbContext(options);
            var admin = new AdminCatalogService(db, null!);
            var actor = Guid.NewGuid();

            // партнёр не активен
            var e1 = await Assert.ThrowsAsync<ConflictException>(() =>
                admin.ModerateAsync(actor, propertyId, new ModerateInput { IsPublished = true }, "ru", default));
            Assert.Equal("partner_not_active", e1.Code);

            // партнёр активен, но юнитов нет
            var updated = await admin.UpdatePartnerAsync(actor, partnerId, new UpdatePartnerInput { Status = "active" }, default);
            Assert.Equal("active", updated.Status);
            var e2 = await Assert.ThrowsAsync<ConflictException>(() =>
                admin.ModerateAsync(actor, propertyId, new ModerateInput { IsPublished = true }, "ru", default));
            Assert.Equal("property_no_units", e2.Code);

            // с юнитом публикуется; «проверено» ставится отдельно
            db.Units.Add(new Unit { PropertyId = propertyId, NameRu = "t", NameKy = "t", CapacityAdults = 2, CapacityChildren = 0, BasePrice = 3000 });
            await db.SaveChangesAsync();
            var published = await admin.ModerateAsync(actor, propertyId, new ModerateInput { IsPublished = true, Verified = true }, "ru", default);
            Assert.True(published.IsPublished);
            Assert.True(published.Verified);
            Assert.Equal(1, published.ActiveUnits);

            var hidden = await admin.ModerateAsync(actor, propertyId, new ModerateInput { IsPublished = false }, "ru", default);
            Assert.False(hidden.IsPublished);
            Assert.True(hidden.Verified);

            // аудит записан
            Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == propertyId && a.Action == "property.moderated"));

            // комиссия и льготная ставка
            await Assert.ThrowsAsync<ValidationException>(() =>
                admin.UpdatePartnerAsync(actor, partnerId, new UpdatePartnerInput { CommissionRateBp = 5000 }, default));
            var withIntro = await admin.UpdatePartnerAsync(actor, partnerId,
                new UpdatePartnerInput { CommissionRateBp = 800, IntroRateBp = 300, IntroUntil = Clock.Today.AddDays(60) }, default);
            Assert.Equal(800, withIntro.CommissionRateBp);
            Assert.Equal(300, withIntro.IntroRateBp);
            var cleared = await admin.UpdatePartnerAsync(actor, partnerId, new UpdatePartnerInput { ClearIntro = true }, default);
            Assert.Null(cleared.IntroRateBp);
            Assert.Null(cleared.IntroUntil);
        }
        finally
        {
            await using var db = new AppDbContext(options);
            await db.AuditLogs.Where(a => a.EntityId == propertyId || a.EntityId == partnerId).ExecuteDeleteAsync();
            await db.Units.Where(u => u.PropertyId == propertyId).ExecuteDeleteAsync();
            await db.Properties.Where(p => p.Id == propertyId).ExecuteDeleteAsync();
            await db.Partners.Where(p => p.Id == partnerId).ExecuteDeleteAsync();
            await db.Locations.Where(l => l.Id == locationId).ExecuteDeleteAsync();
            await db.Regions.Where(r => r.Id == regionId).ExecuteDeleteAsync();
        }
    }

    [SkippableFact]
    public async Task Promo_codes_are_unique_and_can_be_disabled()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        var options = Options(ConnectionString!);
        var code = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Guid? promoId = null;

        try
        {
            await using var db = new AppDbContext(options);
            var admin = new AdminCatalogService(db, null!);
            var actor = Guid.NewGuid();

            var created = await admin.CreatePromoCodeAsync(actor,
                new CreatePromoInput { Code = code.ToLowerInvariant(), DiscountPercent = 10, MaxUses = 5 }, default);
            promoId = created.Id;
            Assert.Equal(code, created.Code);
            Assert.True(created.Active);

            var dup = await Assert.ThrowsAsync<ConflictException>(() =>
                admin.CreatePromoCodeAsync(actor, new CreatePromoInput { Code = code, DiscountPercent = 5 }, default));
            Assert.Equal("promo_exists", dup.Code);

            var unknownUser = await Assert.ThrowsAsync<ValidationException>(() =>
                admin.CreatePromoCodeAsync(actor, new CreatePromoInput { Code = code + "X", DiscountPercent = 5, UserId = Guid.NewGuid() }, default));
            Assert.Equal("user_not_found", unknownUser.Code);

            var disabled = await admin.DisablePromoCodeAsync(actor, created.Id, default);
            Assert.False(disabled.Active);
            Assert.True((await admin.ListPromoCodesAsync(default)).Any(p => p.Id == created.Id && !p.Active));
        }
        finally
        {
            await using var db = new AppDbContext(options);
            await db.AuditLogs.Where(a => a.EntityType == "promo_code" && promoId != null && a.EntityId == promoId).ExecuteDeleteAsync();
            await db.PromoCodes.Where(p => p.Code == code || p.Code == code + "X").ExecuteDeleteAsync();
        }
    }

    [SkippableFact]
    public async Task Summary_and_lists_run_without_errors()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "Задайте JAILOO_TEST_DB");
        await using var db = new AppDbContext(Options(ConnectionString!));
        var ops = new AdminOpsService(db);
        var catalog = new AdminCatalogService(db, null!);

        var report = await ops.SummaryAsync(null, null, default);
        Assert.True(report.To >= report.From);
        Assert.NotNull(await ops.ListBookingsAsync(new AdminBookingsQuery { Q = "50%" }, default));
        Assert.NotNull(await ops.ListPayoutsAsync(new PayoutsQuery(), default));
        Assert.NotNull(await catalog.ListPartnersAsync(new AdminPartnersQuery { Q = "кол" }, default));
        Assert.NotNull(await catalog.ListPropertiesAsync(new AdminPropertiesQuery { Published = true }, "ky", default));
        await Assert.ThrowsAsync<ValidationException>(() => ops.ListBookingsAsync(new AdminBookingsQuery { Status = "nope" }, default));
    }
}
