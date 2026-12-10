using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RoNModManager;

public partial class Manager
{
    public static string SourceUpdateKey(string source)
    {
        var name=Path.GetFileName(source);
        if(new[]{".zip",".rar",".7z",".pak"}.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase))name=Path.GetFileNameWithoutExtension(name);
        var match=Regex.Match(name,@"^.+?\s(?<id>\d{3,8})\s\S+\s20\d{2}-\d{2}-\d{2}(?:T|\s)");
        if(!match.Success)match=Regex.Match(name,@"^.+?-(?<id>\d{3,8})-(?:[^-]+-)+\d{9,13}$");
        return match.Success?"nexus-readyornot:"+match.Groups["id"].Value:"";
    }
    static string UpdateStamp(ModRecord mod)=>Data.HashBytes(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
    {
        mod.Id,mod.Active,mod.InstalledAt,
        Files=mod.Files.Where(f=>!RuntimeFiles.IsVolatile(f.Path)).OrderBy(f=>f.Path,StringComparer.OrdinalIgnoreCase).Select(f=>new{f.Path,f.Before,f.After}),
        Scripts=mod.Scripts.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)
    })));
    static string Key(ModRecord mod)=>string.IsNullOrEmpty(mod.UpdateKey)?SourceUpdateKey(mod.Source):mod.UpdateKey;
    public static bool ReplacesComponent(PackagePlan plan,string path)
    {
        if(plan.ReplaceAllComponents)return true;
        if(path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase))return plan.Payload.Keys.Any(x=>x.EndsWith(".pak",StringComparison.OrdinalIgnoreCase));
        if(path.StartsWith(Catalog.ModsRoot,StringComparison.OrdinalIgnoreCase))return plan.Mod.Scripts.Count>0;
        return false;
    }
    void PrepareUpdate(PackagePlan plan,ScanResult scan,string? explicitTarget)
    {
        var key=Key(plan.Mod);
        var candidates=scan.Mods.Where(x=>!x.Record.Runtime&&(explicitTarget!=null?x.Record.Id==explicitTarget:
            x.Record.Id==plan.Mod.Id||key.Length>0&&Key(x.Record)==key)).ToList();
        // Prefer an active install over an old recovery copy of the same download.
        if(explicitTarget==null&&candidates.Any(x=>x.Record.Active))candidates=candidates.Where(x=>x.Record.Active).ToList();
        if(candidates.Count>1){plan.Errors.Add("找到多个可能的旧版，未自动替换。请只选中目标模组，使用“更新单项”。");return;}
        if(candidates.Count==0){if(explicitTarget!=null)plan.Errors.Add("更新目标不存在或是共享加载器，请重新选择。");return;}
        var old=candidates[0].Record;
        if(scan.Mods.Any(x=>x.Record.Id==plan.Mod.Id&&x.Record.Id!=old.Id)){plan.Errors.Add("新包身份已被其他模组占用，无法作为所选模组的更新。");return;}
        plan.UpdateTargetId=old.Id;plan.UpdateSnapshot=UpdateStamp(old);plan.ReplaceAllComponents=explicitTarget!=null;
        plan.Mod.Id=old.Id;
        if(string.IsNullOrEmpty(plan.Mod.UpdateKey))plan.Mod.UpdateKey=key.Length>0?key:old.UpdateKey;
        var removed=old.Active?old.Files.Where(f=>ReplacesComponent(plan,f.Path)&&!plan.Payload.Keys.Any(k=>Same(k,f.Path))&&!f.Path.EndsWith("/enabled.txt",StringComparison.OrdinalIgnoreCase)&&!(RuntimeFiles.IsVolatile(f.Path)&&plan.Mod.Scripts.Any(s=>f.Path.StartsWith(Catalog.ModsRoot+s+"/",StringComparison.OrdinalIgnoreCase)))).Select(f=>f.Path).ToList():[];
        plan.UpdateSummary=(explicitTarget!=null?"手动指定更新目标：":"已识别同一模组：")+old.Name+"\r\n版本："+old.Version+" → "+plan.Mod.Version+
            "\r\n"+(old.Active?"将替换本次更新包含的组件，并清理这些组件的旧版文件。":"将替换旧恢复记录并安装本次导入版本。")+
            (explicitTarget==null?"未随包提供的另一类组件（PAK / UE4SS 脚本）保留。":"本次替换整个所选模组，请提供完整更新包。")+
            (removed.Count>0?"\r\n将移除旧文件：\r\n"+string.Join("\r\n",removed):"");
        if(plan.Mod.Version=="未知"||old.Version=="未知")plan.Warnings.Add("更新身份已识别，但版本信息不足，无法判断导入版本是否更高；请核对来源。");
        else if(Version.TryParse(old.Version.TrimStart('v','V'),out var oldVersion)&&Version.TryParse(plan.Mod.Version.TrimStart('v','V'),out var newVersion)&&newVersion<oldVersion)plan.Warnings.Add("导入版本低于已安装版本，本次将降级；确认版本无误后再继续。");
    }
}
