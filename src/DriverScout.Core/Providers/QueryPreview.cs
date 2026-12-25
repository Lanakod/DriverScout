namespace DriverScout.Core;

public sealed record QueryPreview(string Provider, string Domain, string Query, string? HardwareId, string Target,
    Uri Url, bool Custom, bool Sensitive)
{
    public static QueryPreview? Create(SearchProvider provider, SearchId query, SearchTarget target)
    {
        if (provider.BuildSearch(query, target) is not { } link)
            return null;
        var effective = provider.Capabilities.HasFlag(SearchCapability.Target) ? target : SearchTarget.Unspecified;
        return new(provider.Name, link.IdnHost, provider.QueryText(query, effective), query.IsHardwareIdentifier ? query.Value : null,
            effective.Display, link, !Reports.IsBuiltIn(provider), !query.IsHardwareIdentifier || query.Value.Contains('&') ||
            query.Value.Any(char.IsControl));
    }

    public string Describe(Labels labels)
    {
        var custom = Custom ? labels.T("ПОЛЬЗОВАТЕЛЬСКИЙ АДРЕСАТ", "CUSTOM DESTINATION") + Environment.NewLine : "";
        return custom + $"{Provider} · {Domain}" + Environment.NewLine +
            labels.T("Запрос", "Query") + ": " + Query + Environment.NewLine +
            "ID: " + (HardwareId ?? "—") + Environment.NewLine +
            labels.T("Добавлено", "Appended") + ": " + (Target.Length == 0 ? "—" : Target) + Environment.NewLine +
            Url.AbsoluteUri + Environment.NewLine +
            (Sensitive || Custom ? labels.T("Проверьте, нет ли личных данных или секретов в адресе и запросе.",
                "Check the destination and query for personal data or secrets.") : "");
    }
}
