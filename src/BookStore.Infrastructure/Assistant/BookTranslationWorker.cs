using BookStore.Application.Books.MachineTranslation;
using BookStore.Infrastructure.Health;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Infrastructure.Assistant;

/// Works through the translation queue one draft at a time. Each draft gets
/// its own scope, so a failed save never leaks into the next one.
public sealed class BookTranslationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<MachineTranslationOptions> options,
    ILogger<BookTranslationWorker> logger,
    BackgroundJobHeartbeat heartbeat) : BackgroundService
{
    private const string JobName = "book-translation";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled || !o.WorkerEnabled)
        {
            logger.LogInformation("Book translation worker is off (MachineTranslation:Enabled / WorkerEnabled).");
            return;
        }

        var idle = TimeSpan.FromSeconds(o.WorkerIdleSeconds);
        var pause = TimeSpan.FromMilliseconds(o.WorkerDelayMilliseconds);

        // One Claude call can take a minute; allow for it before calling the job late.
        heartbeat.Register(JobName, idle + TimeSpan.FromMinutes(2));

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); // let startup settle
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = idle;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                var result = await sender.Send(new ProcessNextBookTranslationCommand(), stoppingToken);

                var outcome = result.IsSuccess ? result.Value : BookTranslationWorkResult.Unavailable;
                if (outcome is BookTranslationWorkResult.Translated or BookTranslationWorkResult.Failed
                    or BookTranslationWorkResult.Skipped)
                    wait = pause; // more may be waiting

                if (outcome == BookTranslationWorkResult.Failed)
                    logger.LogWarning("A book translation attempt failed; the draft will be retried or marked Failed.");

                heartbeat.ReportRun(JobName, true);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Book translation worker failed; will retry.");
                heartbeat.ReportRun(JobName, false);
            }

            try
            {
                await Task.Delay(wait, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
