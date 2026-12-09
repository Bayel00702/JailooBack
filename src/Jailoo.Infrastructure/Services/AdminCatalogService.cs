using System.Text.Json;
using Jailoo.Application.Admin;
using Jailoo.Application.Cabinet;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Админ: партнёры, модерация объектов, промокоды. Каждое изменение пишется в журнал аудита.</summary>
public class AdminCatalogService(AppDbContext db, UserManager<ApplicationUser> users)
{
    // ------------------------------------------------------------------ партнёры

    public async Task<PagedResult<AdminPartnerDto>> ListPartnersAsync(AdminPartnersQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Partners.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!EnumExtensions.TryParseSnake<PartnerStatus>(q.Status, out var status))
                throw new ValidationException("partner_status_invalid", "status");
            query = query.Where(p => p.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var like = AdminRules.LikePattern(q.Q);
            query = query.Where(p => EF.Functions.ILike(p.DisplayName, like) || EF.Functions.ILike(p.Phone, like));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(p => new { Partner = p, Properties = db.Properties.Count(x => x.PartnerId == p.Id) })
            .ToListAsync(ct);

        var items = rows.Select(r => ToDto(r.Partner, r.Properties)).ToList();
        return new PagedResult<AdminPartnerDto>(items, total, page, size);
    }

    /// <summary>Заводит хозяина по телефону: создаёт пользователя (если его ещё нет), выдаёт роль partner, создаёт карточку партнёра.</summary>
    public async Task<AdminPartnerDto> CreatePartnerAsync(Guid actorId, CreatePartnerInput input, CancellationToken ct)
    {
        if (!PhoneNormalizer.TryNormalize(input.Phone, out var phone)) throw new ValidationException("phone_invalid", "phone");
        var name = PartnerRules.RequiredName(input.DisplayName, "displayName");
        var commission = input.CommissionRateBp is { } c ? AdminRules.Commission(c) : 1000;

        var user = await users.FindByNameAsync(phone);
        if (user is not null && await db.Partners.AnyAsync(p => p.ProfileId == user.Id, ct))
            throw new ConflictException("partner_exists");

        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = phone, PhoneNumber = phone, PhoneNumberConfirmed = true, Name = name, Locale = "ru",
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
                throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        }
        if (!await users.IsInRoleAsync(user, Roles.Partner)) await users.AddToRoleAsync(user, Roles.Partner);

