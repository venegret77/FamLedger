using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using FamLedger.Services.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot;

namespace FamLedger.Services.Tests;

public class TelegramSenderRegistrationTests
{
    private static ServiceProvider BuildApiStyleProvider(string? token)
    {
        var values = new Dictionary<string, string?>();
        if (token is not null) values["TELEGRAM_BOT_TOKEN"] = token;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFamLedgerSettings(configuration);
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddFamLedgerTelegramSender(configuration);
        services.AddFamLedgerServices(includeTelegramBot: false);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void ApiStyleRegistration_Should_ProvideSendOnlyClient_When_TokenSet()
    {
        using var provider = BuildApiStyleProvider("123456:TEST-token");
        using var scope = provider.CreateScope();

        Assert.NotNull(provider.GetService<ITelegramBotClient>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INotificationService>());
        Assert.DoesNotContain(provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), _ => true);
    }

    [Fact]
    public void ApiStyleRegistration_Should_KeepNullClient_When_TokenEmpty()
    {
        using var provider = BuildApiStyleProvider(null);
        using var scope = provider.CreateScope();

        Assert.Null(provider.GetService<ITelegramBotClient>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INotificationService>());
    }
}
