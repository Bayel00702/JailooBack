using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Photos;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Photos;

/// <summary>Клиент Cloudinary поверх HttpClient (без сторонних пакетов). Секрет передаётся только в заголовке или как подпись.</summary>
public class CloudinaryClient(CloudinarySettings settings, ILogger<CloudinaryClient> log) : ICloudinaryClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private string Api(string path) => $"https://api.cloudinary.com/v1_1/{settings.CloudName}/{path}";

    public async Task<CloudinaryAsset?> GetAssetAsync(string publicId, CancellationToken ct)
    {
        if (!settings.IsConfigured) throw new ServiceUnavailableException("cloudinary_not_configured");
        var path = string.Join('/', publicId.Split('/').Select(Uri.EscapeDataString));

        using var req = new HttpRequestMessage(HttpMethod.Get, Api($"resources/image/upload/{path}"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.ApiKey}:{settings.ApiSecret}")));

        try
        {
            using var resp = await Http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            if (!resp.IsSuccessStatusCode)
            {
                log.LogWarning("Cloudinary: проверка файла вернула {Status}", (int)resp.StatusCode);
                throw new ServiceUnavailableException("cloudinary_unavailable");
            }

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            return new CloudinaryAsset(
                root.GetProperty("public_id").GetString() ?? publicId,
                root.GetProperty("format").GetString() ?? "",
                root.GetProperty("bytes").GetInt64(),
                root.GetProperty("width").GetInt32(),
                root.GetProperty("height").GetInt32(),
                root.GetProperty("secure_url").GetString() ?? "");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException
                                       && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Cloudinary: не удалось проверить файл");
            throw new ServiceUnavailableException("cloudinary_unavailable");
        }
    }

    public async Task DestroyAsync(string publicId, CancellationToken ct)
    {
        if (!settings.IsConfigured) return;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signature = CloudinarySigner.Sign(
            new Dictionary<string, string> { ["public_id"] = publicId, ["timestamp"] = timestamp }, settings.ApiSecret!);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["public_id"] = publicId, ["timestamp"] = timestamp, ["api_key"] = settings.ApiKey!, ["signature"] = signature,
        });
        using var resp = await Http.PostAsync(Api("image/destroy"), content, ct);
        if (!resp.IsSuccessStatusCode) log.LogWarning("Cloudinary: удаление файла вернуло {Status}", (int)resp.StatusCode);
    }
}
