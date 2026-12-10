using Jailoo.Application.Common;
using Jailoo.Application.Photos;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Services;

/// <summary>
/// Фото в Cloudinary: сервер выдаёт подпись, браузер грузит файл напрямую, затем сервер проверяет файл через API Cloudinary
/// и только после этого сохраняет запись. Клиентским ссылкам и размерам не доверяем.
/// </summary>
public class PhotoService(AppDbContext db, ICloudinaryClient cloud, CloudinarySettings settings, ILogger<PhotoService> log)
{
    private void EnsureConfigured()
    {
        if (!settings.IsConfigured) throw new ServiceUnavailableException("cloudinary_not_configured");
    }

    private async Task<Guid> PartnerIdAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.Partners.AsNoTracking().Where(x => x.ProfileId == userId)
            .Select(x => new { x.Id, x.Status }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("not_a_partner");
        if (p.Status == PartnerStatus.Blocked) throw new ForbiddenException("partner_blocked");
        return p.Id;
    }

    /// <summary>Админ работает с любым владельцем, хозяин только со своими объектами и юнитами. Чужое и локации: 404.</summary>
    private async Task EnsureAccessAsync(PhotoActor actor, PhotoOwnerType type, Guid ownerId, CancellationToken ct)
    {
        if (ownerId == Guid.Empty) throw new ValidationException("photo_owner_invalid", "ownerId");

        if (actor.IsAdmin)
        {
            var exists = type switch
            {
                PhotoOwnerType.Location => await db.Locations.AnyAsync(x => x.Id == ownerId, ct),
                PhotoOwnerType.Property => await db.Properties.AnyAsync(x => x.Id == ownerId, ct),
                _ => await db.Units.AnyAsync(x => x.Id == ownerId, ct),
            };
            if (!exists) throw new NotFoundException();
            return;
        }

        var partnerId = await PartnerIdAsync(actor.UserId, ct);
        var allowed = type switch
        {
            PhotoOwnerType.Property => await db.Properties.AnyAsync(p => p.Id == ownerId && p.PartnerId == partnerId, ct),
            PhotoOwnerType.Unit => await db.Units.AnyAsync(u => u.Id == ownerId && u.Property!.PartnerId == partnerId, ct),
            _ => false,
        };
        if (!allowed) throw new NotFoundException();
    }

    private static PhotoItemDto ToDto(Photo p) => new(p.Id, p.Url, p.Width, p.Height, p.SortOrder, p.IsCover);

    // ------------------------------------------------------------------ подпись для загрузки

    public async Task<PhotoSignatureDto> SignAsync(PhotoActor actor, SignPhotoInput input, CancellationToken ct)
    {
        EnsureConfigured();
        var type = PhotoRules.OwnerType(input.OwnerType);
        await EnsureAccessAsync(actor, type, input.OwnerId, ct);

        var count = await db.Photos.CountAsync(p => p.OwnerType == type && p.OwnerId == input.OwnerId, ct);
        if (count >= PhotoRules.MaxPerOwner) throw new ConflictException("photo_limit");

        var folder = PhotoRules.Folder(type, input.OwnerId);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var toSign = new Dictionary<string, string>
        {
            ["allowed_formats"] = PhotoRules.AllowedFormatsParam, ["folder"] = folder, ["timestamp"] = timestamp,
        };
        var fields = new Dictionary<string, string>(toSign)
        {
            ["api_key"] = settings.ApiKey!, ["signature"] = CloudinarySigner.Sign(toSign, settings.ApiSecret!),
        };
        return new PhotoSignatureDto($"https://api.cloudinary.com/v1_1/{settings.CloudName}/image/upload", fields);
    }

    // ------------------------------------------------------------------ сохранение

