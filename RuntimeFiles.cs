using System.Text.RegularExpressions;

namespace RoNModManager;

// Runtime data is still owned/backed up during removal. Only integrity and
// compatibility checks omit it; code and configuration stay strictly checked.
public static class RuntimeFiles
{
    public static bool IsVolatile(string path)
    {
        var normalized=path.Replace('\\','/');
        if(!normalized.StartsWith(Catalog.ModsRoot,StringComparison.OrdinalIgnoreCase))return false;
        var bits=normalized[Catalog.ModsRoot.Length..].Split('/');
        if(bits.Length<2||bits.Any(x=>x.Length==0||x is "." or ".."))return false;
        if(bits[^1].EndsWith(".log",StringComparison.OrdinalIgnoreCase))return true;
        if(bits.Length!=2)return false;
        var name=bits[1];
        if(name.Equals("log.txt",StringComparison.OrdinalIgnoreCase)||name.EndsWith("_log.txt",StringComparison.OrdinalIgnoreCase))return true;
        // DragRevive journals removed input mappings and deletes this journal
        // after restoring the keys. This is not a blanket exception for .txt.
        return bits[0].Equals("DragRevive",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(name,@"^input_removed_[a-z0-9_-]+\.txt$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
}

public partial class Manager
{
    void SnapshotRuntimeFiles(ModRecord record)
    {
        foreach(var file in record.Files.Where(f=>RuntimeFiles.IsVolatile(f.Path)).ToList())
        {
            if(!File.Exists(GamePath(file.Path))){record.Files.Remove(file);continue;}
            file.After=Put(GamePath(file.Path));
        }
    }
}
