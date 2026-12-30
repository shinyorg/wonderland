using Microsoft.Maui.Graphics;

namespace ShinyWonderland.Controls.ParkMap;


/// <summary>
/// Draws the park map. World units are metres (x east, y south); screen = world * Zoom + Offset.
/// The base map is drawn under one canvas transform from prebuilt paths, everything on top
/// (labels, pins, callout) is drawn in screen points so it stays crisp and readable at any zoom.
/// </summary>
public class ParkMapDrawable : IDrawable
{
    const float PinRadius = 13f;
    const float SmallPinRadius = 7f;

    public ParkMapData? Map { get; set; }
    public IReadOnlyList<PlacedRide> Rides { get; set; } = [];
    public PointF? User { get; set; }
    public PointF? Car { get; set; }
    public string? SelectedRideId { get; set; }

    public float Zoom { get; set; } = 0.4f;
    public PointF Offset { get; set; }

    readonly List<RectF> occupied = [];
    readonly List<(PlacedRide Ride, PointF Point, float Radius)> drawnPins = [];


    public PointF ToScreen(PointF world) => new(world.X * this.Zoom + this.Offset.X, world.Y * this.Zoom + this.Offset.Y);
    public PointF ToWorld(PointF screen) => new((screen.X - this.Offset.X) / this.Zoom, (screen.Y - this.Offset.Y) / this.Zoom);


    public static bool IsVisibleAt(RideTier tier, float zoom) => tier switch
    {
        RideTier.Headline => true,
        RideTier.Standard => zoom >= ParkMapStyle.ShowStandardRidesZoom,
        _ => zoom >= ParkMapStyle.ShowDetailRidesZoom
    };


    /// <summary>
    /// The pin under a tap, using the pins as they were last drawn (so hidden tiers can't be hit)
    /// </summary>
    public PlacedRide? HitTest(PointF screen)
    {
        const float slop = 10f;
        return this.drawnPins
            .Where(x => Distance(x.Point, screen) <= x.Radius + slop)
            .OrderBy(x => Distance(x.Point, screen))
            .Select(x => x.Ride)
            .FirstOrDefault();
    }


    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.FillColor = ParkMapStyle.Background;
        canvas.FillRectangle(dirtyRect);

        if (this.Map == null)
            return;

        this.occupied.Clear();
        this.drawnPins.Clear();

        canvas.SaveState();
        canvas.Translate(this.Offset.X, this.Offset.Y);
        canvas.Scale(this.Zoom, this.Zoom);
        this.DrawBaseMap(canvas, this.Map);
        canvas.RestoreState();

