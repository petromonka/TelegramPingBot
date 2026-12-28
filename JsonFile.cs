using System.Text.Json;

internal static class JsonFile
{
    public static T Read<T>(string path, T fallback) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path))
                ?? throw new JsonException($"Unexpected null in {Path.GetFileName(path)}.");
        }
        catch (FileNotFoundException) { return fallback; }
    }

    public static void Save<T>(string path, T value)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value));
        File.Move(temp, path, overwrite: true);
    }
}