        var partner = new Partner
        {
            ProfileId = user.Id, DisplayName = name, Phone = phone,
            CommissionRateBp = commission, Status = PartnerStatus.Active,
        };
        db.Partners.Add(partner);
        AddAudit(actorId, "partner.created", "partner", partner.Id, null, "active", new { phone, commission });
        await db.SaveChangesAsync(ct);
        return ToDto(partner, 0);
    }

    public async Task<AdminPartnerDto> UpdatePartnerAsync(Guid actorId, Guid partnerId, UpdatePartnerInput input, CancellationToken ct)
    {
        var p = await db.Partners.FirstOrDefaultAsync(x => x.Id == partnerId, ct) ?? throw new NotFoundException();
        var changes = new Dictionary<string, object?>();
        var fromStatus = p.Status.ToSnake();

        if (input.DisplayName is not null)
        {
            p.DisplayName = PartnerRules.RequiredName(input.DisplayName, "displayName");
            changes["displayName"] = p.DisplayName;
        }
        if (input.Status is not null)
        {
            if (!EnumExtensions.TryParseSnake<PartnerStatus>(input.Status, out var status))
                throw new ValidationException("partner_status_invalid", "status");
            p.Status = status;
            changes["status"] = status.ToSnake();
        }
        if (input.CommissionRateBp is { } commission)
        {
            p.CommissionRateBp = AdminRules.Commission(commission);
            changes["commissionRateBp"] = p.CommissionRateBp;
        }

        if (input.ClearIntro == true)
        {
            p.IntroRateBp = null;
            p.IntroUntil = null;
            changes["intro"] = "cleared";
        }
        else if (input.IntroRateBp is not null || input.IntroUntil is not null)
        {
            var rate = input.IntroRateBp ?? p.IntroRateBp ?? throw new ValidationException("intro_invalid", "introRateBp");
            var until = input.IntroUntil ?? p.IntroUntil;
            AdminRules.Intro(rate, until, Clock.Today);
            p.IntroRateBp = rate;
            p.IntroUntil = until;
            changes["intro"] = new { rate, until };
        }

        if (changes.Count > 0)
        {
            AddAudit(actorId, "partner.updated", "partner", p.Id, fromStatus, p.Status.ToSnake(), changes);
            await db.SaveChangesAsync(ct);
        }
        var props = await db.Properties.CountAsync(x => x.PartnerId == p.Id, ct);
        return ToDto(p, props);
    }

    private static AdminPartnerDto ToDto(Partner p, int properties) => new(
        p.Id, p.DisplayName, p.Phone, p.Status.ToSnake(), p.CommissionRateBp, p.IntroRateBp, p.IntroUntil,
        p.TelegramChatId != null, properties, p.CreatedAt);

    // ------------------------------------------------------------------ модерация объектов

    private sealed record PropertyRow(
        Guid Id, Guid PartnerId, string PartnerName, string LocationName, string Name, PropertyType Type,
        bool IsPublished, bool Verified, int ActiveUnits, DateTimeOffset CreatedAt);

    public async Task<PagedResult<AdminPropertyDto>> ListPropertiesAsync(AdminPropertiesQuery q, string lang, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Properties.AsNoTracking().AsQueryable();
        if (q.Published is { } published) query = query.Where(p => p.IsPublished == published);
        if (q.Verified is { } verified) query = query.Where(p => (p.VerifiedAt != null) == verified);
        if (q.PartnerId is { } partnerId) query = query.Where(p => p.PartnerId == partnerId);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var like = AdminRules.LikePattern(q.Q);
            query = query.Where(p => EF.Functions.ILike(p.NameRu, like) || EF.Functions.ILike(p.NameKy, like)
                                     || EF.Functions.ILike(p.Partner!.DisplayName, like));
        }

        var total = await query.CountAsync(ct);
        var rows = await Project(query.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Skip((page - 1) * size).Take(size), lang)
            .ToListAsync(ct);
        return new PagedResult<AdminPropertyDto>(rows.Select(r => ToDto(r)).ToList(), total, page, size);
    }

    /// <summary>Публикация/проверка объекта. Публиковать можно только объект активного партнёра с хотя бы одним активным юнитом.</summary>
    public async Task<AdminPropertyDto> ModerateAsync(Guid actorId, Guid propertyId, ModerateInput input, string lang, CancellationToken ct)
    {
        var p = await db.Properties.Include(x => x.Units).Include(x => x.Partner)
                    .FirstOrDefaultAsync(x => x.Id == propertyId, ct) ?? throw new NotFoundException();
        var changes = new Dictionary<string, object?>();

        if (input.IsPublished is { } publish && publish != p.IsPublished)
        {
            if (publish)
            {
                if (p.Partner!.Status != PartnerStatus.Active) throw new ConflictException("partner_not_active");
                if (!p.Units.Any(u => u.IsActive && u.BasePrice > 0)) throw new ConflictException("property_no_units");
            }
            p.IsPublished = publish;
            changes["isPublished"] = publish;
        }
        if (input.Verified is { } verified && verified != (p.VerifiedAt != null))
        {
            p.VerifiedAt = verified ? DateTimeOffset.UtcNow : null;
            changes["verified"] = verified;
        }

        if (changes.Count > 0)
        {
            AddAudit(actorId, "property.moderated", "property", p.Id, null, null, changes);
            await db.SaveChangesAsync(ct);
        }

        var row = await Project(db.Properties.AsNoTracking().Where(x => x.Id == propertyId), lang).FirstAsync(ct);
        return ToDto(row);
    }

    private IQueryable<PropertyRow> Project(IQueryable<Property> query, string lang) =>
        query.Select(p => new PropertyRow(
            p.Id, p.PartnerId, p.Partner!.DisplayName,
            lang == "ky" && p.Location!.NameKy != "" ? p.Location.NameKy : p.Location!.NameRu,
            lang == "ky" && p.NameKy != "" ? p.NameKy : p.NameRu,
            p.Type, p.IsPublished, p.VerifiedAt != null, p.Units.Count(u => u.IsActive), p.CreatedAt));

    private static AdminPropertyDto ToDto(PropertyRow r) => new(
        r.Id, r.PartnerId, r.PartnerName, r.LocationName, r.Name, r.Type.ToSnake(),
        r.IsPublished, r.Verified, r.ActiveUnits, r.CreatedAt);

    // ------------------------------------------------------------------ промокоды

    public async Task<IReadOnlyList<PromoCodeDto>> ListPromoCodesAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await db.PromoCodes.AsNoTracking().OrderByDescending(p => p.CreatedAt).Take(500).ToListAsync(ct);
        return rows.Select(p => ToDto(p, now)).ToList();
    }

    public async Task<PromoCodeDto> CreatePromoCodeAsync(Guid actorId, CreatePromoInput input, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var code = AdminRules.PromoCode(input.Code);
        var percent = AdminRules.PromoPercent(input.DiscountPercent);
        var uses = AdminRules.PromoUses(input.MaxUses);
        var expires = AdminRules.PromoExpiry(input.ExpiresAt, now);

        if (await db.PromoCodes.AnyAsync(p => p.Code == code, ct)) throw new ConflictException("promo_exists");
        if (input.UserId is { } userId && !await db.Users.AnyAsync(u => u.Id == userId, ct))
            throw new ValidationException("user_not_found", "userId");

        var promo = new PromoCode
        {
            Code = code, DiscountPercent = percent, UserId = input.UserId, MaxUses = uses, ExpiresAt = expires,
        };
        db.PromoCodes.Add(promo);
        AddAudit(actorId, "promo.created", "promo_code", promo.Id, null, null, new { code, percent, uses, input.UserId });
        await db.SaveChangesAsync(ct);
        return ToDto(promo, now);
    }

    /// <summary>Отключает промокод (срок действия = сейчас). Удалять нельзя: на него ссылаются брони.</summary>
    public async Task<PromoCodeDto> DisablePromoCodeAsync(Guid actorId, Guid promoId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var promo = await db.PromoCodes.FirstOrDefaultAsync(p => p.Id == promoId, ct) ?? throw new NotFoundException();
        if (promo.ExpiresAt is null || promo.ExpiresAt > now)
        {
            promo.ExpiresAt = now;
            AddAudit(actorId, "promo.disabled", "promo_code", promo.Id, null, null, new { promo.Code });
            await db.SaveChangesAsync(ct);
        }
        return ToDto(promo, now);
    }

    private static PromoCodeDto ToDto(PromoCode p, DateTimeOffset now) => new(
        p.Id, p.Code, p.DiscountPercent, p.UserId, p.MaxUses, p.UsedCount, p.ExpiresAt,
        (p.ExpiresAt is null || p.ExpiresAt > now) && p.UsedCount < p.MaxUses);

    // ------------------------------------------------------------------ аудит

    private void AddAudit(Guid actor, string action, string entityType, Guid entityId, string? from, string? to, object? data) =>
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actor, Action = action, EntityType = entityType, EntityId = entityId,
            FromValue = from, ToValue = to, DataJson = data is null ? null : JsonSerializer.Serialize(data),
        });
}