    public async Task<PhotoItemDto> AddAsync(PhotoActor actor, AddPhotoInput input, CancellationToken ct)
    {
        EnsureConfigured();
        var type = PhotoRules.OwnerType(input.OwnerType);
        await EnsureAccessAsync(actor, type, input.OwnerId, ct);

        var folder = PhotoRules.Folder(type, input.OwnerId);
        if (!PhotoRules.IsOwnedPublicId(input.PublicId, folder)) throw new ValidationException("photo_public_id_invalid", "publicId");
        var publicId = input.PublicId!;

        if (await db.Photos.AnyAsync(p => p.CloudinaryPublicId == publicId, ct)) throw new ConflictException("photo_exists");
        var existing = await db.Photos.CountAsync(p => p.OwnerType == type && p.OwnerId == input.OwnerId, ct);
        if (existing >= PhotoRules.MaxPerOwner) throw new ConflictException("photo_limit");

        var asset = await cloud.GetAssetAsync(publicId, ct)
                    ?? throw new ValidationException("photo_asset_not_found", "publicId");
        try
        {
            PhotoRules.ValidateAsset(asset.Format, asset.Bytes, asset.Width, asset.Height);
        }
        catch (ValidationException)
        {
            await TryDestroyAsync(publicId, ct); // не оставляем в облаке файл, который мы не приняли
            throw;
        }

        var maxSort = await db.Photos.Where(p => p.OwnerType == type && p.OwnerId == input.OwnerId)
            .Select(p => (int?)p.SortOrder).MaxAsync(ct) ?? -1;
        var photo = new Photo
        {
            OwnerType = type, OwnerId = input.OwnerId, CloudinaryPublicId = publicId, Url = asset.SecureUrl,
            Width = asset.Width, Height = asset.Height, SortOrder = maxSort + 1, IsCover = existing == 0,
        };
        db.Photos.Add(photo);
        await db.SaveChangesAsync(ct);
        return ToDto(photo);
    }

    // ------------------------------------------------------------------ чтение и порядок

    public async Task<IReadOnlyList<PhotoItemDto>> ListAsync(PhotoActor actor, string? ownerType, Guid ownerId, CancellationToken ct)
    {
        var type = PhotoRules.OwnerType(ownerType);
        await EnsureAccessAsync(actor, type, ownerId, ct);
        var rows = await db.Photos.AsNoTracking().Where(p => p.OwnerType == type && p.OwnerId == ownerId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync(ct);
        return rows.Select(r => ToDto(r)).ToList();
    }

    public async Task<PhotoItemDto> SetCoverAsync(PhotoActor actor, Guid photoId, CancellationToken ct)
    {
        var photo = await db.Photos.FirstOrDefaultAsync(p => p.Id == photoId, ct) ?? throw new NotFoundException();
        await EnsureAccessAsync(actor, photo.OwnerType, photo.OwnerId, ct);

        var all = await db.Photos.Where(p => p.OwnerType == photo.OwnerType && p.OwnerId == photo.OwnerId).ToListAsync(ct);
        foreach (var p in all) p.IsCover = p.Id == photoId;
        await db.SaveChangesAsync(ct);
        return ToDto(photo);
    }

    public async Task<IReadOnlyList<PhotoItemDto>> ReorderAsync(PhotoActor actor, ReorderPhotosInput input, CancellationToken ct)
    {
        var type = PhotoRules.OwnerType(input.OwnerType);
        await EnsureAccessAsync(actor, type, input.OwnerId, ct);

        var all = await db.Photos.Where(p => p.OwnerType == type && p.OwnerId == input.OwnerId).ToListAsync(ct);
        PhotoRules.ValidateOrder(all.Select(p => p.Id).ToList(), input.PhotoIds);

        var order = input.PhotoIds!;
        foreach (var p in all) p.SortOrder = order.IndexOf(p.Id);
        await db.SaveChangesAsync(ct);
        return all.OrderBy(p => p.SortOrder).Select(p => ToDto(p)).ToList();
    }

    // ------------------------------------------------------------------ удаление

    public async Task DeleteAsync(PhotoActor actor, Guid photoId, CancellationToken ct)
    {
        var photo = await db.Photos.FirstOrDefaultAsync(p => p.Id == photoId, ct) ?? throw new NotFoundException();
        await EnsureAccessAsync(actor, photo.OwnerType, photo.OwnerId, ct);

        var publicId = photo.CloudinaryPublicId;
        db.Photos.Remove(photo);
        await db.SaveChangesAsync(ct);

        // Если удалили обложку, новой становится первая по порядку.
        var rest = await db.Photos.Where(p => p.OwnerType == photo.OwnerType && p.OwnerId == photo.OwnerId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync(ct);
        if (rest.Count > 0 && !rest.Any(p => p.IsCover))
        {
            rest[0].IsCover = true;
            await db.SaveChangesAsync(ct);
        }

        await TryDestroyAsync(publicId, ct);
    }

    /// <summary>Удаление в облаке не должно ломать запрос: запись в БД уже удалена, остаток файла не мешает.</summary>
    private async Task TryDestroyAsync(string publicId, CancellationToken ct)
    {
        try { await cloud.DestroyAsync(publicId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Cloudinary: не удалось удалить файл {PublicId}", publicId);
        }
    }
}
