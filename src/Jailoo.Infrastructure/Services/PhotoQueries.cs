using Jailoo.Application.Catalog;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

internal static class PhotoQueries
{
    /// <summary>Обложка для каждого владельца: фото с is_cover, иначе первое по sort_order.</summary>
    public static async Task<Dictionary<Guid, string>> CoversAsync(
        AppDbContext db, PhotoOwnerType type, IReadOnlyCollection<Guid> ownerIds, CancellationToken ct)
    {
        if (ownerIds.Count == 0) return new();
        var ids = ownerIds.ToList();
        var rows = await db.Photos.AsNoTracking()
            .Where(p => p.OwnerType == type && ids.Contains(p.OwnerId))
            .OrderBy(p => p.SortOrder)
            .Select(p => new { p.OwnerId, p.Url, p.IsCover })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.OwnerId)
            .ToDictionary(g => g.Key, g => (g.FirstOrDefault(x => x.IsCover) ?? g.First()).Url);
    }

    public static async Task<List<PhotoDto>> PhotosAsync(
        AppDbContext db, PhotoOwnerType type, Guid ownerId, CancellationToken ct) =>
        await db.Photos.AsNoTracking()
            .Where(p => p.OwnerType == type && p.OwnerId == ownerId)
            .OrderBy(p => p.SortOrder)
            .Select(p => new PhotoDto(p.Url, p.Width, p.Height, p.IsCover))
            .ToListAsync(ct);
}
