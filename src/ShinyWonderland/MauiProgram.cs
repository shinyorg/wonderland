#if PLATFORM
using Microsoft.Extensions.Configuration;
using Shiny.Jobs;
using ShinyWonderland.Delegates;
using ShinyWonderland.Infrastructure;
#if DEBUG
using Microsoft.Maui.DevFlow.Agent;
#endif

namespace ShinyWonderland;


public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        
#if DEBUG
        builder.Configuration.AddJsonPlatformBundle("debug");
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddDebug();
        builder.AddMauiDevFlowAgent();
#else
        builder.Configuration.AddJsonPlatformBundle();
#endif
        
        builder
            .UseMauiApp<App>()
            .UseShiny()
            .UseShinyControls(x => x.AddDefaultMauiControlFeedback())
            .UseShinyShell(x => x
                .AddGeneratedMaps()
                .UseShinyDialogs()
            )
            .AddShinyMediator(
                x => x
                    .AddMediatorRegistry()
                    .AddGeneratedOpenApiClient()
                    .AddMauiPersistentCache()
                    .AddConnectivityBroadcaster()
                    .UseDiagnostics(),
                false
            )
            // crashes, errors and the breadcrumbs that led to them go to Glint (bizsites) - nothing is sent without the key
            .UseGlint((_, o) =>
            {
                o.ApiKey = GetGlintKey(builder.Configuration);
                o.InAppPrefixes.Add("ShinyWonderland");
                // the mediator's spans, named and tagged by UseDiagnostics - Glint samples them by the project's trace rate
                o.ActivitySources.Add(MediatorInstrumentation.MeterName);
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });
        
        builder.Services.AddJob<MealTimeJob>(x => x
            .WithForeground()
            .WithInternet(InternetAccess.Any)
        );
        builder.Services.Configure<MealTimeOptions>(builder.Configuration.GetSection("MealPass"));
        
        builder.Services.AddGeofencing<ParkingReminderGeofenceDelegate>();
        
        builder.Services.AddJob<RideTimeJob>(x => x
            .WithForeground()
            .WithInternet(InternetAccess.Any)
        );
        
        builder.Services.Configure<ParkOptions>(builder.Configuration.GetSection("Park"));
        builder.Services.AddStronglyTypedLocalizations();
        builder.Services.AddGeneratedServices();
        
        builder.Services.AddSingleton(MediaPicker.Default);
        builder.Services.AddSingleton(FileSystem.Current);
        builder.Services.AddSingleton(AppInfo.Current);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDatabase();
        builder.Services.AddNotifications();
        builder.Services.AddGps<MyGpsDelegate>();
        
        builder.Services.AddShinyStores();
        builder.Services.AddAppFunctions();
        var app = builder.Build();
        
        return app;
    }


    // CI swaps the ${GLINTINGESTKEY} token in appsettings.json for the project's ingest key - a local build keeps the token, so it reports nothing
    static string? GetGlintKey(IConfiguration configuration)
    {
        var key = configuration["GlintIngestKey"];
        return String.IsNullOrWhiteSpace(key) || key.StartsWith("${") ? null : key;
    }
}
#endif