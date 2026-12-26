using System.Text.Json;
using PowerBI.IA.Models;

namespace PowerBI.IA.Persistence;

public sealed class LocalStore
{
    public string Root { get; }
    private readonly JsonSerializerOptions options = new() { WriteIndented = true };
    public LocalStore(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBI_IA");
        Directory.CreateDirectory(Root);
    }
    public T Read<T>(string name, Func<T> fallback)
    {
        var path = Path.Combine(Root, name + ".json");
        if (!File.Exists(path)) return fallback();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options) ?? throw new InvalidDataException("Archivo vacío: " + path); }
        catch (JsonException ex) { throw new InvalidDataException("La configuración local está dañada. Conservamos el archivo: " + path, ex); }
    }
    public void Save<T>(string name, T value)
    {
        var path = Path.Combine(Root, name + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, options));
        File.Move(temp, path, true);
    }
    public void Log(Guid run, string message)
    {
        var folder = Path.Combine(Root, "Logs"); Directory.CreateDirectory(folder);
        // Metadata only. Never persist stdout, prompts, environment variables or credentials.
        File.AppendAllText(Path.Combine(folder, DateTime.Now.ToString("yyyy-MM-dd") + ".log"), $"{DateTimeOffset.Now:O} {run} {message}{Environment.NewLine}");
    }
}
