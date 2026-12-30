namespace ShinyWonderland.Features.Rides.Pages;


public partial class MapRideTimesPage : ContentPage
{
    public MapRideTimesPage()
    {
        this.InitializeComponent();
    }


    void OnZoomIn(object? sender, EventArgs e) => this.TheMap.ZoomIn();
    void OnZoomOut(object? sender, EventArgs e) => this.TheMap.ZoomOut();
    void OnShowPark(object? sender, EventArgs e) => this.TheMap.ShowPark();

    void OnCenterOnMe(object? sender, EventArgs e)
    {
        // off the map (not at the park yet) - show the park instead
        if (this.TheMap.UserPosition is not { } me || !this.TheMap.CenterOn(me))
            this.TheMap.ShowPark();
    }

    void OnCenterOnCar(object? sender, EventArgs e)
    {
        if (this.TheMap.ParkingPosition is { } car)
            this.TheMap.CenterOn(car);
    }
}
