using System.Text.Json;
using Jailoo.Application.Cabinet;
using Jailoo.Application.Common;
using Jailoo.Application.Reviews;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Отзывы: гость после завершённой брони, модерация админом, награда личным промокодом на 5%.</summary>
public class ReviewService(AppDbContext db)
{
    // ------------------------------------------------------------------ гость

    /// <summary>Один отзыв на бронь. Промокод выдаётся сразу в той же транзакции.</summary>
    public async Task<ReviewCreatedDto> CreateAsync(Guid userId, Guid bookingId, CreateReviewInput input, CancellationToken ct)
    {
        var rating = ReviewRules.Rating(input.Rating);
        var text = ReviewRules.Text(input.Text);

        // Чужая бронь -> 404, как и в остальных методах для гостя.
        var booking = await db.Bookings.AsNoTracking()
            .Where(b => b.Id == bookingId && b.UserId == userId)
            .Select(b => new { b.Id, b.Status, b.Code }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        if (!ReviewRules.CanReview(booking.Status)) throw new ConflictException("review_not_allowed");
        if (await db.Reviews.AnyAsync(r => r.BookingId == bookingId, ct)) throw new ConflictException("review_exists");

        var unitId = await db.BookingItems.AsNoTracking()
            .Where(i => i.BookingId == bookingId && i.UnitId != null)
            .Select(i => i.UnitId!.Value).FirstOrDefaultAsync(ct);
        var propertyId = unitId == Guid.Empty
            ? Guid.Empty
            : await db.Units.AsNoTracking().Where(u => u.Id == unitId).Select(u => u.PropertyId).FirstOrDefaultAsync(ct);
        if (propertyId == Guid.Empty) throw new ConflictException("review_not_allowed");

        var expires = DateTimeOffset.UtcNow.AddDays(ReviewRules.RewardValidDays);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var review = new Review { BookingId = bookingId, PropertyId = propertyId, UserId = userId, Rating = rating, Text = text };
            var promo = new PromoCode
            {
                Code = ReviewRules.NewPromoCode(), DiscountPercent = ReviewRules.RewardPercent,
                UserId = userId, MaxUses = 1, ExpiresAt = expires,
            };
            db.Reviews.Add(review);
            db.PromoCodes.Add(promo);
            db.AuditLogs.Add(new AuditLog
            {
                ActorUserId = userId, Action = "review.created", EntityType = "review", EntityId = review.Id,
                ToValue = ReviewStatus.Pending.ToSnake(),
                DataJson = JsonSerializer.Serialize(new { bookingId, propertyId, rating, promo = promo.Code }),
            });

            try
            {
                await db.SaveChangesAsync(ct);
                return new ReviewCreatedDto(review.Id, review.Status.ToSnake(), promo.Code, promo.DiscountPercent, expires);
            }
            catch (DbUpdateException)
            {
                // Либо параллельный второй отзыв на ту же бронь, либо совпал случайный код промокода.
                db.ChangeTracker.Clear();
                if (await db.Reviews.AnyAsync(r => r.BookingId == bookingId, ct)) throw new ConflictException("review_exists");
            }
        }
        throw new InvalidOperationException("Не удалось выдать промокод за отзыв");
    }

    public async Task<MyReviewDto> GetMineAsync(Guid userId, Guid bookingId, CancellationToken ct)
    {
        var r = await db.Reviews.AsNoTracking().FirstOrDefaultAsync(x => x.BookingId == bookingId && x.UserId == userId, ct)
                ?? throw new NotFoundException();
        return new MyReviewDto(r.Id, r.Rating, r.Text, r.Status.ToSnake(), r.CreatedAt);
    }

