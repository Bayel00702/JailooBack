using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jailoo.Infrastructure.Seed;

/// <summary>
/// Демо-данные: только Чуйская область активна, остальные регионы — заготовки.
/// ВСЕ цены и тексты — ДЕМО (кыргызские тексты требуют проверки носителем).
/// </summary>
public static class DemoDataSeeder
{
    public static async Task SeedAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var roles = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var r in Roles.All)
            if (!await roles.RoleExistsAsync(r))
                await roles.CreateAsync(new IdentityRole<Guid>(r));

        if (await db.Regions.AnyAsync(ct)) return; // уже засеяно

        // --- регионы ---
        var chuy = new Region { Slug = "chuy", NameRu = "Чуйская область", NameKy = "Чүй облусу", SortOrder = 1, IsActive = true };
        db.Regions.AddRange(chuy,
            new Region { Slug = "issyk-kul", NameRu = "Иссык-Кульская область", NameKy = "Ысык-Көл облусу", SortOrder = 2 },
            new Region { Slug = "naryn", NameRu = "Нарынская область", NameKy = "Нарын облусу", SortOrder = 3 },
            new Region { Slug = "talas", NameRu = "Таласская область", NameKy = "Талас облусу", SortOrder = 4 },
            new Region { Slug = "jalal-abad", NameRu = "Джалал-Абадская область", NameKy = "Жалал-Абад облусу", SortOrder = 5 },
            new Region { Slug = "osh", NameRu = "Ошская область", NameKy = "Ош облусу", SortOrder = 6 },
            new Region { Slug = "batken", NameRu = "Баткенская область", NameKy = "Баткен облусу", SortOrder = 7 });

        // --- локации ---
        Location Loc(string slug, string ru, string ky, double lat, double lng) => new()
        {
            Region = chuy, Slug = slug, NameRu = ru, NameKy = ky, Lat = lat, Lng = lng, IsPublished = true,
            DescriptionRu = $"[ДЕМО] Описание локации «{ru}».", DescriptionKy = $"[ДЕМО] «{ky}» жери жөнүндө сүрөттөмө.",
            HowToGetRu = "[ДЕМО] Как добраться.", HowToGetKy = "[ДЕМО] Кантип жетүү керек.",
            ThingsToSeeRu = "[ДЕМО] Что посмотреть.", ThingsToSeeKy = "[ДЕМО] Эмнени көрүү керек.",
            ImportantNotesRu = "[ДЕМО] Важно знать.", ImportantNotesKy = "[ДЕМО] Билүү маанилүү."
        };
        var kolTor = Loc("kol-tor", "Кол-Тор", "Көл-Төр", 42.62, 75.20);
        var alaArcha = Loc("ala-archa", "Ала-Арча", "Ала-Арча", 42.56, 74.49);
        var chonKemin = Loc("chon-kemin", "Чон-Кемин", "Чоң-Кемин", 42.82, 76.00);
        db.Locations.AddRange(kolTor, alaArcha, chonKemin);

        // --- пользователи (вход по OTP, паролей нет) ---
        var admin = await EnsureUser(users, "+996700000000", "Админ (демо)", Roles.Admin);
        var partnerUser = await EnsureUser(users, "+996700000001", "Хозяин юрт (демо)", Roles.Partner);

        var partner = new Partner
        {
            ProfileId = partnerUser.Id, DisplayName = "Юрточный лагерь «Кол-Тор» (демо)",
            Phone = partnerUser.PhoneNumber!, CommissionRateBp = 1000, Status = PartnerStatus.Active
        };
        db.Partners.Add(partner);

        // --- объект и юниты ---
        var prop = new Property
        {
            Partner = partner, Location = kolTor, Type = PropertyType.YurtCamp,
            NameRu = "Юрточный лагерь «Кол-Тор» (демо)", NameKy = "«Көл-Төр» боз үй лагери (демо)",
            DescriptionRu = "[ДЕМО] Юрты у озера.", DescriptionKy = "[ДЕМО] Көл жээгиндеги боз үйлөр.",
            AmenitiesJson = "[\"toilet\",\"shower\",\"parking\"]", CancellationDays = 7,
            VerifiedAt = DateTimeOffset.UtcNow, IsPublished = true
        };
        prop.Units.Add(new Unit { NameRu = "Юрта №1", NameKy = "Боз үй №1", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 });
        prop.Units.Add(new Unit { NameRu = "Юрта №2", NameKy = "Боз үй №2", CapacityAdults = 4, CapacityChildren = 2, BasePrice = 3500 });
        db.Properties.Add(prop);

        // --- услуги (значения совпадают с проверочным примером ТЗ, раздел 7) ---
        db.Services.AddRange(
            new Service { Partner = partner, LocationId = kolTor.Id, Kind = ServiceKind.Meal, PriceUnit = PriceUnit.PerPerson,
                NameRu = "Питание (демо)", NameKy = "Тамак (демо)", Price = 1200, CommissionRateBp = 1200 },
            new Service { Partner = partner, LocationId = kolTor.Id, Kind = ServiceKind.Transfer, PriceUnit = PriceUnit.PerGroup,
                NameRu = "Трансфер из Бишкека (демо)", NameKy = "Бишкектен трансфер (демо)", Price = 3000, CommissionRateBp = 1500 },
            new Service { Partner = partner, LocationId = kolTor.Id, Kind = ServiceKind.Horse, PriceUnit = PriceUnit.PerItem,
                NameRu = "Конная прогулка (демо)", NameKy = "Ат минүү (демо)", Price = 1500, CommissionRateBp = 1200 });

        await db.SaveChangesAsync(ct);
    }

    private static async Task<ApplicationUser> EnsureUser(UserManager<ApplicationUser> um, string phone, string name, string role)
    {
        var u = await um.FindByNameAsync(phone);
        if (u is not null) return u;
        u = new ApplicationUser { UserName = phone, PhoneNumber = phone, PhoneNumberConfirmed = true, Name = name };
        var res = await um.CreateAsync(u);
        if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
        await um.AddToRoleAsync(u, role);
        return u;
    }
}
