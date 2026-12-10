using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace RoNModManager;

public static class Processes
{
    public static string Run(string exe, IEnumerable<string> args, int seconds = 90)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8 };
        foreach(var arg in args) start.ArgumentList.Add(arg);
        using var proc = Process.Start(start) ?? throw new IOException("无法启动工具："+exe);
        var stdout = proc.StandardOutput.ReadToEndAsync(); var stderr = proc.StandardError.ReadToEndAsync();
        if(!proc.WaitForExit(seconds*1000)) { proc.Kill(true); throw new IOException("处理超时，已停止："+Path.GetFileName(exe)); }
        Task.WaitAll(stdout,stderr);
        if(proc.ExitCode!=0) throw new IOException(Path.GetFileName(exe)+"："+stderr.Result.Trim()+"\n"+stdout.Result.Trim());
        return stdout.Result;
    }
}
public class PakTool
{
    readonly string exe;
    readonly Dictionary<string,(long Length,long Stamp,List<string> Paths)> cache = new(StringComparer.OrdinalIgnoreCase);
    public PakTool(string dir) { exe=Path.Combine(dir,"tools","repak.exe"); }
    public bool Available => File.Exists(exe);
    public List<string> List(string p)
    {
        if(!Available) throw new IOException("tools\\repak.exe 缺失，不能检查 PAK 内部冲突。");
        var info=new FileInfo(p);
        if(cache.TryGetValue(p,out var hit) && hit.Length==info.Length && hit.Stamp==info.LastWriteTimeUtc.Ticks) return hit.Paths;
        var result=Processes.Run(exe,["list",p]).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Replace('\\','/').TrimStart('/')).ToList();
        cache[p]=(info.Length,info.LastWriteTimeUtc.Ticks,result); return result;
    }
    void DecoderRequired()
    {
        if(!File.Exists(Path.Combine(Path.GetDirectoryName(exe)!,"oo2core_9_win64.dll")))throw new IOException("PAK 解码组件 tools/oo2core_9_win64.dll 缺失；请配置有权使用的组件，见 README.md。本工具不会自动下载。");
    }
    public string Read(string p,string entry) {DecoderRequired();return Processes.Run(exe,["get",p,entry]);}
    public void Unpack(string p,string output)
    {
        DecoderRequired();
        foreach(var entry in List(p)) Data.SafePath(output,entry);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Processes.Run(exe,["unpack","-o",Path.GetFullPath(output),p]);
    }
    public void Pack(string input,string output) => Processes.Run(exe,["pack","--version","V11",Path.GetFullPath(input),Path.GetFullPath(output)]);
}
public static class Archives
{
    public static void Cleanup(string dir,string tempRoot)
    {
        var full=Path.GetFullPath(dir);var parent=Path.GetFullPath(tempRoot).TrimEnd(Path.DirectorySeparatorChar);
        if(!full.StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Path.GetDirectoryName(full)!=parent||!Regex.IsMatch(Path.GetFileName(full),@"^[a-f0-9]{32}$"))throw new IOException("临时目录校验失败，未清理。");
        if(!Directory.Exists(full))return;
        var files=Data.Files(full).ToArray();foreach(var file in files){Data.SafePath(full,Path.GetRelativePath(full,file));File.Delete(file);}
        foreach(var sub in Directory.GetDirectories(full,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))Directory.Delete(sub);
        Directory.Delete(full);
    }
    public static string Extract(string archive,string tempRoot)
    {
        var dir=Path.Combine(tempRoot,Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
        var ext=Path.GetExtension(archive).ToLowerInvariant();
        if(Directory.Exists(archive)||!new[]{".zip",".rar",".7z"}.Contains(ext)) { LooseInputs.Copy(archive,dir,tempRoot); return dir; }
        if(ext==".zip")
        {
            using var zip=ZipFile.OpenRead(archive);
            if(zip.Entries.Count>20000 || zip.Entries.Sum(x=>x.Length)>8L*1024*1024*1024) throw new IOException("包超过 20,000 文件或 8GB 解压限制。");
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in zip.Entries)
            {
                var dest=Data.SafePath(dir,entry.FullName);
                var type=(entry.ExternalAttributes>>16)&0xF000;
                if(type==0xA000) throw new IOException("不接受带符号链接的压缩包。");
                if(!seen.Add(dest)) throw new IOException("压缩包中路径重复："+entry.FullName);
                if(entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var output=new FileStream(dest,FileMode.CreateNew); using var input=entry.Open(); input.CopyTo(output);
            }
        }
        else if(ext==".rar" || ext==".7z")
        {
            var tar=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"tar.exe");
            if(!File.Exists(tar)) throw new IOException("Windows tar.exe 不可用，请先用 WinRAR 解压，再选择 PAK 或打包 ZIP。");
            var names=Processes.Run(tar,["-tf",archive]).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
            if(names.Length>20000) throw new IOException("压缩包文件过多。");
            foreach(var name in names) Data.SafePath(dir,name);
            var verbose=Processes.Run(tar,["-tvf",archive]);
            var lines=verbose.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length!=names.Length || lines.Any(x=>x.Length==0 || x[0]!='-' && x[0]!='d')) throw new IOException("压缩包含链接或特殊条目，拒绝解压。请改用普通 ZIP。");
            long expanded=0;
            foreach(var line in lines)
            {
                var size=Regex.Match(line,@"^\S+\s+\d+\s+\S+\s+\S+\s+(\d+)\s");
                if(!size.Success || !long.TryParse(size.Groups[1].Value,out var length))throw new IOException("无法核对 RAR/7Z 解压大小，请转为普通 ZIP。");
                expanded=checked(expanded+length);if(expanded>8L*1024*1024*1024)throw new IOException("压缩包超过8GB解压限制。");
            }
            // bsdtar rejects traversal; preflight also rejects all links and all parent components.
            Processes.Run(tar,["-xf",archive,"-C",dir],180);
            var extracted=Data.Files(dir).ToArray();
            if(extracted.Sum(x=>new FileInfo(x).Length)>8L*1024*1024*1024) throw new IOException("解压文件超过 8GB 限制。");
            var allowed=new HashSet<string>(names.Where(x=>!x.EndsWith('/')).Select(x=>Path.GetFullPath(Data.SafePath(dir,x))),StringComparer.OrdinalIgnoreCase);
            if(extracted.Any(x=>!allowed.Contains(Path.GetFullPath(x)))) throw new IOException("解压结果与预览清单不一致。");
        }
        else throw new IOException("支持 ZIP、RAR、7Z 和单个 PAK。");
        return dir;
        }
        catch {Cleanup(dir,tempRoot);throw;}
    }
}

