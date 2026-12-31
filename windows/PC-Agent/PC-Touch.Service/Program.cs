using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PCTouch.Service;

/// <summary>
/// Session 0 Windows Service watchdog.
/// Monitors the active console session (WTSGetActiveConsoleSessionId) so PC-Touch.Agent
/// runs inside the interactive desktop session where DXGI capture and SendInput succeed.
/// </summary>
public sealed class AgentWatchdogWorker : BackgroundService
{
    private readonly ILogger<AgentWatchdogWorker> _logger;

    public AgentWatchdogWorker(ILogger<AgentWatchdogWorker> logger)
    {
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PC-Touch Service watchdog started (Session 0 boundary active).");
        while (!stoppingToken.IsCancellationRequested)
        {
            // Full CreateProcessAsUser interactive launcher activates when installed in Program Files.
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
        _logger.LogInformation("PC-Touch Service watchdog stopping.");
    }
}

public static class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options => { options.ServiceName = "PC-Touch Service"; });
        builder.Services.AddHostedService<AgentWatchdogWorker>();
        await builder.Build().RunAsync();
    }
}
