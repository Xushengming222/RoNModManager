using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RoNModManager;

public partial class Manager
{
    public string Root { get; }
    public string AppDir { get; }
    public string DataDir => Path.Combine(Root,"RoNModManagerData");
    public string DbFile => Path.Combine(DataDir,"state.json");
    public string JournalFile => Path.Combine(DataDir,"pending.json");
    public State Store => Data.Load(DbFile,new State());
    public PakTool Pak { get; }
    public Action<string>? Log { get; set; }
    public int FailAfterChangesForTest { get; set; } = -1;
    public Manager(string root,string appDir)
    {
        Root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);AppDir=appDir;Pak=new PakTool(appDir);
        if(!Directory.Exists(Path.Combine(Root,"ReadyOrNot","Content","Paks")) || !File.Exists(Path.Combine(Root,"ReadyOrNot","Binaries","Win64","ReadyOrNotSteam-Win64-Shipping.exe"))) throw new IOException("这不是有效的 Ready or Not 游戏根目录。请选择包含 ReadyOrNot 文件夹的那一级。");
    }
    public string GamePath(string relative) => Data.SafePath(Root,relative);
    public static bool Same(string a,string b) => a.Replace('\\','/').Equals(b.Replace('\\','/'),StringComparison.OrdinalIgnoreCase);
    public static bool Official(string relative) => Regex.IsMatch(Path.GetFileName(relative),@"^pakchunk\d+-Windows\.(pak|sig)$",RegexOptions.IgnoreCase);
    public GameInfo Game()
    {
        var result=new GameInfo { Root=Root,HasUE4SS=File.Exists(GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll")) && File.Exists(GamePath(Catalog.WinRoot+"dwmapi.dll")),FlatUE4SS=File.Exists(GamePath(Catalog.WinRoot+"UE4SS.dll")) };
        var manifest=Path.GetFullPath(Path.Combine(Root,"..","..","appmanifest_1144200.acf"));
        if(File.Exists(manifest)) result.Build=Regex.Match(File.ReadAllText(manifest),"\"buildid\"\\s*\"([^\"]+)\"").Groups[1].Value;
        if(string.IsNullOrEmpty(result.Build)) result.Build="未知";
        result.ExeVersion=FileVersionInfo.GetVersionInfo(GamePath(Catalog.WinRoot+"ReadyOrNotSteam-Win64-Shipping.exe")).ProductVersion ?? "未提供";
        return result;
    }
    public static List<string> DiscoverGames()
    {
        var candidates=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var location in new[]{(Registry.CurrentUser,@"Software\Valve\Steam"),(Registry.LocalMachine,@"SOFTWARE\WOW6432Node\Valve\Steam")})
        {
            try
            {
                using var key=location.Item1.OpenSubKey(location.Item2);
                foreach(var field in new[]{"SteamPath","InstallPath"}) if(key?.GetValue(field) is string r) roots.Add(r);
            }
            catch(System.Security.SecurityException) { /* restricted accounts can still select a folder */ }
            catch(UnauthorizedAccessException) { }
        }
        foreach(var steam in roots)
        {
            var libraries=new List<string>{steam};var vdf=Path.Combine(steam,"steamapps","libraryfolders.vdf");
            if(File.Exists(vdf)) libraries.AddRange(Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s*\"([^\"]+)\"").Select(m=>m.Groups[1].Value.Replace(@"\\",@"\")));
            foreach(var lib in libraries)
            {
                var acf=Path.Combine(lib,"steamapps","appmanifest_1144200.acf");
                var name=File.Exists(acf)?Regex.Match(File.ReadAllText(acf),"\"installdir\"\\s*\"([^\"]+)\"").Groups[1].Value:"Ready Or Not";
                if(!string.IsNullOrEmpty(name)) candidates.Add(Path.Combine(lib,"steamapps","common",name));
            }
        }
        return candidates.Where(x=>File.Exists(Path.Combine(x,"ReadyOrNot","Binaries","Win64","ReadyOrNotSteam-Win64-Shipping.exe"))).ToList();
    }
    public ScanResult Scan()
    {
        var result=new ScanResult {Game=Game()};var state=Store;
        if(File.Exists(JournalFile)) result.Notices.Add("检测到未完成操作。请先点击“恢复中断操作”，再安装或卸载。");
        if(result.Game.FlatUE4SS) result.Notices.Add("检测到旧版 Win64 平铺 UE4SS；自动安装暂停，需先统一目录结构。");
        var claimed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var m in state.Mods)
        {
            var view=new ModView {Record=m,Managed=true,Status=m.Active?"已管理":"已卸载 · 可恢复"};
            if(m.Active)
            {
                foreach(var f in m.Files) { claimed.Add(f.Path.Replace('\\','/')); if(RuntimeFiles.IsVolatile(f.Path))continue;if(!File.Exists(GamePath(f.Path))) view.Warnings.Add("文件缺失："+f.Path);else if(Data.Hash(GamePath(f.Path))!=f.After) view.Warnings.Add("文件已被外部修改："+f.Path); }
                if(view.Warnings.Count>0) view.Status="文件已变动";
            }
            result.Mods.Add(view);
        }
        var loose=new Dictionary<string,ModRecord>(StringComparer.OrdinalIgnoreCase);
        void AddLoose(string relative)
        {
            relative=relative.Replace('\\','/');if(claimed.Contains(relative)) return;
            var p=GamePath(relative);var temp=MakeRecord([relative]);
            if(!loose.TryGetValue(temp.Id,out var m)) { m=temp;loose[m.Id]=m; }
            m.Files.Add(new FileRecord {Path=relative,After=Data.Hash(p)});
            foreach(var script in temp.Scripts) if(!m.Scripts.Contains(script,StringComparer.OrdinalIgnoreCase))m.Scripts.Add(script);
        }
        foreach(var p in Data.Files(GamePath("ReadyOrNot/Content/Paks"))) if(p.EndsWith(".pak",StringComparison.OrdinalIgnoreCase) && !Official(p)) AddLoose(Path.GetRelativePath(Root,p));
        var modsDir=GamePath(Catalog.ModsRoot);
        if(Directory.Exists(modsDir)) foreach(var dir in Directory.GetDirectories(modsDir))
        {
            if(Catalog.Builtins.Contains(Path.GetFileName(dir))) continue;
            var all=Data.Files(dir).ToList();if(!all.Any(x=>Same(Path.GetRelativePath(dir,x),"Scripts/main.lua"))) continue;
            var scriptName=Path.GetFileName(dir);
            var managedOwner=result.Mods.FirstOrDefault(x=>x.Record.Active && x.Record.Scripts.Contains(scriptName,StringComparer.OrdinalIgnoreCase));
            if(managedOwner!=null)
            {
                var extra=all.Count(f=>!claimed.Contains(Path.GetRelativePath(Root,f).Replace('\\','/'))&&!RuntimeFiles.IsVolatile(Path.GetRelativePath(Root,f)));
                if(extra>0)managedOwner.Warnings.Add("模组生成了 "+extra+" 个额外文件；卸载时一并按备份规则处理。");
                continue;
            }
            foreach(var file in all) AddLoose(Path.GetRelativePath(Root,file));
        }
        foreach(var m in loose.Values)
        {
            // Avoid merging an unmanaged extra file into an active managed mod silently.
            if(result.Mods.Any(x=>x.Record.Id==m.Id)) {m.Id="loose-"+m.Id;m.Name+="（额外文件）";}
            ApplySeedVersion(m,m.Files.ToDictionary(f=>f.Path,f=>f.After,StringComparer.OrdinalIgnoreCase));
            result.Mods.Add(new ModView {Record=m,Managed=false,Status="原有模组 · 可卸载"});
        }
        foreach(var view in result.Mods)
        {
            var m=view.Record;
            if(m.Active)
            {
                foreach(var f in m.Files.Where(f=>f.Path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase) && File.Exists(GamePath(f.Path))))
                {
                    try {view.VirtualFiles.AddRange(Pak.List(GamePath(f.Path))); ReadBuildMetadata(m,GamePath(f.Path));}
                    catch(Exception e){view.Warnings.Add("PAK 检查不完整："+e.Message);}
                }
                if(m.Scripts.Count>0 && !result.Game.HasUE4SS) view.Warnings.Add("UE4SS 加载器缺失。");
            }
            var check=Compatibility(m,result.Game);view.Compatibility=check.Status;view.Evidence=check.Evidence;
            if(view.Warnings.Count>0) view.Evidence+="\n"+string.Join("\n",view.Warnings);
        }
        var owners=new Dictionary<string,List<ModView>>(StringComparer.OrdinalIgnoreCase);
        foreach(var view in result.Mods.Where(x=>x.Record.Active)) foreach(var v in view.VirtualFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {if(!owners.TryGetValue(v,out var list))owners[v]=list=[];list.Add(view);}
        foreach(var group in owners.Where(x=>x.Value.Count>1).GroupBy(x=>string.Join(" / ",x.Value.Select(y=>y.Record.Name).Order())))
        {
            var first=group.First();var hasPatch=first.Value.Any(x=>x.Record.Id=="compat");
            result.Conflicts.Add((hasPatch?"[含合并补丁] ":"[同路径覆盖] ")+group.Key+"\n"+group.Count()+" 个资源；示例：\n"+string.Join("\n",group.Take(6).Select(x=>"  "+x.Key)));
        }
        var patch=result.Mods.FirstOrDefault(x=>x.Record.Active && x.Record.Id=="compat");
        if(patch!=null)
        {
            if(patch.Record.Dependencies.Count==0)
            {
                var seed=ReadSeeds().FirstOrDefault(x=>x.Id=="compat");
                if(seed!=null && seed.Files.All(f=>File.Exists(GamePath(f.Path)) && Data.Hash(GamePath(f.Path))==f.After)) patch.Record.Dependencies=seed.Dependencies;
            }
            var stale=patch.Record.Dependencies.Count==0 || patch.Record.Dependencies.Any(d=>!File.Exists(GamePath(d.Key)) || Data.Hash(GamePath(d.Key))!=d.Value);
            if(stale) {patch.Warnings.Add("兼容补丁源文件发生变化或无构建记录，需要重建。");patch.Evidence+="\n兼容补丁需重建。";result.Notices.Add("兼容补丁需要重建：源模组已变化或缺少构建记录。");}
            else result.Notices.Add("本地兼容补丁的源文件指纹一致；此检查不代表游戏内实测。");
        }
        result.Notices.Add("适配检查依据本地 Build 声明与实测记录；没有声明时显示“信息不足”，不会猜测兼容。");
        return result;
    }
    List<ModRecord> ReadSeeds() => Data.Load(Path.Combine(AppDir,"catalog","installed-snapshot.json"),new List<ModRecord>());
    void ApplySeedVersion(ModRecord target,Dictionary<string,string> hashes)
    {
        var seed=ReadSeeds().FirstOrDefault(m=>m.Id==target.Id && m.Files.Where(f=>f.Path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith("Scripts/main.lua",StringComparison.OrdinalIgnoreCase)).All(f=>hashes.TryGetValue(f.Path.Replace('\\','/'),out var hash) && hash==f.After));
        if(seed==null)return;
        target.Version=seed.Version;target.Source=string.IsNullOrEmpty(target.Source)?seed.Source:target.Source;target.MetadataNote="模组版本由已知下载包内容指纹识别；没有游戏实测结论。";
    }
    void ReadBuildMetadata(ModRecord m,string pak)
    {
        foreach(var entry in Pak.List(pak).Where(x=>x.EndsWith("-build.json",StringComparison.OrdinalIgnoreCase) || x.EndsWith("/ronmod.json",StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            var text=Pak.Read(pak,entry);if(text.Length>65536)continue;
            var declaration=JsonSerializer.Deserialize<BuildDeclaration>(text,Data.Json);
            if(declaration!=null)ApplyDeclaration(m,declaration,"PAK 内 "+entry);
        }
    }
    static void ApplyDeclaration(ModRecord m,BuildDeclaration d,string source)
    {
        if(!string.IsNullOrWhiteSpace(d.Version))m.Version=d.Version;
        if(!string.IsNullOrWhiteSpace(d.GameVersion))m.DeclaredVersion=d.GameVersion;
        if(d.SteamBuild.ValueKind is JsonValueKind.Number or JsonValueKind.String)
        {var b=d.SteamBuild.ToString();if(Regex.IsMatch(b,@"^\d+$") && !m.DeclaredBuilds.Contains(b))m.DeclaredBuilds.Add(b);}
        foreach(var b in d.GameBuilds.Where(x=>Regex.IsMatch(x,@"^\d+$")))if(!m.DeclaredBuilds.Contains(b))m.DeclaredBuilds.Add(b);
        m.MetadataNote=source+"（作者声明，未代替实际运行测试）";
    }
    public string Fingerprint(ModRecord m)
    {
        var paths=m.Files.Where(f=>!RuntimeFiles.IsVolatile(f.Path)).Select(f=>f.Path).Concat(m.Dependencies.Keys);
        if(m.Scripts.Count>0)paths=paths.Concat(new[]{Catalog.WinRoot+"ue4ss/UE4SS.dll",Catalog.WinRoot+"dwmapi.dll"});
        return Data.Id(string.Join("|",paths.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).Select(x=>x+":"+(File.Exists(GamePath(x))?Data.Hash(GamePath(x)):"missing"))));
    }
    public (string Status,string Evidence) Compatibility(ModRecord m,GameInfo game)
    {
        if(!m.Active) return ("已卸载", "保留恢复副本，恢复前会重新检查当前文件。");
        if(game.Build!="未知" && m.TestedBuild==game.Build && !string.IsNullOrEmpty(m.TestedFingerprint) && m.TestedFingerprint==Fingerprint(m)) return ("当前 Build 已实测", "你已标记此文件组合在 Build "+game.Build+" 实测适配。");
        if(m.DeclaredBuilds.Count>0)
        {
            if(game.Build=="未知")return ("信息不足", "模组声明支持 Build "+string.Join(", ",m.DeclaredBuilds)+"；未读到游戏 Build。");
            return m.DeclaredBuilds.Contains(game.Build)?("Build 声明匹配",m.MetadataNote+"\n支持 Build "+string.Join(", ",m.DeclaredBuilds)+"；当前 "+game.Build+"。"):("已知不匹配（声明）",m.MetadataNote+"\n支持 Build "+string.Join(", ",m.DeclaredBuilds)+"；当前 "+game.Build+"。声明以外不保证适配。");
        }
        var evidence=string.IsNullOrEmpty(m.DeclaredVersion)?"没有可核对的游戏 Build 声明。":"模组声明游戏版本 "+m.DeclaredVersion+"，但没有 Steam Build，无法精确判断。";
        if(!string.IsNullOrEmpty(m.TestedBuild))evidence+="\n曾实测 Build "+m.TestedBuild+"，当前 Build 或模组文件已变化，需要复测。";
        if(!string.IsNullOrEmpty(m.MetadataNote))evidence+="\n"+m.MetadataNote;
        return ("信息不足",evidence);
    }
}