    /// <summary>Действующие личные промокоды гостя (неистёкшие и неиспользованные).</summary>
    public async Task<IReadOnlyList<MyPromoDto>> MyPromoCodesAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return await db.PromoCodes.AsNoTracking()
            .Where(p => p.UserId == userId && p.UsedCount < p.MaxUses && (p.ExpiresAt == null || p.ExpiresAt > now))
            .OrderByDescending(p => p.CreatedAt).Take(50)
            .Select(p => new MyPromoDto(p.Code, p.DiscountPercent, p.ExpiresAt)).ToListAsync(ct);
    }

    // ------------------------------------------------------------------ публично

    public async Task<PagedResult<ReviewPublicDto>> ListPublicAsync(Guid propertyId, int page, int pageSize, string lang, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        if (!await db.Properties.AnyAsync(p => p.Id == propertyId && p.IsPublished, ct)) throw new NotFoundException();

        var query = db.Reviews.AsNoTracking().Where(r => r.PropertyId == propertyId && r.Status == ReviewStatus.Approved);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(r => new
            {
                r.Id, r.Rating, r.Text, r.CreatedAt,
                Name = db.Users.Where(u => u.Id == r.UserId).Select(u => u.Name).FirstOrDefault(),
            }).ToListAsync(ct);

        var items = rows.Select(r => new ReviewPublicDto(r.Id, r.Rating, r.Text, ReviewRules.DisplayName(r.Name, lang), r.CreatedAt)).ToList();
        return new PagedResult<ReviewPublicDto>(items, total, page, pageSize);
    }

    // ------------------------------------------------------------------ админ

    public async Task<PagedResult<AdminReviewDto>> ListAdminAsync(AdminReviewsQuery q, string lang, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Reviews.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!EnumExtensions.TryParseSnake<ReviewStatus>(q.Status, out var status))
                throw new ValidationException("review_status_invalid", "status");
            query = query.Where(r => r.Status == status);
        }
        if (q.PropertyId is { } propertyId) query = query.Where(r => r.PropertyId == propertyId);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(r => new
            {
                r.Id, r.Status, r.Rating, r.Text, r.PropertyId, r.BookingId, r.CreatedAt,
                Name = db.Users.Where(u => u.Id == r.UserId).Select(u => u.Name).FirstOrDefault(),
                Phone = db.Users.Where(u => u.Id == r.UserId).Select(u => u.PhoneNumber).FirstOrDefault(),
            }).ToListAsync(ct);

        var propertyIds = rows.Select(r => r.PropertyId).Distinct().ToList();
        var bookingIds = rows.Select(r => r.BookingId).Distinct().ToList();
        var properties = await db.Properties.AsNoTracking().Where(p => propertyIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => L.Pick(lang, p.NameRu, p.NameKy), ct);
        var codes = await db.Bookings.AsNoTracking().Where(b => bookingIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Code, ct);

        var items = rows.Select(r => new AdminReviewDto(
            r.Id, r.Status.ToSnake(), r.Rating, r.Text, ReviewRules.DisplayName(r.Name, lang), r.Phone ?? "",
            r.PropertyId, properties.GetValueOrDefault(r.PropertyId, ""), codes.GetValueOrDefault(r.BookingId, ""), r.CreatedAt)).ToList();
        return new PagedResult<AdminReviewDto>(items, total, page, size);
    }

    public async Task<AdminReviewDto> SetStatusAsync(Guid actorId, Guid reviewId, SetReviewStatusInput input, string lang, CancellationToken ct)
    {
        if (!EnumExtensions.TryParseSnake<ReviewStatus>(input.Status, out var to))
            throw new ValidationException("review_status_invalid", "status");

        var review = await db.Reviews.FirstOrDefaultAsync(r => r.Id == reviewId, ct) ?? throw new NotFoundException();
        var from = review.Status;
        if (!ReviewRules.CanModerate(from, to)) throw new ConflictException("invalid_transition");

        review.Status = to;
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorId, Action = "review.moderated", EntityType = "review", EntityId = review.Id,
            FromValue = from.ToSnake(), ToValue = to.ToSnake(),
            DataJson = JsonSerializer.Serialize(new { review.PropertyId, review.BookingId }),
        });
        await db.SaveChangesAsync(ct);

        var author = await db.Users.AsNoTracking().Where(u => u.Id == review.UserId)
            .Select(u => new { u.Name, u.PhoneNumber }).FirstOrDefaultAsync(ct);
        var property = await db.Properties.AsNoTracking().Where(p => p.Id == review.PropertyId)
            .Select(p => new { p.NameRu, p.NameKy }).FirstOrDefaultAsync(ct);
        var code = await db.Bookings.AsNoTracking().Where(b => b.Id == review.BookingId).Select(b => b.Code).FirstOrDefaultAsync(ct);
        return new AdminReviewDto(review.Id, review.Status.ToSnake(), review.Rating, review.Text,
            ReviewRules.DisplayName(author?.Name, lang), author?.PhoneNumber ?? "", review.PropertyId,
            property is null ? "" : L.Pick(lang, property.NameRu, property.NameKy), code ?? "", review.CreatedAt);
    }
}
