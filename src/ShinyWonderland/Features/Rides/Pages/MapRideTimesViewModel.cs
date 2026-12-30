using ShinyWonderland.Contracts;
using ShinyWonderland.Controls.ParkMap;

namespace ShinyWonderland.Features.Rides.Pages;


[ShellMap<MapRideTimesPage>(registerRoute: false)]
public partial class MapRideTimesViewModel(ViewModelServices services) : BaseViewModel(services),
    IEventHandler<JobDataRefreshEvent>,
    IEventHandler<GpsEvent>,
    IEventHandler<ParkingLocationChangedEvent>
{
    [ObservableProperty] List<ParkMapRide> rides = [];
    [ObservableProperty] Position? userPosition;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParking))]
    Position? parkingPosition;
    [ObservableProperty] ParkMapRide? selectedRide;

    public bool HasParking => this.ParkingPosition != null;
    public Position CenterOfPark => services.ParkOptions.Value.CenterOfPark;
    public int MapStartZoomDistanceMeters => services.ParkOptions.Value.MapStartZoomDistanceMeters;


    public override async void OnAppearing()
    {
        base.OnAppearing();
        this.ParkingPosition = services.AppSettings.ParkingLocation;

        await this.LoadRides();
        await this.LoadLastPosition();
    }


    [MainThread]
    public Task Handle(JobDataRefreshEvent @event, IMediatorContext context, CancellationToken cancellationToken)
        => this.LoadRides();

    [MainThread]
    public Task Handle(GpsEvent @event, IMediatorContext context, CancellationToken cancellationToken)
    {
        this.UserPosition = @event.Position;
        return Task.CompletedTask;
    }

    [MainThread]
    public Task Handle(ParkingLocationChangedEvent @event, IMediatorContext context, CancellationToken cancellationToken)
    {
        this.ParkingPosition = @event.Position;
        return Task.CompletedTask;
    }


    async Task LoadRides()
    {
        try
        {
            var result = await Mediator.Request(new GetCurrentRideTimes());

            // closed rides stay on the map (greyed) so the park still reads after hours
            this.Rides = result.Result
                .Where(x => x.Position != null)
                .Select(x => new ParkMapRide(
                    x.Id,
                    x.Name,
                    x.WaitTimeMinutes,
                    x.PaidWaitTimeMinutes,
                    x.IsOpen,
                    x.Position!
                ))
                .ToList();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load ride map data");
        }
    }


    async Task LoadLastPosition()
    {
        try
        {
            var reading = await services.Gps.GetLastReading();
            if (reading != null)
                this.UserPosition = reading.Position;
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "No last GPS reading for the map");
        }
    }
}
