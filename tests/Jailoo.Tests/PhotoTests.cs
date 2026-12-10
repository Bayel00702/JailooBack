using Jailoo.Application.Common;
using Jailoo.Application.Photos;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class CloudinarySignerTests
{
    [Fact]
    public void Sha1_matches_known_vector() =>
        Assert.Equal("a9993e364706816aba3e25717850c26c9cd0d89d", CloudinarySigner.Sha1Hex("abc"));

    [Fact]
    public void String_to_sign_is_sorted_and_skips_empty_values()
    {
        var p = new Dictionary<string, string>
        {
            ["timestamp"] = "1315060510", ["folder"] = "jailoo/property/x", ["allowed_formats"] = "jpg,png", ["empty"] = "",
        };
        Assert.Equal("allowed_formats=jpg,png&folder=jailoo/property/x&timestamp=1315060510", CloudinarySigner.StringToSign(p));
    }

    [Fact]
    public void Signature_is_sha1_of_string_plus_secret_and_ignores_order()
    {
        var a = new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" };
        var b = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" };
        Assert.Equal(CloudinarySigner.Sha1Hex("a=1&b=2" + "secret"), CloudinarySigner.Sign(a, "secret"));
        Assert.Equal(CloudinarySigner.Sign(a, "secret"), CloudinarySigner.Sign(b, "secret"));
        Assert.NotEqual(CloudinarySigner.Sign(a, "secret"), CloudinarySigner.Sign(a, "other"));
    }

    [Fact]
    public void Settings_never_print_the_secret()
    {
        var s = new CloudinarySettings { CloudName = "demo", ApiKey = "key-123", ApiSecret = "super-secret" };
        Assert.True(s.IsConfigured);
        Assert.DoesNotContain("super-secret", s.ToString());
        Assert.DoesNotContain("key-123", s.ToString());
        Assert.False(new CloudinarySettings { CloudName = "demo" }.IsConfigured);
    }
}

public class PhotoRulesTests
{
    private static readonly Guid Owner = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Theory]
    [InlineData("property", PhotoOwnerType.Property)]
    [InlineData("unit", PhotoOwnerType.Unit)]
    [InlineData("location", PhotoOwnerType.Location)]
    public void Owner_type_parses(string text, PhotoOwnerType expected) =>
        Assert.Equal(expected, PhotoRules.OwnerType(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("booking")]
    public void Owner_type_rejects_garbage(string? text) =>
        Assert.Equal("photo_owner_invalid", Assert.Throws<ValidationException>(() => PhotoRules.OwnerType(text)).Code);

    [Fact]
    public void Folder_is_per_owner() =>
        Assert.Equal("jailoo/property/11111111222233334444555555555555", PhotoRules.Folder(PhotoOwnerType.Property, Owner));

    [Fact]
    public void Public_id_must_sit_directly_in_the_owner_folder()
    {
        var folder = PhotoRules.Folder(PhotoOwnerType.Unit, Owner);
        Assert.True(PhotoRules.IsOwnedPublicId(folder + "/abc123_DEF-9", folder));

        Assert.False(PhotoRules.IsOwnedPublicId(null, folder));
        Assert.False(PhotoRules.IsOwnedPublicId("", folder));
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/", folder));
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/a/b", folder));          // вложенная папка
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/../x", folder));         // выход из папки
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/a.jpg", folder));        // точка не нужна
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/a b", folder));
        Assert.False(PhotoRules.IsOwnedPublicId("jailoo/unit/other/abc", folder));  // чужая папка
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "abc", folder));           // без разделителя
        Assert.False(PhotoRules.IsOwnedPublicId(folder + "/" + new string('a', 101), folder));
    }

    [Fact]
    public void Public_id_cannot_belong_to_another_owner_of_the_same_type()
    {
        var other = Guid.Parse("99999999-2222-3333-4444-555555555555");
        var mine = PhotoRules.Folder(PhotoOwnerType.Property, Owner);
        var theirs = PhotoRules.Folder(PhotoOwnerType.Property, other);
        Assert.False(PhotoRules.IsOwnedPublicId(theirs + "/abc", mine));
    }

    [Theory]
    [InlineData("jpg")]
    [InlineData("PNG")]
    [InlineData("webp")]
    public void Valid_assets_pass(string format) => PhotoRules.ValidateAsset(format, 1_000_000, 1600, 1200);

    [Theory]
    [InlineData("gif", 1000, 100, 100, "photo_format_invalid")]
    [InlineData("svg", 1000, 100, 100, "photo_format_invalid")]
    [InlineData(null, 1000, 100, 100, "photo_format_invalid")]
    [InlineData("jpg", 0, 100, 100, "photo_too_large")]
    [InlineData("jpg", 10_485_761, 100, 100, "photo_too_large")]
    [InlineData("jpg", 1000, 0, 100, "photo_format_invalid")]
    [InlineData("jpg", 1000, 100, 12001, "photo_format_invalid")]
    public void Bad_assets_are_rejected(string? format, long bytes, int w, int h, string code) =>
        Assert.Equal(code, Assert.Throws<ValidationException>(() => PhotoRules.ValidateAsset(format, bytes, w, h)).Code);

    [Fact]
    public void Ten_megabytes_exactly_is_allowed() => PhotoRules.ValidateAsset("jpg", PhotoRules.MaxBytes, 100, 100);

    [Fact]
    public void Order_must_contain_the_same_photos()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        PhotoRules.ValidateOrder(new[] { a, b, c }, new List<Guid> { c, a, b });

        Assert.Throws<ValidationException>(() => PhotoRules.ValidateOrder(new[] { a, b }, null));
        Assert.Throws<ValidationException>(() => PhotoRules.ValidateOrder(new[] { a, b }, new List<Guid> { a }));
        Assert.Throws<ValidationException>(() => PhotoRules.ValidateOrder(new[] { a, b }, new List<Guid> { a, a }));
        Assert.Throws<ValidationException>(() => PhotoRules.ValidateOrder(new[] { a, b }, new List<Guid> { a, c }));
    }

    [Fact]
    public void Limits_are_sane()
    {
        Assert.Equal(20, PhotoRules.MaxPerOwner);
        Assert.Equal("jpg,jpeg,png,webp", PhotoRules.AllowedFormatsParam);
    }
}
