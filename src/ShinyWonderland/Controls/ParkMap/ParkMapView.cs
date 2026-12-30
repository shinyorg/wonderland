using System.Collections;
using Microsoft.Maui.Graphics;

namespace ShinyWonderland.Controls.ParkMap;


/// <summary>
/// A custom drawn, zoomable map of the park - pinch / pan / double tap to zoom, tap a ride for its wait.
/// Detail comes in with zoom: headline coasters first, then the rest of the rides, paths and buildings,
/// then the kids &amp; water park rides and every ride name.
/// </summary>
public class ParkMapView : GraphicsView
{
    public static readonly BindableProperty RidesProperty = BindableProperty.Create(
        nameof(Rides), typeof(IEnumerable), typeof(ParkMapView), propertyChanged: (b, _, _) => ((ParkMapView)b).PlaceRides());

    public static readonly BindableProperty UserPositionProperty = BindableProperty.Create(
        nameof(UserPosition), typeof(Position), typeof(ParkMapView), propertyChanged: (b, _, _) => ((ParkMapView)b).PlaceMarkers());

    public static readonly BindableProperty ParkingPositionProperty = BindableProperty.Create(
        nameof(ParkingPosition), typeof(Position), typeof(ParkMapView), propertyChanged: (b, _, _) => ((ParkMapView)b).PlaceMarkers());

    public static readonly BindableProperty SelectedRideProperty = BindableProperty.Create(
        nameof(SelectedRide), typeof(ParkMapRide), typeof(ParkMapView), defaultBindingMode: BindingMode.TwoWay,
        propertyChanged: (b, _, n) => ((ParkMapView)b).OnSelectedRideChanged(n as ParkMapRide));


    readonly ParkMapDrawable drawable = new();
    bool hasInitialView;
    float pinchStartZoom;
    PointF lastPan;
    bool isPanning;


    public ParkMapView()
    {
        this.Drawable = this.drawable;
        SemanticProperties.SetDescription(this, "Park map with ride wait times");

        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += this.OnPinch;

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += this.OnPan;

        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += this.OnDoubleTap;

        var tap = new TapGestureRecognizer();
        tap.Tapped += this.OnTap;

        this.GestureRecognizers.Add(pinch);
        this.GestureRecognizers.Add(pan);
        this.GestureRecognizers.Add(doubleTap);
        this.GestureRecognizers.Add(tap);

        this.LoadMap();
    }


    public IEnumerable? Rides
    {
        get => (IEnumerable?)this.GetValue(RidesProperty);
        set => this.SetValue(RidesProperty, value);
    }

    public Position? UserPosition
    {
        get => (Position?)this.GetValue(UserPositionProperty);
        set => this.SetValue(UserPositionProperty, value);
    }

    public Position? ParkingPosition
    {
        get => (Position?)this.GetValue(ParkingPositionProperty);
        set => this.SetValue(ParkingPositionProperty, value);
    }

    public ParkMapRide? SelectedRide
    {
        get => (ParkMapRide?)this.GetValue(SelectedRideProperty);
        set => this.SetValue(SelectedRideProperty, value);
    }

    public float Zoom => this.drawable.Zoom;
    public ParkMapData? Map => this.drawable.Map;


    public void ZoomIn() => this.AnimateZoom(this.drawable.Zoom * 2f, this.ViewCenter);
    public void ZoomOut() => this.AnimateZoom(this.drawable.Zoom / 2f, this.ViewCenter);

    /// <summary>Back out to the whole park and its lots</summary>
    public void ShowPark()
    {
        if (this.drawable.Map is { } map)
            this.AnimateTo(this.FitZoom(map.Bounds), new PointF(map.Bounds.Center.X, map.Bounds.Center.Y));
    }

    /// <summary>Centres on a GPS position (if it is on the map), zooming in to at least ride detail</summary>
    public bool CenterOn(Position position)
    {
        if (this.drawable.Map is not { } map)
            return false;

        if (!map.Contains(position))
            return false;

        var world = map.Project(position);
        this.AnimateTo(Math.Max(this.drawable.Zoom, ParkMapStyle.ShowDetailRidesZoom), world);
        return true;
    }


