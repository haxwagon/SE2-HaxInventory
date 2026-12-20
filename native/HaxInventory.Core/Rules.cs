using System.Text.Json;
using System.Text.Json.Serialization;

namespace HaxInventory.Core;

public sealed class InventorySettings
{
    public List<string> Tasks {get;init;}=[];
    public bool AutoAssign {get;init;}=true;
    public bool AutoPull {get;init;}
    public bool AutoPush {get;init;}
    public bool ServiceFuel {get;set;}
    public bool FeedRefineries {get;set;}
    public bool LiveLcd {get;set;}
    public Dictionary<string,string> Docks {get;init;}=new();
    public bool AutoCraft { get; init; }
    public Dictionary<string, string> Containers { get; init; } = new();
    public Dictionary<string, decimal> Targets { get; init; } = new();

    public Store Apply(Store store)
    {
        if (!Containers.TryGetValue(store.Id, out var tags) && !Containers.TryGetValue(store.Name, out tags))
            return store;
        return store with { Name = store.Name + " " + tags };
    }

    public static InventorySettings Parse(string json)
    {
        var options = new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        try
        {
            using var doc = JsonDocument.Parse(json);
            static void CheckKeys(JsonElement element)
            {
                if (element.ValueKind != JsonValueKind.Object) return;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(property.Name) || !seen.Add(property.Name))
                        throw new InvalidDataException("Blank or duplicate key " + property.Name);
                    CheckKeys(property.Value);
                }
            }
            CheckKeys(doc.RootElement);
            var config = JsonSerializer.Deserialize<InventorySettings>(json, options);
            if (config?.Containers == null || config.Targets == null || config.Docks==null || config.Tasks==null ||
                config.Tasks.Count>16 || config.Tasks.Any(t=>string.IsNullOrWhiteSpace(t)||t.Length>60||t.Any(char.IsControl)) ||
                config.Docks.Count>32 || config.Docks.Values.Any(v=>v is not ("Load" or "Unload")) ||
                config.Targets.Count>64 || config.Containers.Count>128 ||
                config.Targets.Keys.Any(k=>k.Length>256) ||
                config.Containers.Values.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 2048 || Policy.Parse(s).Invalid) ||
                config.Targets.Values.Any(x => x < 0 || x > 1_000_000_000))
                throw new InvalidDataException("Invalid container tags or production target.");
            return config;
        }
        catch (JsonException e) { throw new InvalidDataException("Check HaxInventory.json. " + e.Message, e); }
    }
}

public static class Rules
{
    private static readonly string Folder = Path.GetDirectoryName(typeof(Rules).Assembly.Location) ?? AppContext.BaseDirectory;
    private static readonly string Config = Path.Combine(Folder, "HaxInventory.json");
    public static InventorySettings ReadProfile()
    {
        var file=new FileInfo(Config);
        if(!file.Exists)throw new InvalidDataException("Place HaxInventory.json beside the plugin before importing.");
        if(file.Length>1024*1024)throw new InvalidDataException("HaxInventory.json exceeds 1 MB.");
        var settings=InventorySettings.Parse(File.ReadAllText(Config));
        if(settings.Targets.Count>64)throw new InvalidDataException("Import supports up to 64 production targets.");
        return settings;
    }
    private static readonly object OutputGate = new();
    private static long requested;
    private static string? reportError;
    public static string? TakeReportError() => Interlocked.Exchange(ref reportError, null);

    // The worker receives value snapshots only, never a game component or a live route.
    public static Task QueueReport(IReadOnlyList<Store> stores, IReadOnlyList<Move> moves, InventorySettings settings)
    {
        var serial = Interlocked.Increment(ref requested);
        var captured = DateTimeOffset.UtcNow;
        return Task.Run(() =>
        {
            lock (OutputGate)
            {
                if (serial == Interlocked.Read(ref requested)) WriteReport(stores, moves, settings, captured);
            }
        });
    }

    private static void WriteReport(IReadOnlyList<Store> stores, IReadOnlyList<Move> moves,
        InventorySettings settings, DateTimeOffset captured)
    {
        try
        {
            var report = new
            {
                Created = captured, Stores = stores, Stock = InventoryReport.Count(stores),
                Moves = moves, Settings = settings
            };
            var data = JsonSerializer.SerializeToUtf8Bytes(report, new JsonSerializerOptions { WriteIndented = true });
            var file = Path.Combine(Folder, "HaxInventory-report.json");
            File.WriteAllBytes(file + ".tmp", data);
            File.Move(file + ".tmp", file, overwrite:true);
            // Default System.Text.Json escaping keeps user labels inert in the JSON script element.
            using var template = typeof(Rules).Assembly.GetManifestResourceStream("HaxInventory.preview.html")!;
            using var reader = new StreamReader(template);
            string page = reader.ReadToEnd().Replace("id=\"snapshot\">null</script>",
                "id=\"snapshot\">" + System.Text.Encoding.UTF8.GetString(data) + "</script>");
            var html = Path.ChangeExtension(file, ".html");
            File.WriteAllText(html + ".tmp", page);
            File.Move(html + ".tmp", html, overwrite:true);
            Interlocked.Exchange(ref reportError, null);
        }
        catch (Exception e) { Interlocked.Exchange(ref reportError, e.Message); }
    }
}
