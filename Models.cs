using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RoNModManager;

public static class Data
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public static string Hash(string p) { using var f = File.OpenRead(p); return Convert.ToHexString(SHA256.HashData(f)); }
    public static string HashBytes(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    public static string Id(string s) => HashBytes(Encoding.UTF8.GetBytes(s.ToLowerInvariant()))[..20];
    public static T Load<T>(string file, T fallback) => File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json) ?? throw new IOException("数据文件为空：" + file) : fallback;
    public static void Save<T>(string p, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var tmp = p + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json), new UTF8Encoding(false));
        File.Move(tmp, p, true);
    }
    public static string SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains(':') || Path.IsPathRooted(relative)) throw new IOException("路径不是安全的相对路径：" + relative);
        var bits = relative.Replace('\\', '/').Split('/');
        if (bits.Any(x => x == ".." || x.EndsWith(' ') || x.EndsWith('.') && x != "." || x.IndexOfAny(['\r','\n','\0','*','?','"','<','>','|']) >= 0)) throw new IOException("压缩包含不安全路径：" + relative);
        foreach (var bit in bits.Where(x => x != "." && x.Length > 0))
            if (Regex.IsMatch(bit, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)) throw new IOException("不允许设备名称：" + relative);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("路径越出目标目录：" + relative);
        var cur = full;
        while (cur.Length >= fullRoot.Length)
        {
            if ((File.Exists(cur) || Directory.Exists(cur)) && File.GetAttributes(cur).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("不通过符号链接或目录联接操作：" + cur);
            var parent = Path.GetDirectoryName(cur); if (parent == null || parent == cur) break; cur = parent;
        }
        return full;
    }
    public static IEnumerable<string> Files(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("目录含链接，已停止：" + entry);
            if (Directory.Exists(entry)) { foreach (var f in Files(entry)) yield return f; } else yield return entry;
        }
    }
}

