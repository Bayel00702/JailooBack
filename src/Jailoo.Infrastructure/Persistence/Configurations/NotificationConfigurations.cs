using Jailoo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jailoo.Infrastructure.Persistence.Configurations;

public class TelegramLinkCodeConfig : IEntityTypeConfiguration<TelegramLinkCode>
{
    public void Configure(EntityTypeBuilder<TelegramLinkCode> b)
    {
        b.ToTable("telegram_link_codes");
        b.Property(x => x.Code).HasMaxLength(32).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.PartnerId);
        b.HasOne<Partner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class BookingNoticeConfig : IEntityTypeConfiguration<BookingNotice>
{
    public void Configure(EntityTypeBuilder<BookingNotice> b)
    {
        b.ToTable("booking_notices");
        b.Property(x => x.Kind).HasMaxLength(40).IsRequired();
        b.Property(x => x.Channel).HasMaxLength(20).IsRequired();
        b.HasIndex(x => new { x.BookingId, x.Kind, x.RecipientId }).IsUnique();
        b.HasIndex(x => x.SentAt);
        b.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Cascade);
    }
}