    async void LoadMap()
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(ParkMapData.AssetName);
            this.drawable.Map = await ParkMapData.Load(stream);
            this.PlaceRides();
            this.PlaceMarkers();
            this.TrySetInitialView();
        }
        catch (Exception ex)
        {
            // the map is decoration over the wait times - log and carry on with an empty canvas
            System.Diagnostics.Debug.WriteLine($"Failed to load park map: {ex}");
        }
    }


    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (this.hasInitialView)
            this.SetView(this.drawable.Zoom, this.ViewCenterWorld); // keep the same spot centred after rotation
        else
            this.TrySetInitialView();
    }


    void TrySetInitialView()
    {
        if (this.hasInitialView || this.drawable.Map is not { } map || this.Width <= 0 || this.Height <= 0)
            return;

        this.hasInitialView = true;
        this.SetView(this.FitZoom(map.Bounds), new PointF(map.Bounds.Center.X, map.Bounds.Center.Y));
    }


    void PlaceRides()
    {
        if (this.drawable.Map is not { } map)
            return;

        var rides = this.Rides?.OfType<ParkMapRide>() ?? [];
        this.drawable.Rides = rides
            .Where(x => map.Contains(x.Position)) // the api has the odd ride a city away
            .Select(x => (Ride: x, Point: map.Project(x.Position)))
            .Select(x => new PlacedRide(x.Ride, x.Point, map.GetTier(x.Ride.Name, x.Point)))
            .ToList();

        // keep the callout on a refreshed ride, drop it if the ride went away
        if (this.SelectedRide is { } selected)
            this.SelectedRide = this.drawable.Rides.FirstOrDefault(x => x.Id == selected.Id)?.Ride;

        this.Invalidate();
    }


    void PlaceMarkers()
    {
        var map = this.drawable.Map;
        // only inside the map area - outside it there is nothing to show you against
        this.drawable.User = map != null && this.UserPosition is { } user && map.Contains(user) ? map.Project(user) : null;
        this.drawable.Car = map != null && this.ParkingPosition is { } car && map.Contains(car) ? map.Project(car) : null;
        this.Invalidate();
    }


    void OnSelectedRideChanged(ParkMapRide? ride)
    {
        this.drawable.SelectedRideId = ride?.Id;
        this.Invalidate();
    }


    void OnTap(object? sender, TappedEventArgs e)
    {
        if (e.GetPosition(this) is not { } position)
            return;

        var hit = this.drawable.HitTest(new PointF((float)position.X, (float)position.Y));
        this.SelectedRide = hit?.Ride;
    }


    void OnDoubleTap(object? sender, TappedEventArgs e)
    {
        if (e.GetPosition(this) is not { } position)
            return;

        // zoom 2x keeping the tapped point under the finger
        var screen = new PointF((float)position.X, (float)position.Y);
        var world = this.drawable.ToWorld(screen);
        var zoom = this.ClampZoom(this.drawable.Zoom * 2f);
        var targetCenter = new PointF(
            world.X - (screen.X - this.ViewCenter.X) / zoom,
            world.Y - (screen.Y - this.ViewCenter.Y) / zoom
        );
        this.AnimateTo(zoom, targetCenter);
    }


    void OnPinch(object? sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                this.AbortAnimation(nameof(ParkMapView));
                this.pinchStartZoom = this.drawable.Zoom;
                break;

            case GestureStatus.Running:
                // ScaleOrigin is relative (0-1) to the view - zoom around it so the map stays under the fingers
                var origin = new PointF((float)(e.ScaleOrigin.X * this.Width), (float)(e.ScaleOrigin.Y * this.Height));
                this.ZoomAround(origin, this.drawable.Zoom * (float)e.Scale);
                break;
        }
    }


    void OnPan(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                this.AbortAnimation(nameof(ParkMapView));
                this.lastPan = PointF.Zero;
                this.isPanning = true;
                break;

            case GestureStatus.Running when this.isPanning:
                var total = new PointF((float)e.TotalX, (float)e.TotalY);
                var offset = this.drawable.Offset;
                this.drawable.Offset = new PointF(offset.X + total.X - this.lastPan.X, offset.Y + total.Y - this.lastPan.Y);
                this.lastPan = total;
                this.ClampOffset();
                this.Invalidate();
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                this.isPanning = false;
                break;
        }
    }


    void ZoomAround(PointF screen, float zoom)
    {
        var world = this.drawable.ToWorld(screen);
        this.drawable.Zoom = this.ClampZoom(zoom);
        this.drawable.Offset = new PointF(screen.X - world.X * this.drawable.Zoom, screen.Y - world.Y * this.drawable.Zoom);
        this.ClampOffset();
        this.Invalidate();
    }


    void AnimateZoom(float zoom, PointF screenCenter)
        => this.AnimateTo(this.ClampZoom(zoom), this.drawable.ToWorld(screenCenter));


    void AnimateTo(float zoom, PointF worldCenter)
    {
        var startZoom = this.drawable.Zoom;
        var startCenter = this.ViewCenterWorld;
        var endZoom = this.ClampZoom(zoom);

        this.AbortAnimation(nameof(ParkMapView));
        this.Animate(
            nameof(ParkMapView),
            t =>
            {
                // interpolate zoom geometrically so it feels even in both directions
                var z = (float)(startZoom * Math.Pow(endZoom / startZoom, t));
                var c = new PointF(
                    (float)(startCenter.X + (worldCenter.X - startCenter.X) * t),
                    (float)(startCenter.Y + (worldCenter.Y - startCenter.Y) * t)
                );
                this.SetView(z, c);
            },
            length: 280,
            easing: Easing.CubicOut
        );
    }


    void SetView(float zoom, PointF worldCenter)
    {
        this.drawable.Zoom = this.ClampZoom(zoom);
        this.drawable.Offset = new PointF(
            this.ViewCenter.X - worldCenter.X * this.drawable.Zoom,
            this.ViewCenter.Y - worldCenter.Y * this.drawable.Zoom
        );
        this.ClampOffset();
        this.Invalidate();
    }


    // the map is locked to the park: the view never leaves the map area, and centres it on any axis it doesn't fill
    void ClampOffset()
    {
        if (this.drawable.Map is not { } map)
            return;

        var z = this.drawable.Zoom;
        this.drawable.Offset = new PointF(
            ClampAxis(this.drawable.Offset.X, (float)this.Width, map.Bounds.Width * z),
            ClampAxis(this.drawable.Offset.Y, (float)this.Height, map.Bounds.Height * z)
        );
    }


    static float ClampAxis(float offset, float viewSize, float mapSize) => mapSize <= viewSize
        ? (viewSize - mapSize) / 2f
        : Math.Clamp(offset, viewSize - mapSize, 0f);


    float FitZoom(RectF world)
    {
        if (this.Width <= 0 || this.Height <= 0)
            return this.drawable.Zoom;

        const float padding = 0f;
        var zx = ((float)this.Width - padding * 2) / world.Width;
        var zy = ((float)this.Height - padding * 2) / world.Height;
        return Math.Min(zx, zy);
    }


    // furthest out is the whole locked area, closest in is a few metres a finger
    float ClampZoom(float zoom)
    {
        var min = this.drawable.Map is { } map ? this.FitZoom(map.Bounds) : 0.05f;
        return Math.Clamp(zoom, Math.Min(min, ParkMapStyle.MaxZoom), ParkMapStyle.MaxZoom);
    }


    PointF ViewCenter => new((float)this.Width / 2f, (float)this.Height / 2f);
    PointF ViewCenterWorld => this.drawable.ToWorld(this.ViewCenter);
}
