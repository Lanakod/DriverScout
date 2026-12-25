using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum Theme { System, Light, Dark }

public sealed class Settings
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string Language { get; set; } = "ru";
    public Theme Theme { get; set; }
    public DeviceFilter Filter { get; set; }
    public IdKind PreferredId { get; set; }
    public string DefaultProvider { get; set; } = "google";
    public string[] DisabledProviders { get; set; } = [];
    public Dictionary<string, int> ProviderOrder { get; set; } = [];
    public SearchProvider[] CustomProviders { get; set; } = [];
    public int Width { get; set; } = 1150;
    public int Height { get; set; } = 760;

    public SearchProvider[] Providers() => SearchProvider.BuiltIn
        .Concat((CustomProviders ?? []).Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Key) &&
                !string.IsNullOrWhiteSpace(p.Name) && p.Build(@"PCI\VEN_1234&DEV_5678") is not null)
            .Select(p => p with { Category = ProviderCategory.ThirdParty }))
        .DistinctBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
        .Select(p => p with
        {
            Enabled = p.Enabled && !(DisabledProviders ?? []).Contains(p.Key, StringComparer.OrdinalIgnoreCase),
            Order = ProviderOrder?.GetValueOrDefault(p.Key, p.Order) ?? p.Order
        })
        .OrderBy(p => p.Order)
        .ToArray();

    public static Settings Load(string path, out string? error)
    {
        error = null;
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length > 1024 * 1024)
                throw new JsonException("Settings file exceeds 1 MiB.");
            return JsonSerializer.Deserialize<Settings>(input, JsonOptions) ?? new();
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = ex.Message;
            return new();
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool NoSaveSettings { get; set; }

    public void Save(string path)
    {
        if (NoSaveSettings)
            return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
        try
        {
            JsonSerializer.Serialize(output, this, JsonOptions);
            output.Dispose();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            output.Dispose();
            File.Delete(temporary);
        }
    }
}
