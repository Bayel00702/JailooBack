using Jailoo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Jailoo.Infrastructure.Persistence.Configurations;

public class RegionConfig : IEntityTypeConfiguration<Region>
{
    public void Configure(EntityTypeBuilder<Region> b)
    {
        b.ToTable("regions");
        b.HasIndex(x => x.Slug).IsUnique();
    }
}

public class LocationConfig : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> b)
    {
        b.ToTable("locations");
        b.HasIndex(x => x.Slug).IsUnique();
        b.HasOne(x => x.Region).WithMany(r => r.Locations).HasForeignKey(x => x.RegionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PartnerConfig : IEntityTypeConfiguration<Partner>
{
    public void Configure(EntityTypeBuilder<Partner> b)
    {
        b.ToTable("partners", t =>
        {
            t.HasCheckConstraint("ck_partners_commission", "commission_rate_bp BETWEEN 0 AND 3000");
            t.HasCheckConstraint("ck_partners_intro", "intro_rate_bp IS NULL OR intro_rate_bp BETWEEN 0 AND 3000");
        });
        b.HasIndex(x => x.ProfileId).IsUnique();
        b.HasIndex(x => x.TelegramChatId);
    }
}

public class PropertyConfig : IEntityTypeConfiguration<Property>
{
    public void Configure(EntityTypeBuilder<Property> b)
    {
        b.ToTable("properties", t => t.HasCheckConstraint("ck_properties_cancel_days", "cancellation_days >= 0"));
        b.Property(x => x.AmenitiesJson).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb");
        b.HasOne(x => x.Partner).WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.LocationId, x.IsPublished });
        b.HasIndex(x => x.PartnerId);
    }
}

public class UnitConfig : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> b)
    {
        b.ToTable("units", t =>
        {
            t.HasCheckConstraint("ck_units_price", "base_price >= 0");
            t.HasCheckConstraint("ck_units_capacity", "capacity_adults >= 0 AND capacity_children >= 0");
        });
        b.HasOne(x => x.Property).WithMany(p => p.Units).HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class RateConfig : IEntityTypeConfiguration<Rate>
{
    public void Configure(EntityTypeBuilder<Rate> b)
    {
        b.ToTable("rates", t =>
        {
            t.HasCheckConstraint("ck_rates_price", "price_per_night >= 0");
            t.HasCheckConstraint("ck_rates_dates", "date_to >= date_from");
            t.HasCheckConstraint("ck_rates_min_nights", "min_nights >= 1");
        });
        b.HasOne<Unit>().WithMany(u => u.Rates).HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.UnitId, x.DateFrom, x.DateTo });
    }
}

public class BlockedDateConfig : IEntityTypeConfiguration<BlockedDate>
{
    public void Configure(EntityTypeBuilder<BlockedDate> b)
    {
        b.ToTable("blocked_dates", t => t.HasCheckConstraint("ck_blocked_dates", "date_to > date_from"));
        b.Property<NpgsqlRange<DateOnly>>("Period").HasColumnType("daterange")
            .HasComputedColumnSql("daterange(date_from, date_to, '[)')", stored: true);
        b.HasOne<Unit>().WithMany(u => u.BlockedDates).HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex("Period").HasMethod("gist");
        b.HasIndex(x => x.UnitId);
    }
}

public class ServiceConfig : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> b)
    {
        b.ToTable("services", t =>
        {
            t.HasCheckConstraint("ck_services_price", "price >= 0");
            t.HasCheckConstraint("ck_services_commission", "commission_rate_bp IS NULL OR commission_rate_bp BETWEEN 0 AND 3000");
            t.HasCheckConstraint("ck_services_scope", "location_id IS NOT NULL OR property_id IS NOT NULL");
        });
        b.HasOne(x => x.Partner).WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.LocationId, x.IsActive });
    }
}

public class PhotoConfig : IEntityTypeConfiguration<Photo>
{
    public void Configure(EntityTypeBuilder<Photo> b)
    {
        b.ToTable("photos");
        b.HasIndex(x => new { x.OwnerType, x.OwnerId, x.SortOrder });
    }
}
