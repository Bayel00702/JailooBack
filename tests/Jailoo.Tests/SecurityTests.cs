using Jailoo.Application.Security;
using Xunit;

namespace Jailoo.Tests;

public class StartupSecurityTests
{
    private static readonly string Strong = new('x', 40);

    private static StartupSecurityInput Input(
        bool dev = false, string? pay = "real", string? paySecret = null, string? sms = "real", bool allowMock = false,
        string? tgToken = null, string? tgSecret = null, bool polling = false, string? hosts = "api.example.com",
        string[]? cors = null) =>
        new(dev, pay, paySecret, sms, allowMock, tgToken, tgSecret, polling, hosts, cors ?? new[] { "https://example.com" });

    [Fact]
    public void Development_has_no_restrictions() =>
        Assert.Empty(StartupSecurity.Evaluate(Input(dev: true, pay: "mock", sms: "mock", hosts: "*", cors: [])).Errors);

    [Fact]
    public void Production_with_real_providers_is_clean()
    {
        var r = StartupSecurity.Evaluate(Input());
        Assert.Empty(r.Errors);
        Assert.Empty(r.Warnings);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mock")]
    [InlineData("MOCK")]
    public void Mock_sms_is_blocked_in_production(string? sms) =>
        Assert.Single(StartupSecurity.Evaluate(Input(sms: sms)).Errors);

    [Fact]
    public void Mock_payments_are_blocked_in_production() =>
        Assert.NotEmpty(StartupSecurity.Evaluate(Input(pay: "mock", paySecret: Strong)).Errors);

    [Fact]
    public void Mock_is_allowed_only_with_explicit_flag_and_strong_secret()
    {
        var ok = StartupSecurity.Evaluate(Input(pay: "mock", paySecret: Strong, sms: "mock", allowMock: true));
        Assert.Empty(ok.Errors);
        Assert.Contains(ok.Warnings, w => w.Contains("AllowMockProviders"));

        Assert.NotEmpty(StartupSecurity.Evaluate(Input(pay: "mock", paySecret: null, allowMock: true)).Errors);
        Assert.NotEmpty(StartupSecurity.Evaluate(Input(pay: "mock", paySecret: "dev-mock-secret-change-me", allowMock: true)).Errors);
    }

    [Fact]
    public void Telegram_webhook_needs_secret_unless_polling()
    {
        Assert.NotEmpty(StartupSecurity.Evaluate(Input(tgToken: "123:abc")).Errors);
        Assert.Empty(StartupSecurity.Evaluate(Input(tgToken: "123:abc", tgSecret: "s")).Errors);
        Assert.Empty(StartupSecurity.Evaluate(Input(tgToken: "123:abc", polling: true)).Errors);
        Assert.Empty(StartupSecurity.Evaluate(Input()).Errors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public void Wildcard_hosts_is_a_warning(string? hosts)
    {
        var r = StartupSecurity.Evaluate(Input(hosts: hosts));
        Assert.Empty(r.Errors);
        Assert.Contains(r.Warnings, w => w.Contains("AllowedHosts"));
    }

    [Fact]
    public void Localhost_cors_is_a_warning()
    {
        var r = StartupSecurity.Evaluate(Input(cors: ["http://localhost:5173"]));
        Assert.Empty(r.Errors);
        Assert.Contains(r.Warnings, w => w.Contains("Cors"));
    }
}

public class AdminIpPolicyTests
{
    [Fact]
    public void Empty_list_allows_everyone()
    {
        Assert.True(AdminIpPolicy.Allows("8.8.8.8", []));
        Assert.True(AdminIpPolicy.Allows(null, []));
    }

    [Fact]
    public void Only_listed_ips_are_allowed()
    {
        var list = AdminIpPolicy.Parse("1.2.3.4, 5.6.7.8");
        Assert.True(AdminIpPolicy.Allows("1.2.3.4", list));
        Assert.True(AdminIpPolicy.Allows("5.6.7.8", list));
        Assert.False(AdminIpPolicy.Allows("1.2.3.5", list));
        Assert.False(AdminIpPolicy.Allows(null, list));
        Assert.False(AdminIpPolicy.Allows("not-an-ip", list));
    }

    [Fact]
    public void Ipv4_mapped_ipv6_matches_ipv4_entry()
    {
        var list = AdminIpPolicy.Parse("1.2.3.4");
        Assert.True(AdminIpPolicy.Allows("::ffff:1.2.3.4", list));
    }

    [Fact]
    public void Loopback_variants_match()
    {
        var list = AdminIpPolicy.Parse("::1");
        Assert.True(AdminIpPolicy.Allows("::1", list));
        Assert.False(AdminIpPolicy.Allows("127.0.0.1", list));
    }

    [Theory]
    [InlineData("1.2.3.4, bad")]
    [InlineData("1.2.3.999")]
    public void Typo_in_list_fails_instead_of_disabling_protection(string csv) =>
        Assert.Throws<FormatException>(() => AdminIpPolicy.Parse(csv));

    [Fact]
    public void Parse_handles_separators_and_duplicates()
    {
        Assert.Empty(AdminIpPolicy.Parse(null));
        Assert.Empty(AdminIpPolicy.Parse("  "));
        Assert.Equal(new[] { "1.2.3.4", "5.6.7.8" }, AdminIpPolicy.Parse("1.2.3.4;5.6.7.8 1.2.3.4").ToArray());
    }
}
