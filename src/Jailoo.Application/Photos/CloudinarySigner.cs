using System.Security.Cryptography;
using System.Text;

namespace Jailoo.Application.Photos;

/// <summary>Подпись запросов Cloudinary: SHA-1 от строки «k=v&amp;k=v» (ключи по алфавиту) плюс секрет.</summary>
public static class CloudinarySigner
{
    public static string StringToSign(IReadOnlyDictionary<string, string> parameters) =>
        string.Join('&', parameters
            .Where(kv => !string.IsNullOrEmpty(kv.Value))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}"));

    public static string Sign(IReadOnlyDictionary<string, string> parameters, string apiSecret) =>
        Sha1Hex(StringToSign(parameters) + apiSecret);

    public static string Sha1Hex(string text) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
