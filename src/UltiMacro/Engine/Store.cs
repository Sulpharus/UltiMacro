using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using UltiMacro.Models;

namespace UltiMacro.Engine;

/// <summary>Persists macros and settings in a "data" folder beside the exe, so the app is portable.</summary>
public sealed class Store
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string DataDir { get; }
    public string ImageDir => Path.Combine(DataDir, "images");
    public ObservableCollection<Macro> Macros { get; private set; } = new();
    public Settings Settings { get; private set; } = new();

    public Store(string? dataDir = null) => DataDir = dataDir ?? Path.Combine(AppContext.BaseDirectory, "data");

    public void Load()
    {
        Directory.CreateDirectory(ImageDir);
        Macros = Read<ObservableCollection<Macro>>("macros.json") ?? new();
        Settings = Read<Settings>("settings.json") ?? new();
    }

    public void Save()
    {
        Directory.CreateDirectory(ImageDir);
        File.WriteAllText(Path.Combine(DataDir, "macros.json"), JsonSerializer.Serialize(Macros, Json));
        File.WriteAllText(Path.Combine(DataDir, "settings.json"), JsonSerializer.Serialize(Settings, Json));
    }

    /// <summary>Writes one macro and the images it uses into a single .ultimacro file (a zip).</summary>
    public void Export(Macro macro, string path)
    {
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("macro.json").Open()))
            writer.Write(JsonSerializer.Serialize(macro, Json));

        var images = macro.Steps.OfType<ImageStep>().Select(s => s.ImagePath);
        if (macro.Trigger == TriggerKind.ImageAppears) images = images.Append(macro.TriggerValue);
        foreach (string name in images.Where(n => n.Length > 0 && !Path.IsPathRooted(n)).Distinct())
        {
            string file = Path.Combine(ImageDir, name);
            if (File.Exists(file)) zip.CreateEntryFromFile(file, "images/" + name);
        }
    }

    /// <summary>Reads a macro exported with <see cref="Export"/>, adds it to the list and copies its images in.</summary>
    public Macro Import(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("macro.json") ?? throw new InvalidDataException("This file is not an UltiMacro export.");
        Macro macro;
        using (var reader = new StreamReader(entry.Open()))
            macro = JsonSerializer.Deserialize<Macro>(reader.ReadToEnd(), Json) ?? throw new InvalidDataException("The macro in this file is empty.");

        Directory.CreateDirectory(ImageDir);
        foreach (var image in zip.Entries.Where(e => e.FullName.StartsWith("images/", StringComparison.Ordinal)))
        {
            // Entry.Name is the bare file name, so a crafted archive cannot write outside the image folder.
            if (!image.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            string target = Path.Combine(ImageDir, image.Name);
            if (!File.Exists(target)) image.ExtractToFile(target);
        }
        Macros.Add(macro);
        return macro;
    }

    private T? Read<T>(string file) where T : class
    {
        string path = Path.Combine(DataDir, file);
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
    }
}