public class FileRecord
{
    public string Path { get; set; } = "";
    public string? Before { get; set; }
    public string After { get; set; } = "";
}
public class ModRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "未知";
    public string Source { get; set; } = "";
    public string UpdateKey { get; set; } = "";
    public bool Active { get; set; } = true;
    public bool Runtime { get; set; }
    public List<FileRecord> Files { get; set; } = [];
    public List<string> Scripts { get; set; } = [];
    public List<string> DeclaredBuilds { get; set; } = [];
    public string DeclaredVersion { get; set; } = "";
    public string MetadataNote { get; set; } = "";
    public string TestedBuild { get; set; } = "";
    public string TestedFingerprint { get; set; } = "";
    public Dictionary<string,string> Dependencies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string InstalledAt { get; set; } = "";
}
public class State
{
    public int Format { get; set; } = 1;
    public List<ModRecord> Mods { get; set; } = [];
    public Dictionary<string,ModLabel> Labels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
public class ModLabel
{
    public string ChineseName { get; set; } = "";
    public string Description { get; set; } = "";
}
public class BatchResult
{
    public List<string> Kept { get; set; } = [];
    public List<string> Deleted { get; set; } = [];
}
public class Change
{
    public string Path { get; set; } = "";
    public string? Before { get; set; }
    public string? After { get; set; }
}
public class Journal
{
    public string Operation { get; set; } = "";
    public State Old { get; set; } = new();
    public State Next { get; set; } = new();
    public List<Change> Changes { get; set; } = [];
}
public class GameInfo
{
    public string Root { get; set; } = "";
    public string Build { get; set; } = "未知";
    public string ExeVersion { get; set; } = "未知";
    public bool HasUE4SS { get; set; }
    public bool FlatUE4SS { get; set; }
}
public class ModView
{
    public ModRecord Record { get; set; } = new();
    public bool Managed { get; set; }
    public string Status { get; set; } = "";
    public string Compatibility { get; set; } = "";
    public string Evidence { get; set; } = "";
    public List<string> VirtualFiles { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}
public class ScanResult
{
    public GameInfo Game { get; set; } = new();
    public List<ModView> Mods { get; set; } = [];
    public List<string> Conflicts { get; set; } = [];
    public List<string> Notices { get; set; } = [];
}
public class PackagePlan
{
    public string UpdateTargetId { get; set; } = "";
    public string UpdateSnapshot { get; set; } = "";
    public string UpdateSummary { get; set; } = "";
    public bool ReplaceAllComponents { get; set; }
    public string GameBuild { get; set; } = "";
    public Dictionary<string,string> PayloadHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Temp { get; set; } = "";
    public string Archive { get; set; } = "";
    public ModRecord Mod { get; set; } = new();
    public Dictionary<string,string> Payload { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,string> RuntimePayload { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Warnings { get; set; } = [];
    public List<string> Errors { get; set; } = [];
    public List<string> Conflicts { get; set; } = [];
    public string Compatibility { get; set; } = "信息不足";
    public string Evidence { get; set; } = "没有可核对的游戏 Build 声明。";
}
public class BuildDeclaration
{
    public string ModId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public JsonElement SteamBuild { get; set; }
    public List<string> GameBuilds { get; set; } = [];
}

public static class Catalog
{
    public const string PakRoot = "ReadyOrNot/Content/Paks/";
    public const string WinRoot = "ReadyOrNot/Binaries/Win64/";
    public const string ModsRoot = WinRoot + "ue4ss/Mods/";
    public const string PatchName = "pakchunk9999999-Local_NoCrack_NoTraps_Health500_P.pak";
    public static readonly string[] BasePaks = ["pakchunk99-Mods_No_Crack_AI_P.pak", "pakchunk999-NoTraps_P.pak", "pakchunk999999-OfficersAsHardAsSteel.pak"];
    public static readonly HashSet<string> Builtins = new(StringComparer.OrdinalIgnoreCase) { "BPModLoaderMod", "BPML_GenericFunctions", "CheatManagerEnablerMod", "ConsoleCommandsMod", "ConsoleEnablerMod", "Keybinds", "LineTraceMod", "SplitScreenMod", "shared" };
    public static (string Key,string Name,string Version,int Nexus) Identify(string file)
    {
        var s = file.ToLowerInvariant();
        if(s.Contains("local_nocrack_notraps_health500")) return ("compat", "AI + 无陷阱 + 500血量 · 本地补丁", "本地构建",0);
        if(s.Contains("officersashardassteel")) return ("steel", "警员硬如钢铁", "1.0",9476);
        if(s.Contains("wounddeformation") || s == "rongore") return ("gore", "Gore Rework V2", "3.0.1",9061);
        if(s.Contains("dynamicblooddrips")) return ("blood", "Dynamic Bleeding Wounds", "1.5.0",9048);
        if(s.Contains("no_crack_ai")) return ("nocrack", "No Crack For You", "13.1",3169);
        if(s.Contains("notraps")) return ("notraps", "NoTraps · 全难度无陷阱", "2",9563);
        if(s.Contains("toomanyrecoil")) return ("tmr", "TMR2 · TooManyRecoil", "2.3",7308);
        if(s.Contains("femalesuspectspack")) return ("female", "Female Suspects Pack", "10",7971);
        if(s.Contains("gas_mask_coexistence")) return ("gasmask", "Gas Mask Coexistence", "1.6",7740);
        if(s.Contains("mods_no_stress")) return ("stress", "No Stress for SWAT", "4.0",3278);
        if(s.Contains("mods_nomercy")) return ("mercy", "No Mercy for Terrorists", "3.0a",3234);
        if(s.Contains("super_legs")) return ("legs", "Super Legs", "3",8769);
        if(s.Contains("breathrecover")) return ("heal", "No Bleed and Breath Heal", "1.5",6848);
        return (Data.Id(file), Path.GetFileNameWithoutExtension(file), "未知",0);
    }
}
