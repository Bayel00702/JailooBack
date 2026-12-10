namespace Jailoo.Application.Reviews;

public class CreateReviewInput
{
    /// <summary>Оценка от 1 до 5.</summary>
    public int Rating { get; set; }
    /// <summary>Текст отзыва (необязательно, до 2000 символов).</summary>
    public string? Text { get; set; }
}

/// <summary>Ответ автору: отзыв уходит на модерацию, а личный промокод выдаётся сразу.</summary>
public record ReviewCreatedDto(Guid Id, string Status, string PromoCode, int DiscountPercent, DateTimeOffset PromoExpiresAt);

public record MyReviewDto(Guid Id, int Rating, string Text, string Status, DateTimeOffset CreatedAt);

public record ReviewPublicDto(Guid Id, int Rating, string Text, string Author, DateTimeOffset CreatedAt);

public record MyPromoDto(string Code, int DiscountPercent, DateTimeOffset? ExpiresAt);

public class AdminReviewsQuery
{
    /// <summary>pending | approved | hidden</summary>
    public string? Status { get; set; }
    public Guid? PropertyId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record AdminReviewDto(
    Guid Id, string Status, int Rating, string Text, string Author, string AuthorPhone,
    Guid PropertyId, string PropertyName, string BookingCode, DateTimeOffset CreatedAt);

public class SetReviewStatusInput
{
    /// <summary>approved | hidden</summary>
    public string? Status { get; set; }
}
