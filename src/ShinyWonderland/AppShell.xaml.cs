namespace ShinyWonderland;


public partial class AppShell : ShinyShell
{
    public AppShell(StringsLocalized localize, IOptions<Features.MealTimes.MealTimeOptions> mealTimeOptions)
    {
        this.InitializeComponent();

        this.RideTimesTab.Title = localize.RideTimes;
        this.MapTab.Title = localize.Map;
        this.ParkingTab.Title = localize.Parking;
        this.MealTimesTab.Title = localize.MealTimes;
        this.MealTimesTab.IsVisible = mealTimeOptions.Value.Enabled;
        this.HoursTab.Title = localize.Hours;
        this.SettingsTab.Title = localize.Settings;
    }
}
