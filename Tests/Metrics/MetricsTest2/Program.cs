using FastJobs;
using FastJobs.Dashboard;
using FastJobs.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NBomber.CSharp;


await LoadTestHarness.RunAsync(args);

public static class LoadTestHarness
{
    const string DashboardMountPath = "/Dashboard";
    const string DefaultDashboardUrl = "http://localhost:5080";
    const string DashboardOnlyArg = "--dashboard-only";

    static WebApplication? _app;

    public static async Task RunAsync(string[] args)
    {
        string connectionString = "Server=(localdb)\\FastjobsDBServer;Database=FastJobs;Trusted_Connection=True;MultipleActiveResultSets=true";

        await StartFastJobsAsync(connectionString, args);
        try
        {
            if (args.Contains(DashboardOnlyArg))
            {
                Console.WriteLine("Running the FastJobs dashboard only. Press Ctrl+C to stop.");
                await _app!.WaitForShutdownAsync();
            }
            else
            {
                NBomberRunner
                    .RegisterScenarios(
                        EnqueueScenarios.FireAndForget(),
                        EnqueueScenarios.InvoicePdf(),
                        EnqueueScenarios.ImageCompress())
                    .WithReportFolder("results/SqlServer")
                    .Run();
            }
        }
        finally
        {
            await StopFastJobsAsync();
        }
    }

    static async Task StartFastJobsAsync(string connectionString, string[] args)
    {
        // The dashboard is a Blazor interactive-server UI, so FastJobs must run inside a web host (Kestrel)
        // with the dashboard middleware and endpoints mapped. A generic host/console app cannot serve it.
        var hostArgs = args.Where(arg => arg != DashboardOnlyArg).ToArray();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = hostArgs,
            // The dashboard's _content/FastJobs.Dashboard/* assets are only resolved from the referenced
            // Razor class library while the static web assets manifest is loaded, which happens in Development.
            EnvironmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environments.Development,
        });

        builder.WebHost.UseUrls(builder.Configuration["urls"] ?? DefaultDashboardUrl);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        builder.Services.AddJobService<ImageCompressJob>(); // register concrete jobs if your scenarios use them
        builder.Services.AddJobService<InvoicePdfJob>(); // register concrete jobs if your scenarios use them
        builder.Services.AddHttpClient(); // ImageCompressJob depends on IHttpClientFactory

        builder.Services.AddFastJobs(
            o => { o.WorkerCount = 2; },
            new FastJobMSSQLDependencies(     // assumed name, see note
                opts => opts.ConnectionString = connectionString));

        builder.Services.AddFastJobsDashboard();

        var app = builder.Build();

        // Must come before routing so /Dashboard/... is rewritten to the internal dashboard path.
        app.UseFastJobsDashboard(DashboardMountPath);
        app.UseRouting();
        app.UseAntiforgery();

        // Serves the dashboard's _content/FastJobs.Dashboard/* assets (CSS/JS) plus _framework/blazor.web.js.
        app.MapStaticAssets();
        app.MapFastJobsDashboard();

        _app = app;
        app.Services.UseFastJobs();

        await app.StartAsync();

        string baseUrl = app.Urls.FirstOrDefault() ?? DefaultDashboardUrl;
        Console.WriteLine($"FastJobs Dashboard: {baseUrl}{DashboardMountPath}");
    }

    static async Task StopFastJobsAsync()
    {
        if (_app is null) return;
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }
}
