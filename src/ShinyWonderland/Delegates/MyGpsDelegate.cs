using Shiny.Notifications;
using ShinyWonderland.Contracts;

namespace ShinyWonderland.Delegates;


public class MyGpsDelegate(
    AppSettings appSettings,
    StringsLocalized strings,
    ILogger<MyGpsDelegate> logger,
    IOptions<ParkOptions> parkOptions,
    IGpsManager gpsManager,
    INotificationManager notificationManager,
    IMediator mediator
) : GpsDelegate(logger)
{
    // a fix worse than this can't be trusted to say which side of the park boundary we're on
    public const double MaxPositionAccuracyMeters = 100;

    protected override async Task OnGpsReading(GpsReading reading)
    {
        this.MinimumDistance = Distance.FromMeters(20);
        this.MinimumTime = TimeSpan.FromSeconds(30);
        this.MaximumDistance = Distance.FromMeters(100);
        this.MaximumTime = TimeSpan.FromSeconds(60);

        try
        {
            if (reading.PositionAccuracy > MaxPositionAccuracyMeters)
            {
                this.Logger.LogDebug("Ignoring inaccurate GPS reading ({Accuracy}m)", reading.PositionAccuracy);
            }
            else if (reading.IsWithinPark(parkOptions.Value))
            {
                appSettings.IsInPark = true;
                await mediator.Publish(new GpsEvent(reading.Position));
            }
            else
            {
                await this.OnOutsidePark();
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Error processing GPS reading");
        }
    }


    async Task OnOutsidePark()
    {
        // readings already queued behind the stop still arrive here - only the first one after
        // being inside the park counts as leaving it
        var wasInPark = appSettings.IsInPark;
        appSettings.IsInPark = false;

        if (gpsManager.CurrentListener != null)
        {
            this.Logger.LogInformation("Outside Wonderland, shutting down GPS");
            await gpsManager.StopListener();
        }

        if (wasInPark)
        {
            this.Logger.LogInformation("Left Wonderland");
            appSettings.ParkingLocation = null;
            await mediator.Publish(new ParkingLocationChangedEvent(null));

            await notificationManager.Send(
                parkOptions.Value.Name,
                strings.LeaveParkNotificationMessage
            );
        }
    }
}
