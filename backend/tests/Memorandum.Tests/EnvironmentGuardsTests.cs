using System.Net;

namespace Memorandum.Tests;

/// <summary>
/// Проверяет fail-fast прод-конфигурации: приложение не должно стартовать
/// с dev-настройками. Это защита от «задеплоили не тот appsettings».
/// </summary>
public sealed class EnvironmentGuardsTests
{
    private static MemorandumApiFactory Production(Dictionary<string, string?>? overrides = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Postgres",
            ["ConnectionStrings:Postgres"] = "Host=localhost;Database=memorandum;Username=u;Password=p",
            ["AllowedHosts"] = "memorandum.example.ru",
            ["Mock:Enabled"] = "false",
            ["PasswordReset:CodePepper"] = "prod-pepper",
            ["Invitations:CodePepper"] = "prod-pepper",
            ["Redis:Configuration"] = "localhost:6379,abortConnect=false,connectTimeout=1000",
            ["Proxy:TrustedNetworks:0"] = "172.28.0.0/16",
        };

        foreach (var (key, value) in overrides ?? [])
            settings[key] = value;

        return new MemorandumApiFactory { Environment = "Production", Settings = settings };
    }

    [Fact]
    public void Production_without_postgres_connection_string_fails_fast()
    {
        using var factory = Production(new() { ["ConnectionStrings:Postgres"] = "" });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("ConnectionStrings:Postgres", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_with_wildcard_allowed_hosts_fails_fast()
    {
        using var factory = Production(new() { ["AllowedHosts"] = "*" });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("AllowedHosts", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_with_mock_enabled_fails_fast()
    {
        using var factory = Production(new() { ["Mock:Enabled"] = "true" });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Mock", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_without_trusted_proxy_networks_fails_fast()
    {
        using var factory = new MemorandumApiFactory
        {
            Environment = "Production",
            Settings = new()
            {
                ["Database:Provider"] = "Postgres",
                ["ConnectionStrings:Postgres"] = "Host=localhost;Database=memorandum;Username=u;Password=p",
                ["AllowedHosts"] = "memorandum.example.ru",
                ["Mock:Enabled"] = "false",
                ["PasswordReset:CodePepper"] = "prod-pepper",
                ["Invitations:CodePepper"] = "prod-pepper",
                ["Redis:Configuration"] = "localhost:6379,abortConnect=false,connectTimeout=1000",
            },
        };

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Proxy:TrustedNetworks", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_without_password_reset_pepper_fails_fast()
    {
        using var factory = Production(new() { ["PasswordReset:CodePepper"] = "" });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("PasswordReset:CodePepper", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_without_invitations_pepper_fails_fast()
    {
        using var factory = Production(new() { ["Invitations:CodePepper"] = "" });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Invitations:CodePepper", exception.ToString(), StringComparison.Ordinal);
    }
}
