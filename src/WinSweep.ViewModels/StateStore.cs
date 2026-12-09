using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSweep.ViewModels;

public sealed class StateStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string FilePath { get; }

    public StateStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinSweep", "state.json");
    }

    /// <summary>Returns defaults if the file is missing or unreadable.</summary>
    public SaveData Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new SaveData();
            return JsonSerializer.Deserialize<SaveData>(File.ReadAllText(FilePath), Options) ?? new SaveData();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new SaveData();
        }
    }

    /// <summary>Writes to a temp file first, then swaps it in, so a crash can't corrupt the real file.</summary>
    public void Save(SaveData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Saving is best effort. A failed save must never crash the game.
        }
    }
}