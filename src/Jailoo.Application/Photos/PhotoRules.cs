using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Photos;

/// <summary>Чистые правила работы с фото (без БД и сети).</summary>
public static class PhotoRules
{
    public const int MaxPerOwner = 20;
    public const long MaxBytes = 10L * 1024 * 1024;
    public const int MaxSide = 12000;
    public static readonly string[] AllowedFormats = ["jpg", "jpeg", "png", "webp"];
    public static string AllowedFormatsParam => string.Join(',', AllowedFormats);

    public static PhotoOwnerType OwnerType(string? text)
    {
        if (!EnumExtensions.TryParseSnake<PhotoOwnerType>(text, out var type))
            throw new ValidationException("photo_owner_invalid", "ownerType");
        return type;
    }

    /// <summary>Папка в Cloudinary: файл владельца может лежать только здесь.</summary>
    public static string Folder(PhotoOwnerType type, Guid ownerId) => $"jailoo/{type.ToSnake()}/{ownerId:N}";

    /// <summary>public_id должен лежать прямо в папке владельца и состоять из букв, цифр, «_» и «-». Так нельзя подставить чужой файл.</summary>
    public static bool IsOwnedPublicId(string? publicId, string folder)
    {
        if (string.IsNullOrEmpty(publicId) || publicId.Length > 200) return false;
        var prefix = folder + "/";
        if (!publicId.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var name = publicId[prefix.Length..];
        return name.Length is >= 1 and <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    }

    public static void ValidateAsset(string? format, long bytes, int width, int height)
    {
        var f = (format ?? "").ToLowerInvariant();
        if (!AllowedFormats.Contains(f)) throw new ValidationException("photo_format_invalid", "publicId");
        if (bytes <= 0 || bytes > MaxBytes) throw new ValidationException("photo_too_large", "publicId");
        if (width is <= 0 or > MaxSide || height is <= 0 or > MaxSide) throw new ValidationException("photo_format_invalid", "publicId");
    }

    /// <summary>Новый порядок должен содержать ровно те же фото, без пропусков и повторов.</summary>
    public static void ValidateOrder(IReadOnlyCollection<Guid> existing, IReadOnlyList<Guid>? submitted)
    {
        if (submitted is null || submitted.Count != existing.Count || !submitted.ToHashSet().SetEquals(existing))
            throw new ValidationException("photo_order_invalid", "photoIds");
    }
}
