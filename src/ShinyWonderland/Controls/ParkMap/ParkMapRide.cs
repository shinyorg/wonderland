namespace ShinyWonderland.Controls.ParkMap;


/// <summary>
/// A ride pin on the park map
/// </summary>
public record ParkMapRide(
    string Id,
    string Name,
    int? WaitTimeMinutes,
    int? PaidWaitTimeMinutes,
    bool IsOpen,
    Position Position
);
