namespace DriverScout.Core;

public enum ProviderCategory { Search, Official, ThirdParty }
public sealed record SearchProvider(string Key, string Name, string Template, ProviderCategory Category,
    bool Enabled = true, int Order = 0)
{
    public static IReadOnlyList<SearchProvider> BuiltIn { get; } = Array.AsReadOnly<SearchProvider>(
    [
        new("google", "Google", "https://www.google.com/search?q={id}", ProviderCategory.Search, Order: 10),
        new("yandex", "Яндекс", "https://yandex.ru/search/?text={id}", ProviderCategory.Search, Order: 20),
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={id}", ProviderCategory.Search, Order: 30),
        new("bing", "Bing", "https://www.bing.com/search?q={id}", ProviderCategory.Search, Order: 40),
        new("driver-ru", "Driver.ru", "https://driver.ru/Search/{id}", ProviderCategory.ThirdParty, Order: 50),
        new("catalog", "Microsoft Update Catalog", "https://www.catalog.update.microsoft.com/Search.aspx?q={id}",
            ProviderCategory.Official, Order: 60)
    ]);

    public Uri? Build(string query)
    {
        const string token = "{id}";
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(Template) ||
            !Template.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            Template.Any(char.IsWhiteSpace) || Template.Any(char.IsControl) || Template.Contains('\\'))
            return null;

        var index = Template.IndexOf(token, StringComparison.Ordinal);
        var authorityEnd = Template.IndexOfAny(['/', '?', '#'], "https://".Length);
        var fragment = Template.IndexOf('#');
        if (authorityEnd < 0 || index <= authorityEnd || (fragment >= 0 && index >= fragment) ||
            Template.IndexOf(token, index + token.Length, StringComparison.Ordinal) >= 0)
            return null;

        var remainder = Template.Remove(index, token.Length);
        if (remainder.Contains('{') || remainder.Contains('}'))
            return null;

        if (Template.LastIndexOf('?', index) < 0 && query is "." or "..")
            return null;

        return ValidateHttps(Template.Replace(token, Uri.EscapeDataString(query), StringComparison.Ordinal));
    }

    public static Uri? ValidateHttps(string url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
        !url.Contains('\\') && !url.Any(char.IsWhiteSpace) && !url.Any(char.IsControl) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.HostNameType != UriHostNameType.Unknown && uri.UserInfo.Length == 0 ? uri : null;
}
