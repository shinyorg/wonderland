using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Maps;

namespace ShinyWonderland.Features.Parking.Pages;


public partial class ParkingPage : ContentPage
{
    ParkingViewModel? observed;
    
    public ParkingPage()
    {
        this.InitializeComponent();
    }


    protected override void OnBindingContextChanged()
    {
        if (this.BindingContext is ParkingViewModel vm)
        {
            var mapSpan = MapSpan.FromCenterAndRadius(
                new Location(vm.CenterOfPark.Latitude, vm.CenterOfPark.Longitude),
                Microsoft.Maui.Maps.Distance.FromMeters(vm.MapStartZoomDistanceMeters)
            );
            this.ParkingMap.MoveToRegion(mapSpan);
        }

        base.OnBindingContextChanged();
    }


    // subscribed per appearance - disposing on disappear used to leave the pin frozen after switching tabs
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (this.BindingContext is not ParkingViewModel vm)
            return;

        this.SetPin(vm.ParkLocation);
        // plain event instead of WhenAnyProperty - that uses reflection, which isn't trim/AOT safe on iOS
        this.observed = vm;
        vm.PropertyChanged += this.OnViewModelPropertyChanged;
    }


    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (this.observed != null)
            this.observed.PropertyChanged -= this.OnViewModelPropertyChanged;

        this.observed = null;
    }


    void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ParkingViewModel.ParkLocation) && this.observed is { } vm)
            this.Dispatcher.Dispatch(() => this.SetPin(vm.ParkLocation));
    }


    void SetPin(Position? position)
    {
        this.ParkingMap.Pins.Clear();
        if (position == null)
            return;

        this.ParkingMap.Pins.Add(new Pin
        {
            Label = "YOU PARKED HERE",
            Type = PinType.SavedPin,
            Location = new Location(position.Latitude, position.Longitude)
        });
    }
}