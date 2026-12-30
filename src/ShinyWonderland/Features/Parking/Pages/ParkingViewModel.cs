using ShinyWonderland.Contracts;

namespace ShinyWonderland.Features.Parking.Pages;

[ShellMap<ParkingPage>(registerRoute: false)]
public partial class ParkingViewModel(
    ViewModelServices services,
    IMediaPicker mediaPicker,
    IFileSystem fileSystem,
    IAppInfo appInfo
) : BaseViewModel(services),
    IEventHandler<ParkingLocationChangedEvent>,
    IEventHandler<GpsEvent>
{
    const string PhotoFileName = "parked_photo.png";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsParked))]
    [NotifyPropertyChangedFor(nameof(CommandText))]
    Position? parkLocation;

    [ObservableProperty] Position? userPosition;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParkedImage))]
    string? imageUri;

    public bool HasParkedImage => ImageUri != null;
    public bool IsParked => this.ParkLocation != null;
    public string CommandText => this.ParkLocation == null
        ? Localize.SetParking
        : Localize.RemoveParking;

    string PhotoPath => Path.Combine(fileSystem.AppDataDirectory, PhotoFileName);

    [RelayCommand]
    async Task ToggleSetLocation()
    {
        if (services.AppSettings.ParkingLocation == null)
        {
            var result = services.Gps.GetCurrentStatus(GpsRequest.Realtime(true));
            if (result is AccessState.Restricted or AccessState.Available)
            {
                await this.DoLocation();
            }
            else
            {
                var confirm = await services.Dialogs.Confirm(
                    Localize.PermissionDenied,
                    Localize.OpenSettings
                );
                if (confirm)
                    appInfo.ShowSettingsUI();
            }
        }
        else
        {
            var confirm = await services.Dialogs.Confirm(
                Localize.Reset,
                Localize.ConfirmReset
            );
            if (confirm)
            {
                services.AppSettings.ParkingLocation = null;
                this.ParkLocation = null;
                DeletePhoto();
            }
        }
    }

    [RelayCommand]
    async Task TakePhoto()
    {
        try
        {
            var result = await mediaPicker.CapturePhotoAsync();
            if (result != null)
            {
                await using var sourceStream = await result.OpenReadAsync();
                await using var destStream = File.Create(PhotoPath);
                await sourceStream.CopyToAsync(destStream);

                // same path as the previous photo - clear first so the image reloads
                this.ImageUri = null;
                this.ImageUri = PhotoPath;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to capture photo");
        }
    }

    void DeletePhoto()
    {
        try
        {
            if (File.Exists(PhotoPath))
                File.Delete(PhotoPath);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to delete parking photo");
        }
        this.ImageUri = null;
    }

    async Task DoLocation()
    {
        try
        {
            this.IsBusy = true;
            var result = await services.TrySetParking(this.DeactivateToken);

            if (result.IsWithinPark)
            {
                this.ParkLocation = result.Position!;
                this.UserPosition = result.Position;
            }
            else
            {
                await services.Dialogs.Alert(
                    Localize.Error,
                    Localize.NotCloseEnough
                );
            }
        }
        catch (Exception e)
        {
            await services.Dialogs.Alert(Localize.Error, Localize.ErrorRetrievingLocation);
            Logger.LogError(e, "Error retrieving current position");
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    public override async void OnAppearing()
    {
        base.OnAppearing();
        ParkLocation = services.AppSettings.ParkingLocation;
        if (File.Exists(PhotoPath))
            this.ImageUri = PhotoPath;

        try
        {
            var reading = await services.Gps.GetLastReading();
            if (reading != null)
                this.UserPosition = reading.Position;
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "No last GPS reading for the parking map");
        }
    }


    [MainThread]
    public Task Handle(GpsEvent @event, IMediatorContext context, CancellationToken cancellationToken)
    {
        this.UserPosition = @event.Position;
        return Task.CompletedTask;
    }


    // parking set/cleared outside this page (ie. Siri/Gemini while the app is open, leaving the park)
    [MainThread]
    public Task Handle(ParkingLocationChangedEvent @event, IMediatorContext context, CancellationToken cancellationToken)
    {
        this.ParkLocation = @event.Position;
        if (@event.Position == null)
            this.DeletePhoto();

        return Task.CompletedTask;
    }
}
