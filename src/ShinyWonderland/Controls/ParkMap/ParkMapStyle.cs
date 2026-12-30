using Microsoft.Maui.Graphics;

namespace ShinyWonderland.Controls.ParkMap;


/// <summary>
/// The map's own illustrated look - bright lawns, candy coloured lands, chunky paths, pop-up buildings
/// and lollipop trees. Zoom is in screen points per metre.
/// </summary>
public static class ParkMapStyle
{
    // zoom levels (points per metre) - phones open on the whole park around 0.3
    public const float MaxZoom = 9f;
    public const float ShowPathsZoom = 0.4f;
    public const float ShowBuildingsZoom = 0.35f;
    public const float ShowTreesZoom = 0.45f;
    public const float ShowAislesZoom = 0.7f;
    public const float ShowTrackTiesZoom = 2.2f;
    public const float ShowStandardRidesZoom = 0.75f;
    public const float ShowDetailRidesZoom = 1.4f;
    public const float ShowRideNamesZoom = 1.4f;
    public const float ShowHeadlineNamesZoom = 0.6f;
    public const float ShowPoisZoom = 1.8f;
    public const float ShowSlidesZoom = 0.6f;
    public const float ShowRailZoom = 0.9f;
    public const float FadeAreaLabelsZoom = 2.0f;

    // ground
    public static readonly Color Background = Color.FromArgb("#F3E9CF");
    public static readonly Color Park = Color.FromArgb("#A6DA7E");
    public static readonly Color ParkEdge = Color.FromArgb("#4F9A3A");
    public static readonly Color ParkGlow = Color.FromRgba(255, 255, 255, 200);
    public static readonly Color Lawn = Color.FromArgb("#B7E594");
    public static readonly Color Woods = Color.FromArgb("#86C766");
    public static readonly Color Rock = Color.FromArgb("#D9C3A0");
    public static readonly Color Plaza = Color.FromArgb("#FFE6AE");

    // water
    public static readonly Color Water = Color.FromArgb("#45BFEA");
    public static readonly Color Shore = Color.FromArgb("#B4ECFA");
    public static readonly Color Pool = Color.FromArgb("#2FB0F2");
    public static readonly Color Stream = Color.FromArgb("#45BFEA");

    // ways
    public static readonly Color Path = Color.FromArgb("#FFF3D2");
    public static readonly Color PathEdge = Color.FromArgb("#E0B25F");
    public static readonly Color Road = Color.FromArgb("#A5ABB8");
    public static readonly Color RoadEdge = Color.FromArgb("#878D9C");
    public static readonly Color Asphalt = Color.FromArgb("#7B8293");
    public static readonly Color AsphaltEdge = Color.FromArgb("#5F6677");
    public static readonly Color Paint = Color.FromRgba(255, 255, 255, 210);

    // things
    public static readonly Color Building = Color.FromArgb("#FFD9A8");
    public static readonly Color BuildingEdge = Color.FromArgb("#C4834C");
    public static readonly Color BuildingShadow = Color.FromRgba(90, 60, 30, 80);
    public static readonly Color TreeShadow = Color.FromRgba(30, 70, 20, 70);
    public static readonly Color TreeCrown = Color.FromArgb("#4FA436");
    public static readonly Color TreeHighlight = Color.FromArgb("#7FCB5C");
    public static readonly Color Rail = Color.FromArgb("#7A4E2D");
    public static readonly Color Slide = Color.FromArgb("#FF7A2F");
    public static readonly Color SlideEdge = Color.FromArgb("#B84A10");
    public static readonly Color TrackEdge = Color.FromArgb("#2C2440");

    // labels
    public static readonly Color AreaLabel = Color.FromArgb("#2C2440");
    public static readonly Color ParkingLabel = Colors.White;
    public static readonly Color Halo = Color.FromRgba(255, 255, 255, 230);

    // waits
    public static readonly Color WaitShort = Color.FromArgb("#22A447");
    public static readonly Color WaitMedium = Color.FromArgb("#F09A00");
    public static readonly Color WaitLong = Color.FromArgb("#E2373F");
    public static readonly Color WaitUnknown = Color.FromArgb("#6C3AE0");
    public static readonly Color Closed = Color.FromArgb("#9A98A6");

    // markers
    public static readonly Color User = Color.FromArgb("#1E7BF2");
    public static readonly Color Car = Color.FromArgb("#5228B8");
    public static readonly Color Gate = Color.FromArgb("#E2373F");
    public static readonly Color GateStar = Color.FromArgb("#FFD23F");
    public static readonly Color Food = Color.FromArgb("#F07B1F");
    public static readonly Color Restroom = Color.FromArgb("#2A7DE1");
    public static readonly Color Info = Color.FromArgb("#6C3AE0");
    public static readonly Color Atm = Color.FromArgb("#1E9E6A");
    public static readonly Color CalloutText = Color.FromArgb("#1E1E2E");
    public static readonly Color CalloutSubText = Color.FromArgb("#5A5870");

    // candy colours for the themed lands
    public static readonly Color[] AreaTints =
    [
        Color.FromArgb("#FFC93C"),
        Color.FromArgb("#5BB8FF"),
        Color.FromArgb("#FF7EB6"),
        Color.FromArgb("#B28DFF"),
        Color.FromArgb("#FF9F5A"),
        Color.FromArgb("#4FD8C4"),
        Color.FromArgb("#F2E34C"),
        Color.FromArgb("#9BE15D")
    ];

    // each coaster its own colour
    public static readonly Color[] CoasterColors =
    [
        Color.FromArgb("#FF3B5C"),
        Color.FromArgb("#FFB000"),
        Color.FromArgb("#8E44FF"),
        Color.FromArgb("#00A6FF"),
        Color.FromArgb("#FF5FD2"),
        Color.FromArgb("#FF6A00"),
        Color.FromArgb("#00C08B")
    ];


    public static Color WaitColor(ParkMapRide ride) => ride switch
    {
        { IsOpen: false } => Closed,
        { WaitTimeMinutes: null } => WaitUnknown,
        { WaitTimeMinutes: <= 20 } => WaitShort,
        { WaitTimeMinutes: <= 45 } => WaitMedium,
        _ => WaitLong
    };
}
