namespace ShinyWonderland.Features.Parking.Pages;


public partial class ParkingPage : ContentPage
{
    public ParkingPage()
    {
        this.InitializeComponent();
    }


    // open on the car when there is one, so the page answers "where did I park" without a tap
    protected override void OnAppearing()
    {
        base.OnAppearing();
        this.Dispatcher.Dispatch(this.ShowCarOrPark);
    }


    void OnZoomIn(object? sender, EventArgs e) => this.ParkingMap.ZoomIn();
    void OnZoomOut(object? sender, EventArgs e) => this.ParkingMap.ZoomOut();
    void OnShowPark(object? sender, EventArgs e) => this.ParkingMap.ShowPark();
    void OnCenterOnCar(object? sender, EventArgs e) => this.ShowCarOrPark();

    void OnCenterOnMe(object? sender, EventArgs e)
    {
        // off the map (not at the park yet) - show the park instead
        if (this.ParkingMap.UserPosition is not { } me || !this.ParkingMap.CenterOn(me))
            this.ParkingMap.ShowPark();
    }


    void ShowCarOrPark()
    {
        if (this.ParkingMap.ParkingPosition is not { } car || !this.ParkingMap.CenterOn(car))
            this.ParkingMap.ShowPark();
    }
}
