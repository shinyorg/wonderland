using ShinyWonderland.Contracts;
using ShinyWonderland.Controls.ParkMap;
using ShinyWonderland.Features.Rides;

namespace ShinyWonderland.Tests.ViewModels;

public class MapRideTimesViewModelTests
{
    readonly TestMediator mediator;
    readonly IOptions<ParkOptions> parkOptions;
    readonly ViewModelServices services;
    readonly MapRideTimesViewModel viewModel;

    public MapRideTimesViewModelTests()
    {
        mediator = new TestMediator();

        var options = new ParkOptions
        {
            Name = "Test Park",
            EntityId = "test-park",
            Latitude = 33.8121,
            Longitude = -117.9190,
            NotificationDistanceMeters = 1000,
            MapStartZoomDistanceMeters = 500
        };
        parkOptions = Options.Create(options);

        services = new ViewModelServices(
            mediator,
            parkOptions,
            new AppSettings(),
            new TestNavigator(),
            new IDialogsImposter().Instance(),
            new FakeTimeProvider(DateTimeOffset.UtcNow),
            new IGpsManagerImposter().Instance(),
            TestLocalization.Create(),
            new INotificationManagerImposter().Instance(),
            NullLoggerFactory.Instance
        );

        viewModel = new MapRideTimesViewModel(services);
    }

    [Test]
    public async Task OnAppearing_ShouldLoadRidesWithPositions()
    {
        var rides = new List<RideTime>
        {
            new("1", "Open Ride", 30, 10, new Position(33.8121, -117.9190), true, null),
            new("2", "Closed Ride", null, null, new Position(33.8122, -117.9191), false, null),
            new("3", "No Position Ride", 20, 5, null, true, null),
            new("4", "Another Open Ride", 15, 5, new Position(33.8123, -117.9192), true, null)
        };

        mediator.SetupRequest<GetCurrentRideTimes, List<RideTime>>(rides);

        viewModel.OnAppearing();
        await Task.Delay(100);

        // closed rides stay on the map (greyed out) - only rides without a position are dropped
        await Assert.That(viewModel.Rides.Count).IsEqualTo(3);
        await Assert.That(viewModel.Rides.Any(r => r.Name == "No Position Ride")).IsFalse();

        var closed = viewModel.Rides.Single(r => r.Id == "2");
        await Assert.That(closed.IsOpen).IsFalse();

        var open = viewModel.Rides.Single(r => r.Id == "1");
        await Assert.That(open.IsOpen).IsTrue();
        await Assert.That(open.WaitTimeMinutes).IsEqualTo(30);
        await Assert.That(open.PaidWaitTimeMinutes).IsEqualTo(10);
        await Assert.That(open.Position.Latitude).IsEqualTo(33.8121);
    }

    [Test]
    public async Task CenterOfPark_ShouldReturnParkOptionsPosition()
    {
        await Assert.That(viewModel.CenterOfPark.Latitude).IsEqualTo(parkOptions.Value.Latitude);
        await Assert.That(viewModel.CenterOfPark.Longitude).IsEqualTo(parkOptions.Value.Longitude);
    }

    [Test]
    public async Task MapStartZoomDistanceMeters_ShouldReturnParkOptionsValue()
    {
        await Assert.That(viewModel.MapStartZoomDistanceMeters).IsEqualTo(parkOptions.Value.MapStartZoomDistanceMeters);
    }

    [Test]
    public async Task OnAppearing_WithNoRidePositions_ShouldReturnEmptyList()
    {
        var rides = new List<RideTime>
        {
            new("1", "Ride 1", 10, null, null, true, null),
            new("2", "Ride 2", null, null, null, false, null)
        };

        mediator.SetupRequest<GetCurrentRideTimes, List<RideTime>>(rides);

        viewModel.OnAppearing();
        await Task.Delay(100);

        await Assert.That(viewModel.Rides).IsNotNull();
        await Assert.That(viewModel.Rides.Count).IsEqualTo(0);
    }

    [Test]
    public async Task GpsEvent_ShouldMoveUserPosition()
    {
        var position = new Position(43.842, -79.541);
        await viewModel.Handle(new GpsEvent(position), null!, CancellationToken.None);

        await Assert.That(viewModel.UserPosition).IsEqualTo(position);
    }

    [Test]
    public async Task ParkingLocationChangedEvent_ShouldMoveAndClearCar()
    {
        var position = new Position(43.843, -79.537);
        await viewModel.Handle(new ParkingLocationChangedEvent(position), null!, CancellationToken.None);
        await Assert.That(viewModel.ParkingPosition).IsEqualTo(position);
        await Assert.That(viewModel.HasParking).IsTrue();

        await viewModel.Handle(new ParkingLocationChangedEvent(null), null!, CancellationToken.None);
        await Assert.That(viewModel.ParkingPosition).IsNull();
        await Assert.That(viewModel.HasParking).IsFalse();
    }

    [Test]
    public void OnDisappearing_ShouldNotThrow()
    {
        viewModel.OnDisappearing();
    }
}
