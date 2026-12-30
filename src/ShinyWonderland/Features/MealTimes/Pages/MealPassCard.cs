namespace ShinyWonderland.Features.MealTimes.Pages;


/// <summary>
/// Everything one pass card (drinks or food) shows: how many passes, whether one is ready, and the countdown if not
/// </summary>
public partial class MealPassCard(
    MealTimeType type,
    string emoji,
    string title,
    string noun,
    TimeSpan interval
) : ObservableObject
{
    public MealTimeType Type => type;
    public string Emoji => emoji;
    public string Title => title;
    public string IntervalText => $"Every {FormatInterval(interval)}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PassCountText))]
    [NotifyPropertyChangedFor(nameof(HasPasses))]
    [NotifyPropertyChangedFor(nameof(HasNoPasses))]
    int count;

    [ObservableProperty] string statusText = "";
    [ObservableProperty] string statusCaption = "";
    [ObservableProperty] string buttonText = "";
    [ObservableProperty] bool isButtonEnabled;
    [ObservableProperty] bool isReady;
    [ObservableProperty] bool isCoolingDown;
    [ObservableProperty] double progress;

    public bool HasPasses => this.Count > 0;
    public bool HasNoPasses => this.Count == 0;
    public string PassCountText => this.Count == 1 ? "1 pass" : $"{this.Count} passes";


    public void Update(int passCount, IReadOnlyList<MealPassAvailability> passes, TimeSpan? nextAvailableIn, DateTimeOffset now)
    {
        this.Count = passCount;
        this.IsReady = passes.Any(x => x.IsAvailable);
        this.IsCoolingDown = passCount > 0 && !this.IsReady && nextAvailableIn != null;

        if (passCount == 0)
        {
            this.StatusText = "No passes yet";
            this.StatusCaption = $"Add the {noun} passes on your meal plan";
            this.ButtonText = "Add Pass";
            this.IsButtonEnabled = true;
            this.Progress = 0;
        }
        else if (this.IsReady)
        {
            this.StatusText = "Ready now";
            var ready = passes.Count(x => x.IsAvailable);
            this.StatusCaption = ready == passCount
                ? $"Grab a {noun} whenever you like"
                : $"{ready} of {passCount} passes ready";
            this.ButtonText = "Use Pass";
            this.IsButtonEnabled = true;
            this.Progress = 1;
        }
        else
        {
            var remaining = nextAvailableIn ?? TimeSpan.Zero;
            this.StatusText = FormatCountdown(remaining);
            this.StatusCaption = $"until your next {noun}";
            this.ButtonText = $"Next {noun} in {FormatCountdown(remaining)}";
            this.IsButtonEnabled = false;
            this.Progress = GetProgress(passes, remaining, now);
        }
    }


    // how far through the cooldown the soonest pass is - the bar fills as the next one comes up
    static double GetProgress(IReadOnlyList<MealPassAvailability> passes, TimeSpan remaining, DateTimeOffset now)
    {
        var soonest = passes
            .Where(x => x is { LastUsed: not null, AvailableIn: not null })
            .MinBy(x => x.AvailableIn);

        if (soonest?.LastUsed is not { } lastUsed)
            return 0;

        var elapsed = now - lastUsed;
        var total = elapsed + remaining;
        return total <= TimeSpan.Zero ? 1 : Math.Clamp(elapsed / total, 0, 1);
    }


    static string FormatCountdown(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
        : $"{time.Minutes:D2}:{time.Seconds:D2}";


    static string FormatInterval(TimeSpan time) => time switch
    {
        { TotalMinutes: < 60 } => $"{(int)time.TotalMinutes} min",
        { Minutes: 0 } => time.TotalHours == 1 ? "hour" : $"{(int)time.TotalHours} hours",
        _ => $"{(int)time.TotalHours}h {time.Minutes}m"
    };
}


/// <summary>
/// One row of the recent activity list
/// </summary>
public record MealHistoryItem(string Emoji, string Title, string When, bool IsDrink);