        this.DrawMarkers(canvas);
        this.DrawPois(canvas, this.Map, dirtyRect);
        this.DrawRides(canvas, dirtyRect);
        this.DrawAreaLabels(canvas, this.Map);
        this.DrawCallout(canvas, dirtyRect);
        DrawCompass(canvas, dirtyRect);
        this.DrawFooter(canvas, dirtyRect, this.Map);
    }


    void DrawBaseMap(ICanvas canvas, ParkMapData map)
    {
        var z = this.Zoom;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;

        // stroke widths are in screen points, or in metres clamped to a screen range so lines grow as you zoom
        float Px(float points) => points / z;
        float Metres(float metres, float minPoints, float maxPoints) => Math.Clamp(metres * z, minPoints, maxPoints) / z;

        // --- outside the gates: lots and the roads to them
        Stroke(canvas, map.GetLayer("road"), ParkMapStyle.RoadEdge, Metres(8f, 2.4f, 40f));
        Stroke(canvas, map.GetLayer("road"), ParkMapStyle.Road, Metres(6.5f, 1.8f, 34f));
        Fill(canvas, map.GetLayer("parking"), ParkMapStyle.Asphalt);
        Stroke(canvas, map.GetLayer("parking"), ParkMapStyle.AsphaltEdge, Px(1.5f));
        if (z >= ParkMapStyle.ShowAislesZoom)
        {
            // painted lane lines down the aisles
            canvas.StrokeDashPattern = [3f, 3f];
            Stroke(canvas, map.GetLayer("aisle"), ParkMapStyle.Paint, Metres(0.35f, 0.8f, 2.5f));
            canvas.StrokeDashPattern = null;
        }

        // --- the park: a sticker on the page - white glow, bold edge, bright lawn
        Stroke(canvas, map.GetLayer("park"), ParkMapStyle.ParkGlow, Px(9f));
        Stroke(canvas, map.GetLayer("park"), ParkMapStyle.ParkEdge, Px(4f));
        Fill(canvas, map.GetLayer("park"), ParkMapStyle.Park);

        // candy coloured lands, strongest on the overview, softening as the detail comes in
        var tintAlpha = 0.22f + Math.Clamp(1f - (z - 0.4f) / 1.6f, 0f, 1f) * 0.3f;
        foreach (var (path, tint) in map.Areas)
            Fill(canvas, path, ParkMapStyle.AreaTints[tint].WithAlpha(tintAlpha));

        Fill(canvas, map.GetLayer("green"), ParkMapStyle.Lawn.WithAlpha(0.75f));
        Fill(canvas, map.GetLayer("forest"), ParkMapStyle.Woods.WithAlpha(0.85f));
        Fill(canvas, map.GetLayer("rock"), ParkMapStyle.Rock);
        Fill(canvas, map.GetLayer("plaza"), ParkMapStyle.Plaza);

        // dashed white borders between the lands
        canvas.StrokeDashPattern = [4f, 3f];
        foreach (var (path, _) in map.Areas)
            Stroke(canvas, path, ParkMapStyle.Halo, Px(1.6f));
        canvas.StrokeDashPattern = null;

        // water with a light shoreline
        Stroke(canvas, map.GetLayer("water"), ParkMapStyle.Shore, Metres(3f, 2f, 10f));
        Fill(canvas, map.GetLayer("water"), ParkMapStyle.Water);
        Stroke(canvas, map.GetLayer("waterline"), ParkMapStyle.Stream, Metres(3f, 1.5f, 8f));
        Stroke(canvas, map.GetLayer("pool"), Colors.White, Metres(1f, 1.5f, 4f));
        Fill(canvas, map.GetLayer("pool"), ParkMapStyle.Pool);

        // chunky outlined paths
        if (z >= ParkMapStyle.ShowPathsZoom)
        {
            Stroke(canvas, map.GetLayer("path"), ParkMapStyle.PathEdge, Metres(5.5f, 2.6f, 36f));
            Stroke(canvas, map.GetLayer("path"), ParkMapStyle.Path, Metres(4.2f, 1.8f, 30f));
        }

        // pop-up buildings: a soft drop shadow, then the roof
        if (z >= ParkMapStyle.ShowBuildingsZoom && map.GetLayer("building") is { } buildings)
        {
            canvas.SaveState();
            canvas.Translate(Px(2f), Px(2.5f));
            Fill(canvas, buildings, ParkMapStyle.BuildingShadow);
            canvas.RestoreState();
            Fill(canvas, buildings, ParkMapStyle.Building);
            Stroke(canvas, buildings, ParkMapStyle.BuildingEdge, Px(z >= 1f ? 1.2f : 0.7f));
        }

        if (z >= ParkMapStyle.ShowTreesZoom)
        {
            Fill(canvas, map.TreeShadows, ParkMapStyle.TreeShadow);
            Fill(canvas, map.TreeCrowns, ParkMapStyle.TreeCrown);
            Fill(canvas, map.TreeHighlights, ParkMapStyle.TreeHighlight);
        }

        if (z >= ParkMapStyle.ShowRailZoom && map.GetLayer("rail") is { } rail)
        {
            Stroke(canvas, rail, ParkMapStyle.Rail, Metres(1.6f, 1.4f, 8f));
            canvas.StrokeDashPattern = [0.6f, 1.2f];
            Stroke(canvas, rail, ParkMapStyle.Rail, Metres(3.2f, 3f, 16f));
            canvas.StrokeDashPattern = null;
        }

        if (z >= ParkMapStyle.ShowSlidesZoom)
        {
            Stroke(canvas, map.GetLayer("slide"), ParkMapStyle.SlideEdge, Metres(2.6f, 2.2f, 16f));
            Stroke(canvas, map.GetLayer("slide"), ParkMapStyle.Slide, Metres(1.8f, 1.4f, 12f));
        }

        // the coasters are the stars: dark outline, their own colour, and track ties up close
        var trackWidth = Metres(1.6f, 1.8f, 12f);
        foreach (var (path, color) in map.Coasters)
            Stroke(canvas, path, ParkMapStyle.TrackEdge, trackWidth + Px(2f));

        foreach (var (path, color) in map.Coasters)
            Stroke(canvas, path, ParkMapStyle.CoasterColors[color], trackWidth);

        if (z >= ParkMapStyle.ShowTrackTiesZoom)
        {
            canvas.StrokeLineCap = LineCap.Butt;
            canvas.StrokeDashPattern = [0.25f, 0.9f];
            foreach (var (path, _) in map.Coasters)
                Stroke(canvas, path, ParkMapStyle.Paint, trackWidth);

            canvas.StrokeDashPattern = null;
            canvas.StrokeLineCap = LineCap.Round;
        }
    }


    void DrawPois(ICanvas canvas, ParkMapData map, RectF bounds)
    {
        foreach (var poi in map.Pois.Where(x => x.Type == "gate"))
            this.DrawGate(canvas, this.ToScreen(poi.Point), poi.Name ?? "Main Gate");

        if (this.Zoom < ParkMapStyle.ShowPoisZoom)
            return;

        const float r = 8f;
        foreach (var poi in map.Pois.Where(x => x.Type != "gate"))
        {
            var p = this.ToScreen(poi.Point);
            var rect = new RectF(p.X - r, p.Y - r, r * 2, r * 2);
            var clash = !bounds.Contains(p) || this.occupied.Any(x => x.IntersectsWith(rect));
            if (!clash)
            {
                this.occupied.Add(rect);
                DrawPoiBadge(canvas, poi.Type, p, r);
            }
        }
    }


    static void DrawPoiBadge(ICanvas canvas, string type, PointF p, float r)
    {
        var color = type switch
        {
            "food" => ParkMapStyle.Food,
            "wc" => ParkMapStyle.Restroom,
            "atm" => ParkMapStyle.Atm,
            _ => ParkMapStyle.Info
        };
        canvas.FillColor = Colors.White;
        canvas.FillRoundedRectangle(p.X - r - 1.5f, p.Y - r - 1.5f, r * 2 + 3, r * 2 + 3, 5);
        canvas.FillColor = color;
        canvas.FillRoundedRectangle(p.X - r, p.Y - r, r * 2, r * 2, 4);

        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 1.4f;
        canvas.StrokeLineCap = LineCap.Round;
        if (type == "food")
        {
            // fork & knife
            canvas.DrawLine(p.X - 3, p.Y - 4.5f, p.X - 3, p.Y + 4.5f);
            canvas.DrawLine(p.X - 4.6f, p.Y - 4.5f, p.X - 4.6f, p.Y - 1.5f);
            canvas.DrawLine(p.X - 1.4f, p.Y - 4.5f, p.X - 1.4f, p.Y - 1.5f);
            canvas.DrawLine(p.X - 4.6f, p.Y - 1.2f, p.X - 1.4f, p.Y - 1.2f);
            canvas.DrawLine(p.X + 3, p.Y - 4.5f, p.X + 3, p.Y + 4.5f);
            canvas.DrawLine(p.X + 3, p.Y - 4.5f, p.X + 4.4f, p.Y - 1f);
            return;
        }

        var glyph = type switch
        {
            "wc" => "WC",
            "atm" => "$",
            _ => "i"
        };
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = glyph.Length > 1 ? 7.5f : 11f;
        canvas.FontColor = Colors.White;
        canvas.DrawString(glyph, p.X - r, p.Y - r, r * 2, r * 2, HorizontalAlignment.Center, VerticalAlignment.Center);
    }


    void DrawGate(ICanvas canvas, PointF p, string name)
    {
        // a red banner with a gold star - the way in and out
        const float fontSize = 11f;
        var font = Microsoft.Maui.Graphics.Font.DefaultBold;
        var size = canvas.GetStringSize(name, font, fontSize);
        var rect = new RectF(p.X - (size.Width + 34) / 2, p.Y - 13, size.Width + 34, 26);

        canvas.SaveState();
        canvas.SetShadow(new SizeF(0, 2), 4, Color.FromRgba(0, 0, 0, 80));
        canvas.FillColor = ParkMapStyle.Gate;
        canvas.FillRoundedRectangle(rect, 13);
        canvas.RestoreState();
        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 2;
        canvas.DrawRoundedRectangle(rect, 13);

        canvas.FillColor = ParkMapStyle.GateStar;
        canvas.FillPath(Star(new PointF(rect.X + 14, p.Y), 7.5f, 3.2f));

        canvas.Font = font;
        canvas.FontSize = fontSize;
        canvas.FontColor = Colors.White;
        canvas.DrawString(name, new RectF(rect.X + 24, rect.Y, size.Width + 4, rect.Height), HorizontalAlignment.Left, VerticalAlignment.Center);
        this.occupied.Add(rect);
    }


    static void DrawCompass(ICanvas canvas, RectF bounds)
    {
        var c = new PointF(bounds.Right - 26, bounds.Top + 26);
        canvas.SaveState();
        canvas.SetShadow(new SizeF(0, 1), 3, Color.FromRgba(0, 0, 0, 60));
        canvas.FillColor = Colors.White.WithAlpha(0.92f);
        canvas.FillCircle(c, 17);
        canvas.RestoreState();

        var north = new PathF();
        north.MoveTo(c.X, c.Y - 13);
        north.LineTo(c.X + 5, c.Y);
        north.LineTo(c.X - 5, c.Y);
        north.Close();
        var south = new PathF();
        south.MoveTo(c.X, c.Y + 13);
        south.LineTo(c.X + 5, c.Y);
        south.LineTo(c.X - 5, c.Y);
        south.Close();

        canvas.FillColor = ParkMapStyle.Gate;
        canvas.FillPath(north);
        canvas.FillColor = ParkMapStyle.Closed;
        canvas.FillPath(south);
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = 8;
        canvas.FontColor = Colors.White;
        canvas.DrawString("N", c.X - 5, c.Y - 9, 10, 8, HorizontalAlignment.Center, VerticalAlignment.Center);
    }


    static PathF Star(PointF c, float outer, float inner)
    {
        var path = new PathF();
        for (var i = 0; i < 10; i++)
        {
            var radius = i % 2 == 0 ? outer : inner;
            var angle = -MathF.PI / 2 + i * MathF.PI / 5;
            var point = new PointF(c.X + radius * MathF.Cos(angle), c.Y + radius * MathF.Sin(angle));
            if (i == 0)
                path.MoveTo(point);
            else
                path.LineTo(point);
        }
        path.Close();
        return path;
    }


    void DrawMarkers(ICanvas canvas)
    {
        if (this.Car is { } car)
        {
            var p = this.ToScreen(car);
            this.DrawTeardrop(canvas, p, ParkMapStyle.Car, "P");
        }

        if (this.User is { } user)
        {
            var p = this.ToScreen(user);
            canvas.FillColor = ParkMapStyle.User.WithAlpha(0.18f);
            canvas.FillCircle(p, 18);
            canvas.FillColor = Colors.White;
            canvas.FillCircle(p, 8);
            canvas.FillColor = ParkMapStyle.User;
            canvas.FillCircle(p, 6);
            this.occupied.Add(new RectF(p.X - 8, p.Y - 8, 16, 16));
        }
    }


    void DrawRides(ICanvas canvas, RectF bounds)
    {
        var z = this.Zoom;
        var view = bounds.Inflate(PinRadius * 2, PinRadius * 2);

        // most important first so they win label space; selected ride always on top
        var visible = this.Rides
            .Where(x => IsVisibleAt(x.Tier, z))
            .Select(x => (Ride: x, Point: this.ToScreen(x.Point)))
            .Where(x => view.Contains(x.Point))
            .OrderBy(x => x.Ride.Id == this.SelectedRideId)
            .ThenByDescending(x => x.Ride.Tier)
            .ThenBy(x => x.Ride.Ride.IsOpen)
            .ToList();

        // big pins with the wait in them once zoomed past the overview, dots before that for everything but the headliners
        foreach (var (ride, point) in visible)
        {
            var large = ride.Tier == RideTier.Headline || z >= ParkMapStyle.ShowStandardRidesZoom * 1.3f;
            var radius = large ? PinRadius : SmallPinRadius;
            this.DrawPin(canvas, ride, point, radius, large);
            this.drawnPins.Add((ride, point, radius));
            this.occupied.Add(new RectF(point.X - radius, point.Y - radius, radius * 2, radius * 2));
        }

        // names under the pins, skipping any that would collide - headliners get first pick
        foreach (var (ride, point) in visible.AsEnumerable().Reverse())
        {
            var showName = z >= ParkMapStyle.ShowRideNamesZoom ||
                           (ride.Tier == RideTier.Headline && z >= ParkMapStyle.ShowHeadlineNamesZoom);

            if (showName && ride.Ride.Id != this.SelectedRideId)
                this.DrawPill(canvas, ride.Ride.Name, new PointF(point.X, point.Y + PinRadius + 9), ride.Ride.IsOpen);
        }
    }


    void DrawPin(ICanvas canvas, PlacedRide ride, PointF p, float radius, bool showWait)
    {
        var selected = ride.Ride.Id == this.SelectedRideId;
        if (selected)
            radius += 3;

        canvas.SaveState();
        canvas.SetShadow(new SizeF(0, 1.5f), 3, Color.FromRgba(0, 0, 0, 90));
        canvas.FillColor = Colors.White;
        canvas.FillCircle(p, radius + 2);
        canvas.RestoreState();

        canvas.FillColor = ParkMapStyle.WaitColor(ride.Ride);
        canvas.FillCircle(p, radius);

        if (selected)
        {
            canvas.StrokeColor = ParkMapStyle.CalloutText;
            canvas.StrokeSize = 2;
            canvas.DrawCircle(p, radius + 3.5f);
        }

        if (!showWait)
            return;

        var text = ride.Ride switch
        {
            { IsOpen: false } => "–",
            { WaitTimeMinutes: { } wait } => wait.ToString(),
            _ => "•"
        };
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = text.Length > 2 ? 9 : 11;
        canvas.FontColor = Colors.White;
        canvas.DrawString(text, p.X - radius, p.Y - radius, radius * 2, radius * 2, HorizontalAlignment.Center, VerticalAlignment.Center);
    }


    void DrawPill(ICanvas canvas, string text, PointF center, bool isOpen)
    {
        const float fontSize = 10.5f;
        var font = Microsoft.Maui.Graphics.Font.DefaultBold;
        var size = canvas.GetStringSize(text, font, fontSize);
        var rect = new RectF(center.X - size.Width / 2 - 6, center.Y - size.Height / 2 - 3, size.Width + 12, size.Height + 6);

        if (this.occupied.Any(x => x.IntersectsWith(rect)))
            return;

        this.occupied.Add(rect);
        canvas.FillColor = ParkMapStyle.Halo;
        canvas.FillRoundedRectangle(rect, rect.Height / 2);
        canvas.Font = font;
        canvas.FontSize = fontSize;
        canvas.FontColor = isOpen ? ParkMapStyle.CalloutText : ParkMapStyle.Closed;
        canvas.DrawString(text, rect, HorizontalAlignment.Center, VerticalAlignment.Center);
    }


    void DrawAreaLabels(ICanvas canvas, ParkMapData map)
    {
        var z = this.Zoom;
        var alpha = Math.Clamp(1f - (z - ParkMapStyle.FadeAreaLabelsZoom) / 1.5f, 0f, 1f);
        if (alpha <= 0.05f)
            return;

        var font = Microsoft.Maui.Graphics.Font.DefaultBold;
        var fontSize = Math.Clamp(10f + z * 4f, 11f, 16f);

        foreach (var label in map.Labels)
        {
            var text = label.IsParking ? "P  PARKING" : label.Text.ToUpperInvariant();
            var center = this.ToScreen(label.Point);
            var size = canvas.GetStringSize(text, font, fontSize);
            var rect = new RectF(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);

            if (this.occupied.Any(x => x.IntersectsWith(rect)))
                continue;

            this.occupied.Add(rect);
            canvas.Font = font;
            canvas.FontSize = fontSize;

            // halo: offset copies in white, then the label (lot names sit straight on the asphalt)
            if (!label.IsParking)
            {
                canvas.FontColor = ParkMapStyle.Halo.WithAlpha(alpha * 0.9f);
                foreach (var (dx, dy) in new[] { (-1.4f, 0f), (1.4f, 0f), (0f, -1.4f), (0f, 1.4f), (-1f, -1f), (1f, 1f) })
                    canvas.DrawString(text, rect.Offset(dx, dy), HorizontalAlignment.Center, VerticalAlignment.Center);
            }

            var color = label.IsParking ? ParkMapStyle.ParkingLabel : ParkMapStyle.AreaLabel;
            canvas.FontColor = color.WithAlpha(alpha);
            canvas.DrawString(text, rect, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
    }


    void DrawCallout(ICanvas canvas, RectF bounds)
    {
        var selected = this.Rides.FirstOrDefault(x => x.Ride.Id == this.SelectedRideId);
        if (selected == null)
            return;

        var anchor = this.ToScreen(selected.Point);
        var ride = selected.Ride;
        var title = ride.Name;
        var detail = ride switch
        {
            { IsOpen: false } => "Closed",
            { WaitTimeMinutes: { } wait, PaidWaitTimeMinutes: { } paid } => $"Wait {wait} min  ·  Fast Lane {paid} min",
            { WaitTimeMinutes: { } wait } => $"Wait {wait} min",
            _ => "Open"
        };

        var titleFont = Microsoft.Maui.Graphics.Font.DefaultBold;
        var bodyFont = Microsoft.Maui.Graphics.Font.Default;
        var titleSize = canvas.GetStringSize(title, titleFont, 15);
        var detailSize = canvas.GetStringSize(detail, bodyFont, 12.5f);

        var width = Math.Min(Math.Max(titleSize.Width, detailSize.Width) + 28, bounds.Width - 16);
        var height = titleSize.Height + detailSize.Height + 22;
        var x = Math.Clamp(anchor.X - width / 2, bounds.Left + 8, bounds.Right - width - 8);
        var y = anchor.Y - PinRadius - 14 - height;
        if (y < bounds.Top + 8)
            y = anchor.Y + PinRadius + 14; // no room above - flip below the pin

        var rect = new RectF(x, y, width, height);

        canvas.SaveState();
        canvas.SetShadow(new SizeF(0, 3), 8, Color.FromRgba(0, 0, 0, 70));
        canvas.FillColor = Colors.White;
        canvas.FillRoundedRectangle(rect, 12);
        canvas.RestoreState();

        canvas.FillColor = ParkMapStyle.WaitColor(ride);
        canvas.FillRoundedRectangle(new RectF(rect.X, rect.Y, 6, rect.Height), 3);

        canvas.Font = titleFont;
        canvas.FontSize = 15;
        canvas.FontColor = ParkMapStyle.CalloutText;
        canvas.DrawString(title, new RectF(rect.X + 16, rect.Y + 8, rect.Width - 24, titleSize.Height + 2), HorizontalAlignment.Left, VerticalAlignment.Center, TextFlow.ClipBounds);

        canvas.Font = bodyFont;
        canvas.FontSize = 12.5f;
        canvas.FontColor = ParkMapStyle.CalloutSubText;
        canvas.DrawString(detail, new RectF(rect.X + 16, rect.Y + 12 + titleSize.Height, rect.Width - 24, detailSize.Height + 2), HorizontalAlignment.Left, VerticalAlignment.Center, TextFlow.ClipBounds);
    }


    void DrawFooter(ICanvas canvas, RectF bounds, ParkMapData map)
    {
        // scale bar - pick a round distance that is 60-140pt long
        float[] steps = [5, 10, 20, 25, 50, 100, 200, 250, 500];
        var metres = steps.FirstOrDefault(x => x * this.Zoom >= 60, 500);
        var length = metres * this.Zoom;
        var left = bounds.Left + 12;
        var baseline = bounds.Bottom - 22;

        canvas.StrokeColor = ParkMapStyle.CalloutSubText;
        canvas.StrokeSize = 2;
        canvas.StrokeLineCap = LineCap.Butt;
        canvas.DrawLine(left, baseline, left + length, baseline);
        canvas.DrawLine(left, baseline - 4, left, baseline);
        canvas.DrawLine(left + length, baseline - 4, left + length, baseline);

        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = 10;
        canvas.FontColor = ParkMapStyle.CalloutSubText;
        canvas.DrawString($"{metres:0} m", left, baseline - 6, HorizontalAlignment.Left);
        canvas.DrawString(map.Attribution, left, bounds.Bottom - 6, HorizontalAlignment.Left);
    }


    void DrawTeardrop(ICanvas canvas, PointF tip, Color color, string glyph)
    {
        const float r = 12;
        var center = new PointF(tip.X, tip.Y - r - 8);
        var path = new PathF();
        path.MoveTo(tip.X, tip.Y);
        path.LineTo(tip.X - r * 0.75f, center.Y + r * 0.55f);
        path.LineTo(tip.X + r * 0.75f, center.Y + r * 0.55f);
        path.Close();

        canvas.SaveState();
        canvas.SetShadow(new SizeF(0, 1.5f), 3, Color.FromRgba(0, 0, 0, 90));
        canvas.FillColor = color;
        canvas.FillPath(path);
        canvas.FillCircle(center, r);
        canvas.RestoreState();

        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 2;
        canvas.DrawCircle(center, r);
        canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = 13;
        canvas.FontColor = Colors.White;
        canvas.DrawString(glyph, center.X - r, center.Y - r, r * 2, r * 2, HorizontalAlignment.Center, VerticalAlignment.Center);
        this.occupied.Add(new RectF(center.X - r, center.Y - r, r * 2, r * 2 + 8));
    }


    static void Fill(ICanvas canvas, PathF? path, Color color)
    {
        if (path == null)
            return;

        canvas.FillColor = color;
        canvas.FillPath(path);
    }


    static void Stroke(ICanvas canvas, PathF? path, Color color, float size)
    {
        if (path == null)
            return;

        canvas.StrokeColor = color;
        canvas.StrokeSize = size;
        canvas.DrawPath(path);
    }


    static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}


/// <summary>
/// A ride projected onto the map with its zoom tier worked out
/// </summary>
public record PlacedRide(ParkMapRide Ride, PointF Point, RideTier Tier)
{
    public string Id => this.Ride.Id;
}
