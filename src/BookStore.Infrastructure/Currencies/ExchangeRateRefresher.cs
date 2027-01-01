using BookStore.Application.Currencies;
using BookStore.Infrastructure.Health;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Infrastructure.Currencies;

/// Asks the central bank for USD/TRY every RefreshMinutes. The bank publishes
/// once per business day, so most runs store nothing new.
public sealed class ExchangeRateRefresher(
    IServiceScopeFactory scopeFactory,
    IOptions<CurrencyOptions> options,
    ILogger<ExchangeRateRefresher> logger,
    BackgroundJobHeartbeat heartbeat) : BackgroundService
{
    private const string JobName = "exchange-rate";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.RefreshEnabled)
        {
            logger.LogInformation("Exchange rate refresh is off (Currency:RefreshEnabled). Pin a rate in the admin panel.");
            return;
        }

        var interval = TimeSpan.FromMinutes(o.RefreshMinutes);
        heartbeat.Register(JobName, interval * 3);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); // let startup settle
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                var result = await sender.Send(new RefreshExchangeRateCommand(), stoppingToken);

                // A refused or unreachable rate is logged by the handler and shows
                // as a failed run in /api/admin/health; the last good rate stays in use.
                heartbeat.ReportRun(JobName, result.IsSuccess);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Exchange rate refresh failed; will retry.");
                heartbeat.ReportRun(JobName, false);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
