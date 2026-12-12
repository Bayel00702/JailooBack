using Jailoo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Jailoo.Infrastructure.Persistence.Configurations;

public class BookingConfig : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.ToTable("bookings", t =>
        {
            t.HasCheckConstraint("ck_bookings_dates", "check_out > check_in");
            t.HasCheckConstraint("ck_bookings_money",
                "subtotal >= 0 AND discount >= 0 AND total >= 0 AND commission_total >= 0 AND amount_due_online >= 0");
        });
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => new { x.UserId, x.Status });
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasMany(x => x.Items).WithOne(i => i.Booking).HasForeignKey(i => i.BookingId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Payments).WithOne(p => p.Booking).HasForeignKey(p => p.BookingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class BookingItemConfig : IEntityTypeConfiguration<BookingItem>
{
    public void Configure(EntityTypeBuilder<BookingItem> b)
    {
        b.ToTable("booking_items", t =>
        {
            t.HasCheckConstraint("ck_booking_items_dates", "date_to > date_from");
            t.HasCheckConstraint("ck_booking_items_money", "unit_price >= 0 AND line_total >= 0 AND commission_amount >= 0 AND quantity >= 1");
            t.HasCheckConstraint("ck_booking_items_people", "people IS NULL OR people >= 1");
            t.HasCheckConstraint("ck_booking_items_rate", "commission_rate_bp BETWEEN 0 AND 3000");
            t.HasCheckConstraint("ck_booking_items_kind",
                "(unit_id IS NOT NULL AND service_id IS NULL) OR (unit_id IS NULL AND service_id IS NOT NULL)");
        });

        b.Property(x => x.MeetingPoint).HasMaxLength(200);
        // nullable enum не подхватывается общим циклом в AppDbContext — конвертер задаём явно.
        b.Property(x => x.Direction).HasConversion(new Jailoo.Infrastructure.Persistence.SnakeEnumConverter<Jailoo.Domain.Enums.TransferDirection>());

        // generated-колонка period = daterange [date_from, date_to)
        b.Property<NpgsqlRange<DateOnly>>("Period").HasColumnType("daterange")
            .HasComputedColumnSql("daterange(date_from, date_to, '[)')", stored: true);

        // ЗАЩИТА ОТ ДВОЙНЫХ БРОНЕЙ (ТЗ, раздел 6): один юнит не продаётся на пересекающиеся даты,
        // пока строка активна. Нарушение -> PostgresException 23P01 -> API отвечает 409.
        b.HasExclusionConstraint(
            "EXCLUDE USING gist (unit_id WITH =, period WITH &&) WHERE (is_active AND unit_id IS NOT NULL)");

        b.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PartnerId);
        b.HasIndex(x => new { x.PartnerId, x.PartnerStatus });
    }
}

public class PaymentConfig : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments", t => t.HasCheckConstraint("ck_payments_amount", "amount >= 0"));
        b.Property(x => x.RawJson).HasColumnType("jsonb");
        // идемпотентность вебхуков: один providerRef — одна запись у провайдера
        b.HasIndex(x => new { x.Provider, x.ProviderRef }).IsUnique().HasFilter("provider_ref IS NOT NULL");
        b.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}

public class PayoutConfig : IEntityTypeConfiguration<Payout>
{
    public void Configure(EntityTypeBuilder<Payout> b)
    {
        b.ToTable("payouts", t => t.HasCheckConstraint("ck_payouts_amount", "amount >= 0"));
        b.HasOne<Partner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ReviewConfig : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> b)
    {
        b.ToTable("reviews", t => t.HasCheckConstraint("ck_reviews_rating", "rating BETWEEN 1 AND 5"));
        b.HasIndex(x => x.BookingId).IsUnique(); // один отзыв на бронь
        b.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.PropertyId, x.Status });
    }
}

public class PromoCodeConfig : IEntityTypeConfiguration<PromoCode>
{
    public void Configure(EntityTypeBuilder<PromoCode> b)
    {
        b.ToTable("promo_codes", t => t.HasCheckConstraint("ck_promo_percent", "discount_percent BETWEEN 1 AND 100"));
        b.HasIndex(x => x.Code).IsUnique();
    }
}

public class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.Property(x => x.DataJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.EntityType, x.EntityId });
    }
}
