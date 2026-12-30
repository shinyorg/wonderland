# Plan: live GPS on arrival, and directions back to the car

Status: **not started** (written 2026-12-30)

Two gaps found while checking whether Parking and the Map show your position in the park:

1. **Live GPS only starts when the app launches.** If the app is opened at home and stays in memory
   while you drive to the park, arriving never starts it. The map then shows only the phone's last
   known position (stale, or off the map and hidden) until the app is force-quit and reopened.
2. **There are no directions back to the car.** Parking shows the car and you on the park map, and
   the **P** button centres on the car, but there's no route. The website no longer promises
   walking directions; it can again once this ships.

---

## 1. Start live GPS when you arrive

### How it works today

- `Features/StartupViewModel.cs` `TryGps()` runs once per process (`static bool gpsChecked`).
  If GPS access is `Available`, no listener is running and `IsUserWithinPark()` is true, it calls
  `Gps.StartListener(GpsRequest.Realtime(true))`.
- It also starts monitoring the `wonderland` geofence (centre of park, `NotificationDistance`, 2 km).
- `Features/Parking/Delegates/ParkingReminderGeofenceDelegate.cs` handles the geofence. On `Entered`
  it only sends the welcome notification. `Exited` is a `// TODO`.
- `Delegates/MyGpsDelegate.cs` publishes `GpsEvent` for each accurate reading (100 m or better)
  inside the park, sets `AppSettings.IsInPark`, and on the first reading outside after being in
  the park stops the listener, clears parking and sends the "left the park" notification.
- `MapRideTimesViewModel` and `ParkingViewModel` handle `GpsEvent` to move the blue dot, and load
  `Gps.GetLastReading()` in `OnAppearing`.

### Change

1. **Geofence entry starts GPS.** In `ParkingReminderGeofenceDelegate`, on `GeofenceState.Entered`:
   - inject `IGpsManager`;
   - if `gps.CurrentListener == null` and `await gps.GetCurrentStatus(GpsRequest.Realtime(true))`
     is `AccessState.Available`, call `gps.StartListener(GpsRequest.Realtime(true))`;
   - do this whether or not `EnableGeofenceNotifications` is on (the setting is about the
     notification, not GPS);
   - wrap it in try/catch and log: a failure must not stop the welcome notification.
   - Never call `RequestAccess` from the delegate: it can run in the background, where it can't prompt.
2. **Pages that open while GPS is off start it.** Not strictly needed once (1) lands, but it covers
   permission granted later, or a missed geofence event (geofences on both platforms can be late or
   missed). Move the start logic into one place, e.g. `ViewModelServices.TryStartParkGps()`:
   status `Available` + no listener + `IsUserWithinPark()` → `StartListener`. Call it from
   `StartupViewModel.TryGps()` (after its `RequestAccess`), `MapRideTimesViewModel.OnAppearing` and
   `ParkingViewModel.OnAppearing`. Remove the `static gpsChecked` gate for the start part; keep it
   only around the `RequestAccess` prompt.
3. **Leave `Exited` alone.** `MyGpsDelegate` already stops GPS and handles "left the park" from real
   readings, with the 100 m accuracy guard. A geofence exit is coarser and would duplicate it.
   Replace the `// TODO` with a comment saying so.

### Platform notes and risks

- **iOS:** starting background location from a geofence wake needs *Always* permission and the
  `location` background mode. `Realtime(true)` already relies on both, so it should work. Check it
  on the device with the app suspended, not just backgrounded.
- **Android 12+:** starting a foreground service from the background is restricted, but geofence
  transitions are one of the allowed exemptions. Confirm Shiny's GPS foreground service starts from
  the geofence broadcast on a real device (Android 14 or later).
- **Battery:** no change in the park. GPS still stops on leaving. The only new cost is GPS starting
  on arrival, which is the point.

### Tests (`tests/ShinyWonderland.Tests`)

