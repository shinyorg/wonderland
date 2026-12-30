namespace ShinyWonderland.Features.MealTimes.Pages;


[ShellMap<MealTimePage>(registerRoute: false)]
public partial class MealTimeViewModel(
    ViewModelServices services,
    IOptions<MealTimeOptions> options
) : BaseViewModel(services)
{
    const int MaxHistory = 20;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistory))]
    [NotifyPropertyChangedFor(nameof(HasNoHistory))]
    List<MealHistoryItem> historyItems = [];

    [ObservableProperty] List<MealTimeHistoryRecord> history = [];
    [ObservableProperty] MealTimeAvailability? availability;

    public MealPassCard Drink { get; } = new(MealTimeType.Drink, "🥤", "Drinks", "drink", options.Value.DrinkTimeWait);
    public MealPassCard Food { get; } = new(MealTimeType.Food, "🍔", "Meals", "meal", options.Value.FoodTimeWait);

    public bool HasHistory => this.HistoryItems.Count > 0;
    public bool HasNoHistory => this.HistoryItems.Count == 0;


    public override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await this.LoadHistory();
            await this.RefreshAvailability();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load meal times");
        }

        this.RunCountdown();
    }


    // ticks the countdown while the page is up - only goes back to the database while a pass is cooling down
    async void RunCountdown()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), services.TimeProvider);
            while (await timer.WaitForNextTickAsync(this.DeactivateToken))
            {
                if (this.Drink.IsCoolingDown || this.Food.IsCoolingDown)
                    await this.RefreshAvailability();
            }
        }
        catch (OperationCanceledException)
        {
            // page went away
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Meal pass countdown stopped");
        }
    }


    async Task RefreshAvailability()
    {
        var result = (await Mediator.Request(new GetMealTimeAvailability())).Result;
        var now = services.TimeProvider.GetUtcNow();

        this.Availability = result;
        this.Drink.Update(result.DrinkPassCount, result.DrinkPasses, result.NextDrinkAvailableIn, now);
        this.Food.Update(result.FoodPassCount, result.FoodPasses, result.NextFoodAvailableIn, now);
    }


    async Task LoadHistory()
    {
        this.History = (await Mediator.Request(new GetMealTimeHistory())).Result ?? [];

        var today = services.TimeProvider.GetLocalNow().Date;
        this.HistoryItems = this.History
            .OrderByDescending(x => x.Timestamp)
            .Take(MaxHistory)
            .Select(x => new MealHistoryItem(
                x.Type == MealTimeType.Drink ? "🥤" : "🍔",
                x.Type == MealTimeType.Drink ? "Drink pass used" : "Meal pass used",
                x.Timestamp.Date == today
                    ? x.Timestamp.ToString("h:mm tt")
                    : x.Timestamp.ToString("ddd MMM d · h:mm tt"),
                x.Type == MealTimeType.Drink
            ))
            .ToList();
    }


    // the big button: adds the first pass when there are none, otherwise uses one
    [RelayCommand]
    Task DrinkAction() => this.Drink.HasNoPasses ? this.AddDrinkPass() : this.UseDrinkPass();

    [RelayCommand]
    Task FoodAction() => this.Food.HasNoPasses ? this.AddFoodPass() : this.UseFoodPass();


    [RelayCommand]
    Task UseDrinkPass() => this.UsePass(MealTimeType.Drink);

    [RelayCommand]
    Task UseFoodPass() => this.UsePass(MealTimeType.Food);

    [RelayCommand]
    Task AddDrinkPass() => this.AddPass(MealTimeType.Drink);

    [RelayCommand]
    Task AddFoodPass() => this.AddPass(MealTimeType.Food);

    [RelayCommand]
    Task RemoveDrinkPass() => this.RemovePass(this.Availability?.DrinkPasses);

    [RelayCommand]
    Task RemoveFoodPass() => this.RemovePass(this.Availability?.FoodPasses);


    async Task UsePass(MealTimeType type)
    {
        await Mediator.Send(new UseMealPassCommand(type));
        await this.LoadHistory();
        await this.RefreshAvailability();
    }


    async Task AddPass(MealTimeType type)
    {
        await Mediator.Send(new AddMealPassCommand(type));
        await this.RefreshAvailability();
    }


    async Task RemovePass(List<MealPassAvailability>? passes)
    {
        if (passes is not { Count: > 0 })
            return;

        // drop a pass that is ready before one that is cooling down, so removing never resets a countdown
        var pass = passes.LastOrDefault(x => x.IsAvailable) ?? passes.Last();
        await Mediator.Send(new RemoveMealPassCommand(pass.PassId));
        await this.RefreshAvailability();
    }
}