public partial class Manager
{
    public PackagePlan Preview(string archive,string? updateTarget=null)
    {
        var scan=Scan();
        var temp=Archives.Extract(Path.GetFullPath(archive),Path.Combine(AppDir,"data","staging"));
        var plan=new PackagePlan { Temp=temp,Archive=archive,GameBuild=scan.Game.Build };
        try
        {
        var files=Data.Files(temp).ToList();
        var roots=files.Where(p=>Path.GetFileName(p).Equals("main.lua",StringComparison.OrdinalIgnoreCase) && string.Equals(Path.GetFileName(Path.GetDirectoryName(p)),"Scripts",StringComparison.OrdinalIgnoreCase))
            .Select(p=>Path.GetDirectoryName(Path.GetDirectoryName(p))!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach(var src in files)
        {
            var rel=Path.GetRelativePath(temp,src).Replace('\\','/');
            string? dest=null;
            var standard=rel.IndexOf("ReadyOrNot/",StringComparison.OrdinalIgnoreCase);
            if(standard>=0)
            {
                var candidate=rel[standard..];
                if(candidate.StartsWith(Catalog.PakRoot,StringComparison.OrdinalIgnoreCase) && candidate.EndsWith(".pak",StringComparison.OrdinalIgnoreCase)) dest=candidate;
                else if(candidate.StartsWith(Catalog.WinRoot+"ue4ss/",StringComparison.OrdinalIgnoreCase) || candidate.Equals(Catalog.WinRoot+"dwmapi.dll",StringComparison.OrdinalIgnoreCase)) dest=candidate;
            }
            if(dest==null && src.EndsWith(".pak",StringComparison.OrdinalIgnoreCase)) dest=Catalog.PakRoot+Path.GetFileName(src);
            if(dest==null)
            {
                var modRoot=roots.FirstOrDefault(r=>src.StartsWith(r+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
                if(modRoot!=null) dest=Catalog.ModsRoot+Path.GetFileName(modRoot)+"/"+Path.GetRelativePath(modRoot,src).Replace('\\','/');
            }
            if(dest==null) continue;
            Data.SafePath(Root,dest);
            if(RuntimeFiles.IsVolatile(dest)){plan.Warnings.Add("包内运行日志及临时按键记录不随模组部署，由模组运行时自行生成；现有运行数据在卸载时仍按备份规则处理。");continue;}
            if(Official(dest)) { plan.Errors.Add("拒绝覆盖官方 PAK："+dest); continue; }
            if(dest.StartsWith(Catalog.ModsRoot,StringComparison.OrdinalIgnoreCase))
            {
                var tail=dest[Catalog.ModsRoot.Length..];
                var name=tail.Split('/')[0];
                if(tail.Equals("mods.txt",StringComparison.OrdinalIgnoreCase) || tail.Equals("mods.json",StringComparison.OrdinalIgnoreCase)) continue;
                if(Catalog.Builtins.Contains(name)) { AddPayload(plan.RuntimePayload,dest,src); continue; }
                AddPayload(plan.Payload,dest,src);
            }
            else if(dest.StartsWith(Catalog.WinRoot,StringComparison.OrdinalIgnoreCase)) AddPayload(plan.RuntimePayload,dest,src);
            else AddPayload(plan.Payload,dest,src);
        }
        if(plan.Payload.Count==0) plan.Errors.Add("没有识别到模组 PAK 或 Scripts/main.lua。请拖入完整模组文件夹；单独的 DLL、配置文件或无目录信息的 Lua 无法确定安装位置。本工具不执行安装器，加载器只能随模组首次安装。");
        if(File.Exists(archive)&&!new[]{".zip",".rar",".7z",".pak"}.Contains(Path.GetExtension(archive).ToLowerInvariant()))plan.Warnings.Add("本次只导入所选文件；脚本依赖的其他文件不会自动带入，建议拖入完整模组文件夹。");
        plan.Mod=MakeRecord(plan.Payload.Keys);
        plan.Mod.Source=Path.GetFileName(archive);
        plan.Mod.UpdateKey=SourceUpdateKey(plan.Mod.Source);
        var fileVersion=Regex.Match(Path.GetFileName(archive),@"\s\d{3,8}\s(?<v>[^ ]+)\s20\d{2}-\d{2}-\d{2}");
        if(!fileVersion.Success)fileVersion=Regex.Match(Path.GetFileNameWithoutExtension(archive),@"^.+?-\d{3,8}-(?<v>(?:[^-]+-)*[^-]+)-\d{9,13}$");
        if(fileVersion.Success) { plan.Mod.Version=fileVersion.Groups["v"].Value.Replace('-','.'); plan.Mod.MetadataNote="模组版本取自来源文件名（作者声明，未经实测）。"; }
        ApplySeedVersion(plan.Mod,plan.Payload.ToDictionary(x=>x.Key,x=>Data.Hash(x.Value),StringComparer.OrdinalIgnoreCase));
        foreach(var src in plan.Payload.Values.Where(p=>p.EndsWith(".pak",StringComparison.OrdinalIgnoreCase)))
            try { ReadBuildMetadata(plan.Mod,src); } catch(Exception e) { plan.Warnings.Add("无法读取 PAK 内元信息："+e.Message); }
        var explicitDeclaration=files.FirstOrDefault(x=>Path.GetFileName(x).Equals("ronmod.json",StringComparison.OrdinalIgnoreCase));
        if(explicitDeclaration!=null)
        {
            try { var declaration=Data.Load(explicitDeclaration,new BuildDeclaration());ApplyDeclaration(plan.Mod,declaration,"压缩包 ronmod.json 声明");if(!string.IsNullOrWhiteSpace(declaration.ModId))plan.Mod.UpdateKey="author:"+declaration.ModId.Trim(); }
            catch(Exception e) { plan.Warnings.Add("版本声明无效："+e.Message); }
        }
        PrepareUpdate(plan,scan,updateTarget);
        var compatibility=Compatibility(plan.Mod,scan.Game);
        plan.Compatibility=compatibility.Status;plan.Evidence=compatibility.Evidence;
        if(plan.Compatibility.StartsWith("已知不匹配")) plan.Warnings.Add("作者声明的游戏 Build 与当前 Build 不同。建议换对应版本。");
        if(scan.Game.FlatUE4SS) plan.Errors.Add("检测到旧版平铺 UE4SS。请先迁移到 Win64/ue4ss 布局，防止双重加载。");
        if(plan.Mod.Scripts.Count>0 && !scan.Game.HasUE4SS && !plan.RuntimePayload.ContainsKey(Catalog.WinRoot+"ue4ss/UE4SS.dll")) plan.Errors.Add("该脚本需要 UE4SS；游戏和压缩包都未找到完整加载器。");
        if(!scan.Game.HasUE4SS && plan.RuntimePayload.Count>0)
        {
            if(!plan.RuntimePayload.ContainsKey(Catalog.WinRoot+"ue4ss/UE4SS.dll") || !plan.RuntimePayload.ContainsKey(Catalog.WinRoot+"dwmapi.dll")) plan.Errors.Add("捆绑的 UE4SS 不完整，需要 dwmapi.dll 与 ue4ss/UE4SS.dll。");
            if(File.Exists(GamePath(Catalog.WinRoot+"dwmapi.dll"))) plan.Errors.Add("Win64/dwmapi.dll 已存在且没有完整 UE4SS，可能是其他加载器；请人工核对。");
        }
        else if(scan.Game.HasUE4SS && plan.RuntimePayload.Count>0) plan.Warnings.Add("已检测到 UE4SS：跳过包内共享加载器、设置和示例模组，保留现有版本；仅安装该包的独立模组。");
        foreach(var dest in plan.Payload.Keys)
        {
            var owner=Store.Mods.FirstOrDefault(m=>m.Active && m.Id!=plan.Mod.Id && m.Files.Any(f=>Same(f.Path,dest)));
            if(owner!=null) plan.Errors.Add("目标文件由另一模组管理，不能覆盖："+owner.Name+" → "+dest);
            if(File.Exists(GamePath(dest))) plan.Warnings.Add("将备份并替换已有文件："+dest);
        }
        var incoming=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var incomingOwners=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var internalConflicts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var src in plan.Payload.Values.Where(p=>p.EndsWith(".pak",StringComparison.OrdinalIgnoreCase)))
            try
            {
                foreach(var p in Pak.List(src))
                {
                    incoming.Add(p);
                    if(incomingOwners.TryGetValue(p,out var other)&&other!=src)internalConflicts.Add(Path.GetFileName(other)+" / "+Path.GetFileName(src));
                    else incomingOwners[p]=src;
                }
            }
            catch(Exception e) { plan.Errors.Add("无法验证 PAK 文件，已阻止安装："+e.Message); }
        if(internalConflicts.Count>0)plan.Errors.Add("压缩包内多个 PAK 存在同路径资源，可能是互斥变体。请只选择需要的单个 PAK，或将所需组件重新打成 ZIP："+string.Join("；",internalConflicts));
        foreach(var mod in scan.Mods.Where(m=>m.Record.Active && m.Record.Id!=plan.Mod.Id))
        {
            var overlaps=mod.VirtualFiles.Where(incoming.Contains).ToList();
            if(overlaps.Count>0) plan.Conflicts.Add(mod.Record.Name+"："+overlaps.Count+" 个同路径资源\n  "+string.Join("\n  ",overlaps.Take(8)));
        }
        if(plan.Payload.Keys.Any(p=>Catalog.BasePaks.Contains(Path.GetFileName(p),StringComparer.OrdinalIgnoreCase)) && File.Exists(GamePath(Catalog.PakRoot+Catalog.PatchName)))
            plan.Warnings.Add("这次变更涉及兼容补丁的源模组。安装后请点击“重建兼容补丁”，旧补丁可能覆盖新设置。");
        if(files.Any(x=>Path.GetExtension(x).Equals(".ps1",StringComparison.OrdinalIgnoreCase) || Path.GetExtension(x).Equals(".cmd",StringComparison.OrdinalIgnoreCase))) plan.Warnings.Add("包内含安装脚本，本工具不会执行；只识别并部署 PAK / UE4SS 标准布局，作者的自定义安装步骤可能仍需人工处理。");
        plan.PayloadHashes=plan.Payload.Concat(plan.RuntimePayload).ToDictionary(e=>e.Key,e=>Data.Hash(e.Value),StringComparer.OrdinalIgnoreCase);
        plan.Warnings=plan.Warnings.Distinct().ToList(); return plan;
        }
        catch {Archives.Cleanup(temp,Path.Combine(AppDir,"data","staging"));throw;}
    }
    static void AddPayload(Dictionary<string,string> map,string destination,string source)
    {
        if(map.TryGetValue(destination,out var previous) && Data.Hash(previous)!=Data.Hash(source)) throw new IOException("包内多个文件映射到同一目标："+destination);
        map[destination]=source;
    }
    public ModRecord MakeRecord(IEnumerable<string> paths)
    {
        var all=paths.Select(x=>x.Replace('\\','/')).ToList();
        var scripts=all.Where(x=>x.StartsWith(Catalog.ModsRoot,StringComparison.OrdinalIgnoreCase))
            .Select(x=>x[Catalog.ModsRoot.Length..].Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Where(x=>!Catalog.Builtins.Contains(x)).ToList();
        var primary=all.FirstOrDefault(p=>p.EndsWith(".pak",StringComparison.OrdinalIgnoreCase));
        var key=primary==null?scripts.FirstOrDefault()??Guid.NewGuid().ToString("N"):Path.GetFileName(primary);
        var identity=Catalog.Identify(key);
        return new ModRecord {Id=identity.Key,Name=identity.Name,Version="未知",Scripts=scripts};
    }
}
