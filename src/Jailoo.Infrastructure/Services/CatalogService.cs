using System.Text.Json;
using Jailoo.Application.Catalog;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

public class CatalogService(AppDbContext db) : ICatalogService
{
    public async Task<IReadOnlyList<RegionDto>> GetRegionsAsync(string lang, CancellationToken ct)
    {
        var rows = await db.Regions.AsNoTracking().OrderBy(r => r.SortOrder).ToListAsync(ct);
        return rows.Select(r => new RegionDto(r.Id, r.Slug, L.Pick(lang, r.NameRu, r.NameKy), r.IsActive)).ToList();
    }

    public async Task<IReadOnlyList<LocationListItemDto>> GetLocationsAsync(
        string? regionSlug, string? q, string lang, CancellationToken ct)
    {
        var query = db.Locations.AsNoTracking().Where(l => l.IsPublished);
        if (!string.IsNullOrWhiteSpace(regionSlug))
        {
            var slug = regionSlug.Trim().ToLowerInvariant();
            query = query.Where(l => l.Region!.Slug == slug);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = "%" + q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(l => EF.Functions.ILike(l.NameRu, pattern) || EF.Functions.ILike(l.NameKy, pattern));
        }

        var rows = await query.OrderBy(l => l.NameRu).ToListAsync(ct);
        var covers = await PhotoQueries.CoversAsync(db, PhotoOwnerType.Location, rows.Select(r => r.Id).ToList(), ct);
        return rows.Select(l => new LocationListItemDto(
            l.Id, l.Slug, L.Pick(lang, l.NameRu, l.NameKy), covers.GetValueOrDefault(l.Id), l.Lat, l.Lng)).ToList();
    }

    public async Task<LocationDetailDto> GetLocationAsync(string slug, string lang, CancellationToken ct)
    {
        var s = slug.Trim().ToLowerInvariant();
        var l = await db.Locations.AsNoTracking().FirstOrDefaultAsync(x => x.Slug == s && x.IsPublished, ct)
                ?? throw new NotFoundException();
        var photos = await PhotoQueries.PhotosAsync(db, PhotoOwnerType.Location, l.Id, ct);
        return new LocationDetailDto(l.Id, l.Slug,
            L.Pick(lang, l.NameRu, l.NameKy), L.Pick(lang, l.DescriptionRu, l.DescriptionKy),
            L.Pick(lang, l.HowToGetRu, l.HowToGetKy), L.Pick(lang, l.ThingsToSeeRu, l.ThingsToSeeKy),
            L.Pick(lang, l.ImportantNotesRu, l.ImportantNotesKy), l.Lat, l.Lng, photos);
    }

    public async Task<IReadOnlyList<ServiceDto>> GetLocationServicesAsync(string slug, string lang, CancellationToken ct)
    {
        var s = slug.Trim().ToLowerInvariant();
        var locationId = await db.Locations.AsNoTracking()
            .Where(x => x.Slug == s && x.IsPublished).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();

        var rows = await db.Services.AsNoTracking()
            .Where(x => x.IsActive
                && db.Partners.Any(p => p.Id == x.PartnerId && p.Status == PartnerStatus.Active)
                && (x.LocationId == locationId
                    || db.Properties.Any(p => p.Id == x.PropertyId && p.LocationId == locationId && p.IsPublished)))
            .OrderBy(x => x.Kind).ThenBy(x => x.Price)
            .ToListAsync(ct);

        // Партнёр и комиссия наружу не отдаются.
        return rows.Select(x => new ServiceDto(
            x.Id, x.Kind.ToSnake(), L.Pick(lang, x.NameRu, x.NameKy), x.Price, x.PriceUnit.ToSnake(), x.MaxPeople)).ToList();
    }

    public async Task<PropertyDetailDto> GetPropertyAsync(Guid id, string lang, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking()
            .Where(x => x.Id == id && x.IsPublished && x.Partner!.Status == PartnerStatus.Active && x.Location!.IsPublished)
            .Select(x => new
            {
                x.Id, x.NameRu, x.NameKy, x.DescriptionRu, x.DescriptionKy, x.Type,
                x.AmenitiesJson, x.CancellationDays, Verified = x.VerifiedAt != null, LocationSlug = x.Location!.Slug
            })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException();

        var photos = await PhotoQueries.PhotosAsync(db, PhotoOwnerType.Property, id, ct);

        var units = await db.Units.AsNoTracking()
            .Where(u => u.PropertyId == id && u.IsActive).OrderBy(u => u.BasePrice).ToListAsync(ct);
        var unitCovers = await PhotoQueries.CoversAsync(db, PhotoOwnerType.Unit, units.Select(u => u.Id).ToList(), ct);

        var rq = db.Reviews.AsNoTracking().Where(r => r.PropertyId == id && r.Status == ReviewStatus.Approved);
        var count = await rq.CountAsync(ct);
        double? avg = count == 0 ? null : Math.Round(await rq.AverageAsync(r => (double)r.Rating, ct), 1);
        var reviews = await rq.OrderByDescending(r => r.CreatedAt).Take(10)
            .Select(r => new ReviewDto(r.Rating, r.Text, r.CreatedAt)).ToListAsync(ct);

        return new PropertyDetailDto(
            p.Id, L.Pick(lang, p.NameRu, p.NameKy), L.Pick(lang, p.DescriptionRu, p.DescriptionKy),
            p.Type.ToSnake(), ParseAmenities(p.AmenitiesJson), p.CancellationDays, p.Verified, p.LocationSlug, photos,
            units.Select(u => new UnitDto(u.Id, L.Pick(lang, u.NameRu, u.NameKy), u.CapacityAdults,
                u.CapacityChildren, u.BasePrice, unitCovers.GetValueOrDefault(u.Id))).ToList(),
            avg, count, reviews);
    }

    private static IReadOnlyList<string> ParseAmenities(string json)
    {
        try { return JsonSerializer.Deserialize<string[]>(json) ?? []; }
        catch (JsonException) { return []; }
    }
}
