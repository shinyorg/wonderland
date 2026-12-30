using Shiny.Notifications;

namespace ShinyWonderland.Tests.Delegates;

public class MyGpsDelegateTests
{
    static readonly Position InsidePark = new(33.8121, -117.9190);
    static readonly Position OutsidePark = new(34.0522, -118.2437); // ~35km away

    readonly AppSettings appSettings = new();
    readonly IGpsManagerImposter gpsManager = new();
    readonly INotificationManagerImposter notifications = new();
    readonly MyGpsDelegate gpsDelegate;
    DateTimeOffset clock = DateTimeOffset.UtcNow;

    public MyGpsDelegateTests()
    {
        var localized = TestLocalization.Create(new Dictionary<string, string>
        {
            ["LeaveParkNotificationMessage"] = "You have left the park area"
        });

        var parkOptions = Options.Create(new ParkOptions
        {
            Name = "Wonderland",
            EntityId = "test-park",
            Latitude = 33.8121,
            Longitude = -117.9190,
            NotificationDistanceMeters = 1000
        });

        gpsDelegate = new MyGpsDelegate(
            appSettings,
            localized,
            new ILoggerImposter<MyGpsDelegate>().Instance(),
            parkOptions,
            gpsManager.Instance(),
            notifications.Instance(),
            new TestMediator()
        );
        gpsManager.CurrentListener.Getter().Returns(GpsRequest.Realtime(true));
        gpsManager.StopListener().Returns(Task.CompletedTask);
    }


    // each reading is 2 minutes after the last so the delegate's time/distance filters always let it through
    Task Reading(Position position, double accuracy = 10)
    {
        clock = clock.AddMinutes(2);
        return gpsDelegate.OnReading(new GpsReading(position, accuracy, clock, 0, 0, 0, 0, 0));
    }


    [Test]
    public async Task OutsideParkWithoutEnteringFirst_ShouldNotNotify()
    {
        await Reading(OutsidePark);
        await Reading(OutsidePark);
        await Reading(OutsidePark);

        notifications.Send(Arg<Notification>.Any()).Called(Count.Never());
        await Assert.That(appSettings.IsInPark).IsFalse();
    }

    [Test]
    public async Task InsideThenOutside_ShouldNotifyOnce()
    {
        await Reading(InsidePark);
        await Assert.That(appSettings.IsInPark).IsTrue();

        await Reading(OutsidePark);
        // readings queued behind the stop still arrive
        await Reading(OutsidePark);
        await Reading(OutsidePark);

        notifications.Send(Arg<Notification>.Any()).Called(Count.Once());
        await Assert.That(appSettings.IsInPark).IsFalse();
    }

    [Test]
    public async Task InsideThenOutside_ShouldClearParking()
    {
        appSettings.ParkingLocation = InsidePark;
        await Reading(InsidePark);
        await Reading(OutsidePark);

        await Assert.That(appSettings.ParkingLocation).IsNull();
    }

    [Test]
    public async Task OutsideWithoutEntering_ShouldNotClearParking()
    {
        appSettings.ParkingLocation = InsidePark;
        await Reading(OutsidePark);

        await Assert.That(appSettings.ParkingLocation).IsNotNull();
    }

    [Test]
    public async Task OutsidePark_ShouldStopGps()
    {
        await Reading(OutsidePark);

        gpsManager.StopListener().Called(Count.Once());
    }

    [Test]
    public async Task InaccurateOutsideReading_ShouldBeIgnored()
    {
        await Reading(InsidePark);
        await Reading(OutsidePark, accuracy: MyGpsDelegate.MaxPositionAccuracyMeters + 1);

        notifications.Send(Arg<Notification>.Any()).Called(Count.Never());
        gpsManager.StopListener().Called(Count.Never());
        await Assert.That(appSettings.IsInPark).IsTrue();
    }

    [Test]
    public async Task InParkFromPreviousSession_ThenOutside_ShouldNotify()
    {
        // the OS relaunched the app for a background reading after a visit started in an earlier process
        appSettings.IsInPark = true;
        await Reading(OutsidePark);

        notifications.Send(Arg<Notification>.Any()).Called(Count.Once());
    }

    [Test]
    public async Task Constructor_ShouldNotThrow()
    {
        await Assert.That(gpsDelegate).IsNotNull();
    }

    [Test]
    public async Task MinimumDistance_ShouldBeNullBeforeFirstReading()
    {
        await Assert.That(gpsDelegate.MinimumDistance).IsNull();
    }

    [Test]
    public async Task MinimumTime_ShouldBeNullBeforeFirstReading()
    {
        await Assert.That(gpsDelegate.MinimumTime).IsNull();
    }
}
