using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RoNModManager;

public partial class Manager
{
    FileStream Lock()
    {
        if(Process.GetProcesses().Any(p=>{using(p)return p.ProcessName.Equals("ReadyOrNot",StringComparison.OrdinalIgnoreCase)||p.ProcessName.StartsWith("ReadyOrNotSteam",StringComparison.OrdinalIgnoreCase);})) throw new IOException("请先完全退出游戏，再操作模组。");
        Data.SafePath(Root,"RoNModManagerData/operation.lock");Directory.CreateDirectory(DataDir);
        try{return new FileStream(Path.Combine(DataDir,"operation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new IOException("另一个管理器正在操作此游戏，请稍后重试。");}
    }
    string Blob(string hash)
    {
        if(!Regex.IsMatch(hash,@"^[A-Fa-f0-9]{64}$"))throw new IOException("备份指纹格式损坏。");
        return Data.SafePath(DataDir,"blobs/"+hash);
    }
    string Put(string source)
    {
        var hash=Data.Hash(source);var dest=Blob(hash);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if(!File.Exists(dest))File.Copy(source,dest);else if(Data.Hash(dest)!=hash)throw new IOException("备份损坏："+hash);
        return hash;
    }
    string PutBytes(byte[] bytes)
    {
        var hash=Data.HashBytes(bytes);var dest=Blob(hash);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if(!File.Exists(dest))File.WriteAllBytes(dest,bytes);else if(Data.Hash(dest)!=hash)throw new IOException("备份损坏："+hash);
        return hash;
    }
    string? Current(string rel) => File.Exists(GamePath(rel))?Data.Hash(GamePath(rel)):null;
    State Clone(State s)=>JsonSerializer.Deserialize<State>(JsonSerializer.Serialize(s,Data.Json),Data.Json)!;
    void ValidateOwned(string path)
    {
        var normalized=path.Replace('\\','/');
        if(Official(path) || !(normalized.StartsWith(Catalog.PakRoot,StringComparison.OrdinalIgnoreCase) || normalized.StartsWith(Catalog.WinRoot+"ue4ss/",StringComparison.OrdinalIgnoreCase) || normalized.Equals(Catalog.WinRoot+"dwmapi.dll",StringComparison.OrdinalIgnoreCase))) throw new IOException("拒绝操作非模组文件："+path);
        Data.SafePath(Root,path);
    }
    void WriteFromBlob(string relative,string? hash)
    {
        ValidateOwned(relative);var dest=GamePath(relative);
        if(hash==null){if(File.Exists(dest))File.Delete(dest);return;}
        var source=Blob(hash);if(!File.Exists(source)||Data.Hash(source)!=hash)throw new IOException("恢复副本缺失或损坏："+relative);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var temp=dest+"."+Guid.NewGuid().ToString("N")+".modmanager-tmp";
        File.Copy(source,temp);File.Move(temp,dest,true);
        if(Data.Hash(dest)!=hash)throw new IOException("写入校验失败："+relative);
    }
    void Commit(State before,State after,List<Change> changes,string name)
    {
        if(File.Exists(JournalFile))throw new IOException("有未完成操作，请先恢复。");
        foreach(var c in changes)
        {ValidateOwned(c.Path);if(Current(c.Path)!=c.Before)throw new IOException("操作期间文件被修改，已取消："+c.Path);}
        var journal=new Journal {Old=before,Next=after,Changes=changes,Operation=name};Data.Save(JournalFile,journal);
        try
        {
            var count=0;
            foreach(var c in changes)
            {
                if(Current(c.Path)!=c.Before)throw new IOException("文件在写入前发生变化："+c.Path);
                WriteFromBlob(c.Path,c.After);Log?.Invoke(name+"："+c.Path);
                if(++count==FailAfterChangesForTest)throw new IOException("模拟写入中断");
            }
            Data.Save(DbFile,after);File.Delete(JournalFile);
        }
        catch(Exception original)
        {
            try {Rollback(journal);}
            catch(Exception rollback){throw new IOException("操作失败，恢复未完成。请保留 RoNModManagerData，并点击恢复中断操作。\n"+original.Message+"\n"+rollback.Message);}
            throw new IOException("操作失败，已恢复操作前状态："+original.Message);
        }
    }
    void Rollback(Journal j)
    {
        foreach(var c in j.Changes)
        {var now=Current(c.Path);if(now!=c.After && now!=c.Before)throw new IOException("文件被外部修改，不能自动恢复："+c.Path);}
        foreach(var c in j.Changes.AsEnumerable().Reverse()) if(Current(c.Path)!=c.Before)WriteFromBlob(c.Path,c.Before);
        Data.Save(DbFile,j.Old);File.Delete(JournalFile);
    }
    public void Recover()
    {
        using var l=Lock();if(!File.Exists(JournalFile))throw new IOException("没有未完成的操作。");
        Rollback(Data.Load(JournalFile,new Journal()));
    }
    void EnsureNoPending(){if(File.Exists(JournalFile))throw new IOException("有未完成操作，请先恢复。");}
    void AddChange(List<Change> changes,string rel,string? target)
    {
        if(changes.Any(c=>Same(c.Path,rel)))throw new IOException("操作包含重复目标："+rel);
        var current=Current(rel);if(current!=null)Put(GamePath(rel));
        if(current!=target)changes.Add(new Change {Path=rel,Before=current,After=target});
    }
    void EnableScripts(List<Change> changes,IEnumerable<string> enabled,IEnumerable<string> removed)
    {
        var add=enabled.ToHashSet(StringComparer.OrdinalIgnoreCase);var remove=removed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var name in add) {Data.SafePath(Root,Catalog.ModsRoot+name+"/enabled.txt");remove.Add(name);}
        var textRel=Catalog.ModsRoot+"mods.txt";var text=File.Exists(GamePath(textRel))?File.ReadAllText(GamePath(textRel)):"";
        var lines=text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).Where(line=>{var m=Regex.Match(line,@"^\s*([^;:]+?)\s*:\s*[01]");return !m.Success||!remove.Contains(m.Groups[1].Value.Trim());}).ToList();
        // Keep Keybinds last, as required by the bundled runtime.
        var keybinds=lines.Where(x=>Regex.IsMatch(x,@"^\s*Keybinds\s*:",RegexOptions.IgnoreCase)).ToList();lines.RemoveAll(keybinds.Contains);
        lines.AddRange(add.Select(x=>x+" : 1"));lines.AddRange(keybinds);
        AddChange(changes,textRel,PutBytes(Encoding.UTF8.GetBytes(string.Join("\r\n",lines)+"\r\n")));
        var jsonRel=Catalog.ModsRoot+"mods.json";
        var entries=File.Exists(GamePath(jsonRel))?JsonSerializer.Deserialize<List<JsonElement>>(File.ReadAllText(GamePath(jsonRel)),Data.Json)??throw new IOException("mods.json 为空") : [];
        var objects=entries.Where(x=>!x.TryGetProperty("mod_name",out var n)||!remove.Contains(n.GetString()??"")).Select(x=>JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(x.GetRawText())!).ToList();
        foreach(var n in add)objects.Add(JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(JsonSerializer.Serialize(new{mod_name=n,mod_enabled=true}))!);
        AddChange(changes,jsonRel,PutBytes(JsonSerializer.SerializeToUtf8Bytes(objects,Data.Json)));
    }
    public void Install(PackagePlan plan)
    {
        using var l=Lock();EnsureNoPending();if(plan.Errors.Count>0)throw new IOException(string.Join("\n",plan.Errors));
        var before=Store;var next=Clone(before);var changes=new List<Change>();
        var currentGame=Game();if(currentGame.FlatUE4SS)throw new IOException("检测到旧版 UE4SS，已停止。");
        if(plan.Mod.Dependencies.Any(d=>Current(d.Key)!=d.Value))throw new IOException("兼容补丁的源模组在预览后已变化，请重新构建补丁。");
        if(plan.GameBuild!=currentGame.Build)throw new IOException("游戏版本在预览后发生变化，请重新预览。");
        foreach(var e in plan.Payload.Concat(plan.RuntimePayload))if(!plan.PayloadHashes.TryGetValue(e.Key,out var hash)||!File.Exists(e.Value)||Data.Hash(e.Value)!=hash)throw new IOException("预览后暂存文件发生变化，请重新选择压缩包："+e.Key);
        var record=JsonSerializer.Deserialize<ModRecord>(JsonSerializer.Serialize(plan.Mod,Data.Json),Data.Json)!;
        var previous=next.Mods.FirstOrDefault(m=>m.Id==record.Id);
        if(plan.UpdateTargetId.Length>0)
        {
            var live=Scan().Mods.SingleOrDefault(x=>x.Record.Id==plan.UpdateTargetId)?.Record;
            if(live==null||live.Id!=record.Id||UpdateStamp(live)!=plan.UpdateSnapshot)throw new IOException("旧版模组状态在预览后发生变化，请重新预览更新。");
            previous??=JsonSerializer.Deserialize<ModRecord>(JsonSerializer.Serialize(live,Data.Json),Data.Json)!;
        }
        else if(previous!=null&&plan.Archive!="本地兼容补丁")throw new IOException("预览后出现了同一模组，请重新预览更新。");
        if(previous?.Active==true)SnapshotRuntimeFiles(previous);
        var input=new Dictionary<string,string>(plan.Payload,StringComparer.OrdinalIgnoreCase);
        foreach(var name in record.Scripts)
        {
            var enabled=Catalog.ModsRoot+name+"/enabled.txt";
            if(!input.ContainsKey(enabled)) {var tmp=Path.Combine(plan.Temp,"enable-"+Data.Id(name)+".txt");File.WriteAllText(tmp,"");input[enabled]=tmp;}
        }
        // Split downloads (for example Steel script + optional health PAK) are parts of
        // one mod. Updating one part must retain the other installed part.
        string Component(string rel)
        {
            var normalized=rel.Replace('\\','/');
            return normalized.StartsWith(Catalog.ModsRoot,StringComparison.OrdinalIgnoreCase)?Catalog.ModsRoot+normalized[Catalog.ModsRoot.Length..].Split('/')[0]:normalized;
        }
        var touched=input.Keys.Select(Component).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(plan.UpdateTargetId.Length>0&&previous?.Active==true)
            foreach(var file in previous.Files.Where(f=>ReplacesComponent(plan,f.Path)))touched.Add(Component(file.Path));
        if(previous?.Active==true)
        {
            record.Files.AddRange(previous.Files.Where(f=>!touched.Contains(Component(f.Path))));
            record.Scripts=record.Scripts.Concat(previous.Scripts.Where(s=>!touched.Contains(Catalog.ModsRoot+s))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach(var entry in input)
        {
            ValidateOwned(entry.Key);
            var other=next.Mods.FirstOrDefault(m=>m.Active&&m.Id!=record.Id&&m.Files.Any(f=>Same(f.Path,entry.Key)));
            if(other!=null)throw new IOException("另一模组拥有目标文件："+other.Name+" / "+entry.Key);
            var prevFile=previous?.Files.FirstOrDefault(f=>Same(f.Path,entry.Key));
            if(previous?.Active==true && prevFile!=null && Current(entry.Key)!=prevFile.After)throw new IOException("已有模组文件被修改，请先备份处理："+entry.Key);
            // Existing same-name mod files are adopted, not restored as another active
            // copy on uninstall. The transaction still snapshots them for rollback.
            var baseHash=previous?.Active==true && prevFile!=null?prevFile.Before:null;
            var afterHash=Put(entry.Value);
            record.Files.Add(new FileRecord {Path=entry.Key,Before=baseHash,After=afterHash});
            AddChange(changes,entry.Key,afterHash);
        }
        if(previous?.Active==true)foreach(var f in previous.Files.Where(f=>touched.Contains(Component(f.Path))&&!input.Keys.Any(k=>Same(k,f.Path))))
        {
            if(RuntimeFiles.IsVolatile(f.Path)&&record.Scripts.Any(s=>f.Path.StartsWith(Catalog.ModsRoot+s+"/",StringComparison.OrdinalIgnoreCase))){record.Files.Add(f);continue;}
            if(Current(f.Path)!=f.After)throw new IOException("旧版文件被修改："+f.Path);AddChange(changes,f.Path,f.Before);
        }
        if(previous?.Active==true)foreach(var script in previous.Scripts.Where(s=>!record.Scripts.Contains(s,StringComparer.OrdinalIgnoreCase)))
        {
            foreach(var extra in Data.Files(GamePath(Catalog.ModsRoot+script)))
            {
                var rel=Path.GetRelativePath(Root,extra).Replace('\\','/');
                if(previous.Files.Any(f=>Same(f.Path,rel)))continue;
                AddChange(changes,rel,null);
            }
        }
        if(!currentGame.HasUE4SS && plan.RuntimePayload.Count>0)
        {
            var runtime=new ModRecord {Id="ue4ss-runtime",Name="UE4SS 共享加载器",Runtime=true,Version="包内版本",InstalledAt=DateTimeOffset.Now.ToString("O")};
            foreach(var e in plan.RuntimePayload)
            {
                if(File.Exists(GamePath(e.Key)))throw new IOException("共享加载器目标已存在，需要人工核对："+e.Key);
                var hash=Put(e.Value);runtime.Files.Add(new FileRecord {Path=e.Key,After=hash});AddChange(changes,e.Key,hash);
            }
            next.Mods.RemoveAll(m=>m.Id==runtime.Id);next.Mods.Add(runtime);
        }
        if(record.Scripts.Count>0||previous?.Scripts.Count>0)EnableScripts(changes,record.Scripts,previous?.Scripts??[]);
        record.Active=true;record.InstalledAt=DateTimeOffset.Now.ToString("O");record.TestedBuild="";record.TestedFingerprint="";
        next.Mods.RemoveAll(m=>m.Id==record.Id);next.Mods.Add(record);
        Commit(before,next,changes,"安装 "+record.Name);
    }
    public bool ShouldDiscard(ModRecord record)=>Compatibility(record,Game()).Status.StartsWith("已知不匹配",StringComparison.Ordinal);
    public void Uninstall(ModView view)=>UninstallBatch([view]);
    public BatchResult UninstallBatch(IEnumerable<ModView> views,string? expectedBuild=null)=>RemoveBatch(views,expectedBuild,false);
    public BatchResult DeletePermanentlyBatch(IEnumerable<ModView> views,string? expectedBuild=null)=>RemoveBatch(views,expectedBuild,true);
    BatchResult RemoveBatch(IEnumerable<ModView> views,string? expectedBuild,bool permanent)
    {
        using var l=Lock();EnsureNoPending();var before=Store;var next=Clone(before);
        var live=Scan();if(expectedBuild!=null&&live.Game.Build!=expectedBuild)throw new IOException("游戏 Build 在确认后发生变化，请重新扫描后确认卸载规则。");
        var ids=views.Select(x=>x.Record.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(ids.Count==0)throw new IOException("请先勾选要卸载的模组。");
        var chosen=ids.Select(id=>live.Mods.SingleOrDefault(x=>x.Record.Id==id&&(permanent||x.Record.Active))??throw new IOException("所选模组状态已变化，请重新扫描："+id)).ToList();
        var changes=new List<Change>();var scripts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var result=new BatchResult();
        foreach(var view in chosen)
        {
            var record=next.Mods.FirstOrDefault(m=>m.Id==view.Record.Id) ?? JsonSerializer.Deserialize<ModRecord>(JsonSerializer.Serialize(view.Record,Data.Json),Data.Json)!;
            if(permanent&&!record.Active)
            {
                // An inactive backup may share a filename with a newly installed mod.
                // Forget only its record and unreferenced blobs, never touch live files.
                next.Mods.RemoveAll(m=>m.Id==record.Id);next.Labels.Remove(record.Id);
                result.Deleted.Add(GetLabel(record).ChineseName);continue;
            }
            var dependants=live.Mods.Where(m=>m.Record.Active&&!ids.Contains(m.Record.Id)&&m.Record.Dependencies.Keys.Any(p=>record.Files.Any(f=>Same(f.Path,p)))).Select(m=>GetLabel(m.Record).ChineseName).Distinct().ToList();
            if(dependants.Count>0)throw new IOException("「"+GetLabel(record).ChineseName+"」仍被以下补丁依赖；请同时勾选这些补丁，或先卸载补丁：\n"+string.Join("\n",dependants));
            if(record.Runtime&&live.Mods.Any(m=>m.Record.Active&&!ids.Contains(m.Record.Id)&&m.Record.Scripts.Count>0))throw new IOException("还有未选中的脚本依赖 UE4SS，不能卸载共享加载器。");
            record.DeclaredBuilds=view.Record.DeclaredBuilds;record.MetadataNote=view.Record.MetadataNote;
            var discard=permanent||ShouldDiscard(record);
            SnapshotRuntimeFiles(record);
            foreach(var script in record.Scripts)
            {
                scripts.Add(script);
                foreach(var file in Data.Files(GamePath(Catalog.ModsRoot+script)))
                {
                    var rel=Path.GetRelativePath(Root,file).Replace('\\','/');
                    if(!record.Files.Any(f=>Same(f.Path,rel)))record.Files.Add(new FileRecord {Path=rel,After=Data.Hash(file)});
                }
            }
            foreach(var f in record.Files)
            {
                if(permanent&&Current(f.Path)==null)continue;
                if(Current(f.Path)!=f.After)throw new IOException("文件缺失或被修改，整批操作已停止："+f.Path);
                var owner=live.Mods.FirstOrDefault(m=>m.Record.Active&&!ids.Contains(m.Record.Id)&&m.Record.Files.Any(x=>Same(x.Path,f.Path)));
                if(owner!=null)throw new IOException("文件仍由未选中的模组使用："+GetLabel(owner.Record).ChineseName);
                Put(GamePath(f.Path));AddChange(changes,f.Path,permanent?null:f.Before);
            }
            next.Mods.RemoveAll(m=>m.Id==record.Id);
            if(permanent)next.Labels.Remove(record.Id);
            if(!discard){record.Active=false;next.Mods.Add(record);result.Kept.Add(GetLabel(record).ChineseName);}
            else result.Deleted.Add(GetLabel(record).ChineseName);
        }
        if(scripts.Count>0)EnableScripts(changes,[],scripts);
        Commit(before,next,changes,(permanent?"永久删除 ":"批量卸载 ")+chosen.Count+" 项");
        if(result.Deleted.Count>0)PurgeUnreferencedBlobs();
        return result;
    }
    public void Restore(ModRecord record)
    {
        using var l=Lock();EnsureNoPending();var before=Store;var next=Clone(before);var mod=next.Mods.FirstOrDefault(m=>m.Id==record.Id)??throw new IOException("没有恢复记录。");
        if(mod.Active)throw new IOException("此模组已经启用。");
        if(mod.Dependencies.Any(d=>Current(d.Key)!=d.Value))throw new IOException("补丁的源模组已缺失或变化，不能恢复旧补丁；请先安装源模组，再重新构建。");
        if(mod.Scripts.Count>0&&!Game().HasUE4SS)throw new IOException("需要先安装 UE4SS。");
        var changes=new List<Change>();
        foreach(var f in mod.Files)
        {
            if(Current(f.Path)!=f.Before)throw new IOException("卸载后该位置被其他文件占用，不能恢复："+f.Path);
            if(next.Mods.Any(m=>m.Active&&m.Files.Any(x=>Same(x.Path,f.Path))))throw new IOException("其他模组已经管理该文件："+f.Path);
            AddChange(changes,f.Path,f.After);
        }
        if(mod.Scripts.Count>0)EnableScripts(changes,mod.Scripts,[]);
        mod.Active=true;Commit(before,next,changes,"恢复 "+mod.Name);
    }
    public void MarkTested(ModView view)=>MarkTestedBatch([view]);
    public void MarkTestedBatch(IEnumerable<ModView> views,string? expectedBuild=null)
    {
        using var l=Lock();EnsureNoPending();var before=Store;var next=Clone(before);var build=Game().Build;
        if(build=="未知")throw new IOException("未读到 Steam Build，不能建立实测记录。");
        if(expectedBuild!=null&&build!=expectedBuild)throw new IOException("游戏 Build 在确认后变化，请重新扫描。");
        var chosen=views.DistinctBy(v=>v.Record.Id).ToList();if(chosen.Count==0)throw new IOException("请先勾选已实测的模组。");
        foreach(var view in chosen)
        {
            var record=next.Mods.FirstOrDefault(m=>m.Id==view.Record.Id);
            if(record==null)
            {
                record=JsonSerializer.Deserialize<ModRecord>(JsonSerializer.Serialize(view.Record,Data.Json),Data.Json)!;
                foreach(var f in record.Files.Where(f=>!RuntimeFiles.IsVolatile(f.Path))){if(Current(f.Path)!=f.After)throw new IOException("文件发生变化，请重新扫描。");Put(GamePath(f.Path));}
                next.Mods.Add(record);
            }
            if(!record.Active)throw new IOException("所选模组已卸载："+record.Name);
            foreach(var f in record.Files.Where(f=>!RuntimeFiles.IsVolatile(f.Path)))if(Current(f.Path)!=f.After)throw new IOException("文件发生变化，整批标记已停止。请先同步改动："+f.Path);
            record.TestedBuild=build;record.TestedFingerprint=Fingerprint(record);
        }
        Commit(before,next,[],"批量记录实测适配 "+chosen.Count+" 项");
    }
    public void SyncCurrent(ModView view)
    {
        using var l=Lock();EnsureNoPending();var before=Store;var next=Clone(before);
        var mod=next.Mods.FirstOrDefault(m=>m.Id==view.Record.Id);
        if(mod==null)throw new IOException("此项还未由本工具管理，无需同步。");
        if(!mod.Active)throw new IOException("已卸载模组不能同步。");
        SnapshotRuntimeFiles(mod);
        foreach(var f in mod.Files.Where(f=>!RuntimeFiles.IsVolatile(f.Path)))
        {
            if(!File.Exists(GamePath(f.Path)))throw new IOException("文件缺失，无法同步："+f.Path);
            f.After=Put(GamePath(f.Path));
        }
        mod.TestedBuild="";mod.TestedFingerprint="";mod.DeclaredBuilds=[];mod.DeclaredVersion="";mod.Version="未知";mod.MetadataNote="已按你的确认同步外部文件改动，请重新核对版本。";
        Commit(before,next,[],"同步外部文件改动");
    }
    void PurgeUnreferencedBlobs()
    {
        if(File.Exists(JournalFile))return;
        var keep=Store.Mods.SelectMany(m=>m.Files).SelectMany(f=>new[]{f.Before,f.After}).Where(h=>h!=null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folder=Path.Combine(DataDir,"blobs");if(!Directory.Exists(folder))return;
        foreach(var f in Directory.GetFiles(folder))if(Regex.IsMatch(Path.GetFileName(f),@"^[A-F0-9]{64}$")&&!keep.Contains(Path.GetFileName(f)))File.Delete(f);
    }
    public PackagePlan BuildCompatibilityPatch()
    {
        var game=Game();if(game.Build=="未知")throw new IOException("无法识别当前游戏 Build，先修复游戏版本读取。");
        var temp=Path.Combine(AppDir,"data","staging",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        var union=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var dependencies=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        // Priority: Steel extras < NoTraps defaults < No Crack AI/difficulty settings.
        foreach(var name in Catalog.BasePaks.Reverse())
        {
            var rel=Catalog.PakRoot+name;var pak=GamePath(rel);if(!File.Exists(pak))throw new IOException("缺少源模组："+name);
            dependencies[rel]=Data.Hash(pak);var dir=Path.Combine(temp,Data.Id(name));Pak.Unpack(pak,dir);
            foreach(var f in Data.Files(dir).Where(x=>x.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)))
            {var relative=Path.GetRelativePath(dir,f).Replace('\\','/');if(!relative.StartsWith("ReadyOrNot/Config/",StringComparison.OrdinalIgnoreCase))throw new IOException("源模组不是预期的配置包："+relative);union[relative]=f;}
        }
        if(union.Count==0)throw new IOException("没有找到可合并的配置。");
        var output=Path.Combine(temp,"merged");
        foreach(var entry in union)
        {
            var text=File.ReadAllText(entry.Value);var h=0;
            text=Regex.Replace(text,@"^(\s*(?:PlayerHealth|SwatHealth)\s*=\s*)[^;\r\n]+",m=>{h++;return m.Groups[1].Value+"500.0 ";},RegexOptions.Multiline);
            text=Regex.Replace(text,@"^(\s*(?:(?:Min|Max)Traps\w*|PrePlaceTrapsNearAISpawns|PrePlaceTrapsNearAISpawnChance)\s*=\s*)[^;\r\n]+",m=>m.Groups[1].Value+"0 ",RegexOptions.Multiline);
            if(h==0)throw new IOException("配置格式发生变化，不能安全合并："+entry.Key);
            var dest=Data.SafePath(output,entry.Key);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.WriteAllText(dest,text,new UTF8Encoding(false));
        }
        var pakOut=Path.Combine(temp,Catalog.PatchName);Pak.Pack(output,pakOut);
        var plan=new PackagePlan {Temp=temp,Archive="本地兼容补丁",GameBuild=game.Build,Mod=new ModRecord {Id="compat",Name="AI + 无陷阱 + 500血量 · 本地补丁",Version=DateTime.Now.ToString("yyyy.MM.dd.HHmm"),Dependencies=dependencies,MetadataNote="按当前源文件重建，只修改现有血量键及陷阱生成限制；仍需游戏内验证。"}};
        plan.Payload[Catalog.PakRoot+Catalog.PatchName]=pakOut;
        plan.PayloadHashes[Catalog.PakRoot+Catalog.PatchName]=Data.Hash(pakOut);
        plan.Warnings.Add("此补丁只用于指定的 No Crack / NoTraps / OfficersAsHardAsSteel 三个包。硬编码机关、其他 AI 模组及游戏更新后的新增配置不保证适配。重建成功不等于实测兼容。");
        return plan;
    }
}