- `Delegates/ParkingReminderGeofenceDelegateTests.cs`: add an `IGpsManagerImposter` (already
  generated in `Imposters.cs`). Cases:
  - Entered, no listener, access available → `StartListener` called once.
  - Entered, listener already running → not called.
  - Entered, access denied → not called, notification still sent.
  - Entered with notifications disabled → GPS still started.
  - `StartListener` throws → notification still sent.
  - Exited → nothing.
- `ViewModels/MapRideTimesViewModelTests.cs` and `ParkingViewModelTests.cs`: `OnAppearing` starts
  GPS when within the park and stopped, and doesn't when outside or already running.

### Verify

- Unit tests: `dotnet run --project tests/ShinyWonderland.Tests` (`dotnet test` doesn't work on this SDK).
- Simulator: launch with the location outside the park, background the app, then
  `xcrun simctl location <udid> set 43.8426,-79.5396`. Confirm the dot appears on Map and Parking
  without relaunching. Then move outside and check GPS stops and the "left the park" notification fires.
- Device: the same with a real drive, or a GPX route in Xcode.

---

## 2. Directions back to the car

### Change

1. **Parking: a Directions button.** Visible only when `IsParked`, next to Take Photo in the bottom
   card of `Features/Parking/Pages/ParkingPage.xaml`, `AutomationId="ParkingDirectionsButton"`.
   Command `ParkingViewModel.DirectionsToCarCommand`:
   - `await map.OpenAsync(parking.Latitude, parking.Longitude, new MapLaunchOptions { Name = Localize.YourCar, NavigationMode = NavigationMode.Walking })`;
   - on failure (no maps app), `Dialogs.Alert` with a localized error, and log it.
2. **Inject `IMap`, not the static `Map`,** so it can be tested. Register it in `MauiProgram`
   alongside `MediaPicker.Default` / `FileSystem.Current`: `builder.Services.AddSingleton(Map.Default);`.
   `Map` is MAUI Essentials (`Microsoft.Maui.ApplicationModel`), not the removed
   `Microsoft.Maui.Controls.Maps` package. Nothing needs adding back.
3. **Map tab: the same from the car pin.** In `MapRideTimesPage`, make tapping the **P** pin (or a
   "Directions to car" action in the selected-pin card, if that's simpler with `ParkMapView`'s
   selection) run the same command. Put the shared logic in one place, e.g.
   `ViewModelServices.OpenDirectionsToCar()` or a small `CarDirections` service.
4. **Strings** in `src/ShinyWonderland.Localization/Strings.resx`: `Directions` ("Directions"),
   `YourCar` ("Your car"), `DirectionsUnavailable` ("Couldn't open directions on this device").
5. **Android:** `Map.OpenAsync` uses a `geo:`/Google Maps intent. Check whether the
   `<queries>` block in `AndroidManifest.xml` needs a `geo` scheme entry for package
   visibility on Android 11+, and add it if the call fails without it.
6. **Website:** once shipped, change "Find your car" in `website/index.html` back to promise walking
   directions ("…and tap Directions for a walking route back").

### Tests

- `ViewModels/ParkingViewModelTests.cs`: with an `IMap` test double (add an Imposter for `IMap`
  in `Imposters.cs`, or a fake in `TestDoubles.cs`):
  - parked → `OpenAsync` called with the parking coordinates and `NavigationMode.Walking`;
  - not parked → command can't execute, or does nothing;
  - `OpenAsync` throws → alert shown, no crash.

### Verify

- Simulator: park, tap Directions, and check Apple Maps opens with a walking route to the pin.
- Android emulator or device: Google Maps opens in walking mode.
- Release AOT build still has no IL trim warnings
  (`dotnet publish -f net11.0-ios -c Release -r ios-arm64`).

---

## Related open question

Parking can be saved anywhere within the 2 km `NotificationDistance`, but the park map only covers
about 1.1 × 1.4 km, and `ParkMapView` hides the car and the user outside its bounds. A car parked in
an overflow lot would get no pin. Options: limit saving to the map bounds, or show an edge arrow
pointing at an off-map car. With Directions (part 2) the second matters less, since the route still
works.
