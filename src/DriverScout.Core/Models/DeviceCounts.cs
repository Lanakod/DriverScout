namespace DriverScout.Core;

public sealed record DeviceCounts(int Total, int MissingDriver, int OtherProblems, int Disabled, int StatusUnavailable)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsStatusReview => MissingDriver == 0 && OtherProblems == 0 && StatusUnavailable > 0;

    // Context ancestors and group headers aren't inventory rows. Historical entries
    // count towards the scope but never towards actionable or unknown status.
    public static DeviceCounts FromRows(IReadOnlyCollection<Device> rows) =>
        From(rows.Where(device => !device.IsAbsent).Select(device => device.Status.State)) with { Total = rows.Count };

    public static DeviceCounts From(IEnumerable<DeviceState> states)
    {
        var total = 0;
        var missing = 0;
        var other = 0;
        var disabled = 0;
        var unavailable = 0;
        foreach (var state in states)
        {
            total++;
            switch (state)
            {
                case DeviceState.MissingDriver: missing++; break;
                case DeviceState.Problem: other++; break;
                case DeviceState.Disabled: disabled++; break;
                case DeviceState.Unknown: unavailable++; break;
            }
        }
        return new(total, missing, other, disabled, unavailable);
    }
}
