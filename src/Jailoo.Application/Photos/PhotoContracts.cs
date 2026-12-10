namespace Jailoo.Application.Photos;

/// <summary>
/// Настройки Cloudinary. Класс, а не record: ApiSecret не должен попасть в лог через ToString.
/// CloudName не секретный (он виден в ссылках на картинки), ключ и секрет лежат только в User Secrets или переменных окружения.
/// </summary>
public class CloudinarySettings
{
    public string? CloudName { get; init; }
    public string? ApiKey { get; init; }
    public string? ApiSecret { get; init; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(CloudName) && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ApiSecret);

    public override string ToString() => $"CloudinarySettings(CloudName={CloudName}, Configured={IsConfigured})";
}

public record CloudinaryAsset(string PublicId, string Format, long Bytes, int Width, int Height, string SecureUrl);

public interface ICloudinaryClient
{
    /// <summary>Данные загруженного файла из Cloudinary (null, если такого файла нет).</summary>
    Task<CloudinaryAsset?> GetAssetAsync(string publicId, CancellationToken ct);

    /// <summary>Удаляет файл в Cloudinary.</summary>
    Task DestroyAsync(string publicId, CancellationToken ct);
}

/// <summary>Кто работает с фото: хозяин (только свои объекты и юниты) или админ (всё, включая локации).</summary>
public record PhotoActor(Guid UserId, bool IsAdmin);

public class SignPhotoInput
{
    /// <summary>property | unit | location (location только для админа).</summary>
    public string? OwnerType { get; set; }
    public Guid OwnerId { get; set; }
}

/// <summary>
/// Параметры прямой загрузки в Cloudinary из браузера: POST multipart на uploadUrl с полями fields и файлом в поле file.
/// Подпись действует около часа и только для этой папки.
/// </summary>
public record PhotoSignatureDto(string UploadUrl, IReadOnlyDictionary<string, string> Fields);

public class AddPhotoInput
{
    public string? OwnerType { get; set; }
    public Guid OwnerId { get; set; }
    /// <summary>public_id из ответа Cloudinary после загрузки.</summary>
    public string? PublicId { get; set; }
}

public record PhotoItemDto(Guid Id, string Url, int Width, int Height, int SortOrder, bool IsCover);

public class ReorderPhotosInput
{
    public string? OwnerType { get; set; }
    public Guid OwnerId { get; set; }
    /// <summary>Все фото владельца в нужном порядке.</summary>
    public List<Guid>? PhotoIds { get; set; }
}
