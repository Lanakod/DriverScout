namespace DriverScout.Core;

public enum Presence { Unknown, Present, NotPresent }
public enum PresenceSource { Unknown, PresentSet, IsPresent, ConfigurationManager }
public enum ScanCoverage { Unknown, PresentOnly, AllRegistered }
public enum SnapshotFreshness { Unknown, Current, HardwareChanged, ScanFailed, Scanning }

public readonly record struct PresenceEvidence(Presence Value, PresenceSource Source, bool Disappeared)
{
    public static PresenceEvidence Resolve(bool registered, bool? property, uint? locate, bool removed)
    {
        if (removed || !registered && property == false)
            return new(Presence.Unknown, PresenceSource.Unknown, true);
        if (property is bool present)
            return new(present ? Presence.Present : Presence.NotPresent, PresenceSource.IsPresent, false);
        if (locate == 0)
            return new(Presence.Present, PresenceSource.ConfigurationManager, false);
        return registered ? default : new(Presence.Present, PresenceSource.PresentSet, false);
    }
}

public readonly record struct PresenceCounts(int Present, int NotPresent, int Unknown)
{
    public static PresenceCounts From(IEnumerable<Device> devices)
    {
        int present = 0, absent = 0, unknown = 0;
        foreach (var device in devices)
            switch (device.Presence)
            {
                case Presence.Present: present++; break;
                case Presence.NotPresent: absent++; break;
                default: unknown++; break;
            }
        return new(present, absent, unknown);
    }
}
