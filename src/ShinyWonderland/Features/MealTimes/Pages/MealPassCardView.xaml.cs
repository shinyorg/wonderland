using ICommand = System.Windows.Input.ICommand;

namespace ShinyWonderland.Features.MealTimes.Pages;


/// <summary>
/// One pass card - the page supplies the colours, the commands and the automation id prefix (Drink / Food)
/// </summary>
public partial class MealPassCardView : ContentView
{
    public static readonly BindableProperty AccentProperty = BindableProperty.Create(
        nameof(Accent), typeof(Color), typeof(MealPassCardView), Colors.Purple,
        propertyChanged: (b, _, _) => ((MealPassCardView)b).ApplyColors());

    public static readonly BindableProperty AccentEndProperty = BindableProperty.Create(
        nameof(AccentEnd), typeof(Color), typeof(MealPassCardView), Colors.Purple,
        propertyChanged: (b, _, _) => ((MealPassCardView)b).ApplyColors());

    public static readonly BindableProperty ActionCommandProperty = BindableProperty.Create(
        nameof(ActionCommand), typeof(ICommand), typeof(MealPassCardView));

    public static readonly BindableProperty AddCommandProperty = BindableProperty.Create(
        nameof(AddCommand), typeof(ICommand), typeof(MealPassCardView));

    public static readonly BindableProperty RemoveCommandProperty = BindableProperty.Create(
        nameof(RemoveCommand), typeof(ICommand), typeof(MealPassCardView));

    public static readonly BindableProperty AutomationPrefixProperty = BindableProperty.Create(
        nameof(AutomationPrefix), typeof(string), typeof(MealPassCardView),
        propertyChanged: (b, _, n) => ((MealPassCardView)b).ApplyAutomationIds((string?)n));


    MealPassCard? observed;


    public MealPassCardView()
    {
        this.InitializeComponent();
        this.ActionButton.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
                this.ApplyColors();
        };
        this.ApplyColors();
    }


    public Color Accent
    {
        get => (Color)this.GetValue(AccentProperty);
        set => this.SetValue(AccentProperty, value);
    }

    public Color AccentEnd
    {
        get => (Color)this.GetValue(AccentEndProperty);
        set => this.SetValue(AccentEndProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => (ICommand?)this.GetValue(ActionCommandProperty);
        set => this.SetValue(ActionCommandProperty, value);
    }

    public ICommand? AddCommand
    {
        get => (ICommand?)this.GetValue(AddCommandProperty);
        set => this.SetValue(AddCommandProperty, value);
    }

    public ICommand? RemoveCommand
    {
        get => (ICommand?)this.GetValue(RemoveCommandProperty);
        set => this.SetValue(RemoveCommandProperty, value);
    }

    public string? AutomationPrefix
    {
        get => (string?)this.GetValue(AutomationPrefixProperty);
        set => this.SetValue(AutomationPrefixProperty, value);
    }


    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (this.observed != null)
            this.observed.PropertyChanged -= this.OnCardPropertyChanged;

        this.observed = this.BindingContext as MealPassCard;
        if (this.observed != null)
            this.observed.PropertyChanged += this.OnCardPropertyChanged;

        this.UpdateFill();
    }


    void OnCardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MealPassCard.Progress))
            this.UpdateFill();
    }


    void OnTrackSizeChanged(object? sender, EventArgs e) => this.UpdateFill();


    void UpdateFill()
    {
        var progress = this.observed?.Progress ?? 0;
        this.Fill.WidthRequest = Math.Max(0, this.Track.Width) * progress;
    }


    // AutomationId can only be set once, so it goes on as soon as the page gives us the prefix
    void ApplyAutomationIds(string? prefix)
    {
        if (String.IsNullOrWhiteSpace(prefix))
            return;

        this.ActionButton.AutomationId = $"{prefix}PassButton";
        this.AddButton.AutomationId = $"Add{prefix}PassButton";
        this.RemoveButton.AutomationId = $"Remove{prefix}PassButton";
        this.CountLabel.AutomationId = $"{prefix}PassCountLabel";
        this.StatusLabel.AutomationId = $"{prefix}PassStatusLabel";
    }


    // local values beat the global button style's disabled state, so the enabled/disabled look is set here
    void ApplyColors()
    {
        this.Header.Background = new LinearGradientBrush(
            [
                new GradientStop(this.Accent, 0f),
                new GradientStop(this.AccentEnd, 1f)
            ],
            new Point(0, 0),
            new Point(1, 1)
        );
        this.Fill.Background = new LinearGradientBrush(
            [
                new GradientStop(this.Accent, 0f),
                new GradientStop(this.AccentEnd, 1f)
            ],
            new Point(0, 0),
            new Point(1, 0)
        );

        var enabled = this.ActionButton.IsEnabled;
        this.ActionButton.Background = enabled
            ? new LinearGradientBrush(
                [
                    new GradientStop(this.Accent, 0f),
                    new GradientStop(this.AccentEnd, 1f)
                ],
                new Point(0, 0),
                new Point(1, 0)
            )
            : new SolidColorBrush(this.Accent.WithAlpha(0.12f));
        this.ActionButton.TextColor = enabled ? Colors.White : this.AccentEnd;
        this.ActionButton.Shadow = enabled
            ? new Shadow { Brush = this.AccentEnd, Offset = new Point(0, 4), Radius = 10, Opacity = 0.35f }
            : null;
    }
}
