using System.IO.Compression;
using System.Text.Json;

namespace RoNModManager;

public static class SelfTests
{
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)] static extern IntPtr CommandLineToArgvW(string command,out int count);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    class DropSurface:Panel
    {
        public DragDropEffects EnterFiles(IDataObject data){var args=new DragEventArgs(data,0,0,0,DragDropEffects.Copy,DragDropEffects.None);OnDragEnter(args);return args.Effect;}
        public void DropFiles(IDataObject data)=>OnDragDrop(new DragEventArgs(data,0,0,0,DragDropEffects.Copy,DragDropEffects.Copy));
    }
    static void Assert(bool yes,string message){if(!yes)throw new Exception(message);}
    static void Reject(Action action,string message){try{action();}catch(IOException){return;}throw new Exception("未拦截："+message);}
    public static bool Run(string root)
    {
        root=Path.GetFullPath(root);Directory.CreateDirectory(root);var log=new List<string>();var app=Path.Combine(root,"test-app");var allPassed=true;
        Directory.CreateDirectory(app);
        foreach(var name in new[]{"tools","catalog"})
        {
            var original=Path.Combine(AppContext.BaseDirectory,name);
            foreach(var file in Data.Files(original))
            {
                var dest=Data.SafePath(app,name+"/"+Path.GetRelativePath(original,file));Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Copy(file,dest);
            }
        }
        string NewGame(string name,string build="100")
        {
            var game=Path.Combine(root,name,"steamapps","common","Ready Or Not");Directory.CreateDirectory(Path.Combine(game,"ReadyOrNot","Content","Paks"));
            var exe=Path.Combine(game,"ReadyOrNot","Binaries","Win64","ReadyOrNotSteam-Win64-Shipping.exe");Directory.CreateDirectory(Path.GetDirectoryName(exe)!);File.WriteAllBytes(exe,[]);
            File.WriteAllText(Path.GetFullPath(Path.Combine(game,"..","..","appmanifest_1144200.acf")),"\"AppState\" {\"buildid\" \""+build+"\"}");return game;
        }
        string Pak(string name,string content)
        {
            var dir=Path.Combine(root,"fixtures",Guid.NewGuid().ToString("N"));var config=Path.Combine(dir,"ReadyOrNot","Config","AILevelData.ini");Directory.CreateDirectory(Path.GetDirectoryName(config)!);File.WriteAllText(config,content);
            var output=Path.Combine(root,"fixtures",Guid.NewGuid().ToString("N"),name);Directory.CreateDirectory(Path.GetDirectoryName(output)!);new PakTool(app).Pack(dir,output);return output;
        }
        string Zip(string name,Dictionary<string,byte[]> files)
        {
            var dest=Path.Combine(root,"archives",Guid.NewGuid().ToString("N"),name);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var zip=ZipFile.Open(dest,ZipArchiveMode.Create);foreach(var pair in files){var e=zip.CreateEntry(pair.Key);using var s=e.Open();s.Write(pair.Value);}return dest;
        }
        byte[] Bytes(string s)=>System.Text.Encoding.UTF8.GetBytes(s);
        Manager LegacyRuntimeGame(string name)
        {
            var m=new Manager(NewGame(name),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            m.Install(m.Preview(Zip("DragRevive.zip",new(){["DragRevive/Scripts/main.lua"]=Bytes("print('fixture')"),["DragRevive/config.ini"]=Bytes("[Config]\nHealth=100"),["DragRevive/Scripts/helper.lua"]=Bytes("return {}") })));
            // Reproduce a 1.4 database that adopted runtime artifacts as immutable.
            var state=m.Store;foreach(var namePart in new[]{"dr_log.txt","input_removed_chem.txt"})
            {
                var rel=Catalog.ModsRoot+"DragRevive/"+namePart;var file=m.GamePath(rel);File.WriteAllText(file,"old runtime artifact "+namePart);var hash=Data.Hash(file);File.Copy(file,Path.Combine(m.DataDir,"blobs",hash),true);state.Mods.Single().Files.Add(new FileRecord{Path=rel,After=hash});
            }
            Data.Save(m.DbFile,state);return m;
        }
        void Test(string name,Action action){try{action();log.Add("PASS  "+name);}catch(Exception e){allPassed=false;log.Add("FAIL  "+name+"\n"+e);}}
        var samplePak=Pak("pakchunk900-Test_P.pak","[Global]\nPlayerHealth=100\nSwatHealth=250\nMaxTraps=3\nAimAccuracy=0.7\n");
        Test("读取 Steam Build；扫描不写入游戏目录",()=>{var g=NewGame("scan");var m=new Manager(g,app);Assert(m.Scan().Game.Build=="100","Build读取错误");Assert(!Directory.Exists(m.DataDir),"扫描写入了管理数据");});
        Test("ZIP路径穿越与设备名拦截",()=>{var bad=Zip("bad.zip",new(){["../outside.pak"]=Bytes("x")});Reject(()=>Archives.Extract(bad,Path.Combine(root,"extract")),"路径穿越");Reject(()=>Data.SafePath(root,"test/NUL.txt"),"设备名");});
        Test("ZIP符号链接拦截",()=>{var dest=Path.Combine(root,"link.zip");using(var zip=ZipFile.Open(dest,ZipArchiveMode.Create)){var e=zip.CreateEntry("link");e.ExternalAttributes=unchecked((int)0xA1FF0000);using var w=new StreamWriter(e.Open());w.Write("../outside");}Reject(()=>Archives.Extract(dest,Path.Combine(root,"extract")),"符号链接");});
        Test("官方PAK覆盖被阻止",()=>{var m=new Manager(NewGame("official"),app);var zip=Zip("official.zip",new(){["pakchunk0-Windows.pak"]=File.ReadAllBytes(samplePak)});Assert(m.Preview(zip).Errors.Count>0,"允许覆盖官方PAK");});
        Test("声明匹配时安装、卸载保留、恢复",()=>
        {
            var m=new Manager(NewGame("match"),app);var zip=Zip("test.zip",new(){[Path.GetFileName(samplePak)]=File.ReadAllBytes(samplePak),["ronmod.json"]=Bytes("{\"version\":\"1.0\",\"gameBuilds\":[\"100\"]}")});
            var p=m.Preview(zip);Assert(p.Errors.Count==0,string.Join(";",p.Errors));Assert(p.Compatibility=="Build 声明匹配","声明匹配错误");m.Install(p);
            var view=m.Scan().Mods.Single();m.Uninstall(view);Assert(!File.Exists(m.GamePath(Catalog.PakRoot+Path.GetFileName(samplePak))),"卸载残留");Assert(m.Store.Mods.Single().Active==false,"没有恢复记录");m.Restore(m.Store.Mods.Single());Assert(File.Exists(m.GamePath(Catalog.PakRoot+Path.GetFileName(samplePak))),"恢复失败");
        });
        Test("明确Build不匹配时直接删除并清理恢复副本",()=>
        {
            var m=new Manager(NewGame("mismatch","101"),app);var zip=Zip("test.zip",new(){[Path.GetFileName(samplePak)]=File.ReadAllBytes(samplePak),["ronmod.json"]=Bytes("{\"gameBuilds\":[\"100\"]}")});var p=m.Preview(zip);Assert(p.Compatibility.StartsWith("已知不匹配"),"没有识别不匹配");m.Install(p);m.Uninstall(m.Scan().Mods.Single());Assert(m.Store.Mods.Count==0,"仍有恢复记录");Assert(!Directory.EnumerateFiles(Path.Combine(m.DataDir,"blobs")).Any(),"仍有本模组备份副本");
        });
        Test("未知适配时保留备份",()=>{var m=new Manager(NewGame("unknown"),app);m.Install(m.Preview(samplePak));m.Uninstall(m.Scan().Mods.Single());Assert(m.Store.Mods.Single().Active==false,"未知适配被直接删除");});
        Test("文件外部修改时拒绝卸载",()=>{var m=new Manager(NewGame("tamper"),app);m.Install(m.Preview(samplePak));var view=m.Scan().Mods.Single();var path=m.GamePath(view.Record.Files[0].Path);File.AppendAllText(path,"changed");Reject(()=>m.Uninstall(view),"修改文件");Assert(File.ReadAllText(path).EndsWith("changed"),"用户修改丢失");});
        Test("预览后暂存文件变化时拒绝安装",()=>{var m=new Manager(NewGame("preview-tamper"),app);var p=m.Preview(samplePak);File.AppendAllText(p.Payload.Values.First(),"changed");Reject(()=>m.Install(p),"暂存文件变化");});
        Test("游戏Build在预览后变化时拒绝安装",()=>{var g=NewGame("build-change");var m=new Manager(g,app);var p=m.Preview(samplePak);File.WriteAllText(Path.GetFullPath(Path.Combine(g,"..","..","appmanifest_1144200.acf")),"\"buildid\" \"102\"");Reject(()=>m.Install(p),"游戏Build变化");});
        Test("写入中途失败自动恢复，无残留已装记录",()=>{var m=new Manager(NewGame("rollback"),app){FailAfterChangesForTest=1};var p=m.Preview(samplePak);Reject(()=>m.Install(p),"模拟写入失败");Assert(!File.Exists(m.GamePath(p.Payload.Keys.First())),"回滚后文件残留");Assert(m.Store.Mods.Count==0,"回滚后数据库残留");Assert(!File.Exists(m.JournalFile),"回滚后日志未结束");});
        Test("升级接管原有模组，卸载不遗留旧版PAK",()=>
        {
            var m=new Manager(NewGame("upgrade"),app);var dest=m.GamePath(Catalog.PakRoot+Path.GetFileName(samplePak));var original=File.ReadAllBytes(samplePak);File.WriteAllBytes(dest,original);m.Install(m.Preview(samplePak));
            var newer=Pak(Path.GetFileName(samplePak),"[Global]\nSwatHealth=400\nPlayerHealth=200\nMaxTraps=2\n");m.Install(m.Preview(newer));Assert(m.Store.Mods.Count==1,"升级产生重复模组");m.Uninstall(m.Scan().Mods.Single());Assert(!File.Exists(dest),"卸载仍遗留旧版PAK");m.Restore(m.Store.Mods.Single());Assert(Data.Hash(dest)==Data.Hash(newer),"没有恢复升级后的版本");
        });
        Test("脚本安装合并启用列表，卸载保留其他脚本设置",()=>
        {
            var m=new Manager(NewGame("scripts"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            var mods=m.GamePath(Catalog.ModsRoot);Directory.CreateDirectory(mods);File.WriteAllText(Path.Combine(mods,"mods.txt"),"Other : 1\nKeybinds : 1\n");File.WriteAllText(Path.Combine(mods,"mods.json"),"[{\"mod_name\":\"Other\",\"mod_enabled\":true}]");
            var zip=Zip("script.zip",new(){["TestScript/Scripts/main.lua"]=Bytes("print('fixture')")});var p=m.Preview(zip);Assert(p.Errors.Count==0,string.Join(";",p.Errors));m.Install(p);Assert(File.ReadAllText(Path.Combine(mods,"mods.txt")).Contains("TestScript : 1"),"脚本未启用");m.Uninstall(m.Scan().Mods.Single());var list=File.ReadAllText(Path.Combine(mods,"mods.txt"));Assert(list.Contains("Other : 1")&&!list.Contains("TestScript : 1"),"启用列表破坏其他模组");
        });
        Test("PAK内部相同路径冲突可识别",()=>{var m=new Manager(NewGame("conflict"),app);m.Install(m.Preview(samplePak));var another=Pak("pakchunk901-Other_P.pak","[Global]\nSwatHealth=900\n");var p=m.Preview(another);Assert(p.Conflicts.Count>0,"未识别内部路径覆盖");});
        Test("分开安装警员脚本与500血量PAK，两个组件均保留",()=>
        {
            var m=new Manager(NewGame("split"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            var zip=Zip("steel-script.zip",new(){["OfficersAsHardAsSteel/Scripts/main.lua"]=Bytes("print('fixture')")});m.Install(m.Preview(zip));
            var optional=Pak("pakchunk999999-OfficersAsHardAsSteel.pak","[Global]\nPlayerHealth=500\nSwatHealth=500\n");m.Install(m.Preview(optional));
            Assert(File.Exists(m.GamePath(Catalog.ModsRoot+"OfficersAsHardAsSteel/Scripts/main.lua")),"可选包移除了主脚本");Assert(m.Store.Mods.Single().Scripts.Contains("OfficersAsHardAsSteel"),"脚本启用关系丢失");
            Assert(m.Store.Mods.Single().Files.Any(f=>f.Path.EndsWith(".pak")),"PAK丢失");m.Uninstall(m.Scan().Mods.Single());Assert(!File.Exists(m.GamePath(Catalog.ModsRoot+"OfficersAsHardAsSteel/Scripts/main.lua")),"卸载脚本残留");
        });
        Test("模组生成的新配置不形成重复条目且可随卸载恢复",()=>
        {
            var m=new Manager(NewGame("generated"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            var zip=Zip("generated.zip",new(){["TestScript/Scripts/main.lua"]=Bytes("print('fixture')")});m.Install(m.Preview(zip));var generated=m.GamePath(Catalog.ModsRoot+"TestScript/Scripts/menu_settings.lua");File.WriteAllText(generated,"saved settings");
            Assert(m.Scan().Mods.Count==1,"生成文件出现重复模组条目");m.Uninstall(m.Scan().Mods.Single());Assert(!File.Exists(generated),"卸载后生成文件残留");m.Restore(m.Store.Mods.Single());Assert(File.ReadAllText(generated)=="saved settings","恢复未保留生成配置");
        });
        Test("实测记录在游戏更新和文件变化后失效",()=>
        {
            var g=NewGame("tested");var m=new Manager(g,app);m.Install(m.Preview(samplePak));m.MarkTested(m.Scan().Mods.Single());Assert(m.Scan().Mods.Single().Compatibility=="当前 Build 已实测","实测未生效");File.WriteAllText(Path.GetFullPath(Path.Combine(g,"..","..","appmanifest_1144200.acf")),"\"buildid\" \"103\"");Assert(m.Scan().Mods.Single().Compatibility!="当前 Build 已实测","更新后实测未失效");
        });
        Test("重建兼容补丁保留AI，写入500血量与零陷阱并记录依赖",()=>
        {
            var m=new Manager(NewGame("patch"),app);
            foreach(var name in Catalog.BasePaks){var pak=Pak(name,"[Global]\nSwatHealth=250\nPlayerHealth=160\nMaxTraps=3\nMaxTrapsPlaceable=2\nAimAccuracy="+(name==Catalog.BasePaks[0]?"0.123":"0.9")+"\n");File.Copy(pak,m.GamePath(Catalog.PakRoot+name));}
            var p=m.BuildCompatibilityPatch();var text=m.Pak.Read(p.Payload.Values.Single(),"ReadyOrNot/Config/AILevelData.ini");Assert(text.Contains("AimAccuracy=0.123"),"No Crack基础丢失");Assert(text.Contains("PlayerHealth=500.0")&&text.Contains("SwatHealth=500.0")&&text.Contains("MaxTraps=0"),"补丁值错误");Assert(p.Mod.Dependencies.Count==3,"没有源文件指纹");m.Install(p);
            Reject(()=>m.Uninstall(m.Scan().Mods.Single(v=>v.Record.Id=="nocrack")),"补丁仍依赖源模组");
            Reject(()=>m.DeletePermanentlyBatch([m.Scan().Mods.Single(v=>v.Record.Id=="nocrack")]),"永久删除仍被补丁依赖的源模组");
            m.Uninstall(m.Scan().Mods.Single(v=>v.Record.Id=="compat"));m.Uninstall(m.Scan().Mods.Single(v=>v.Record.Id=="nocrack"));Reject(()=>m.Restore(m.Store.Mods.Single(v=>v.Id=="compat")),"源模组缺失时恢复补丁");
        });
        Test("已手动安装模组可卸载并恢复",()=>{var m=new Manager(NewGame("loose"),app);File.Copy(samplePak,m.GamePath(Catalog.PakRoot+Path.GetFileName(samplePak)));var v=m.Scan().Mods.Single();Assert(!v.Managed,"未识别为原有模组");m.Uninstall(v);Assert(!m.Store.Mods.Single().Active,"没有保留原有模组恢复记录");m.Restore(m.Store.Mods.Single());Assert(File.Exists(m.GamePath(v.Record.Files[0].Path)),"原有模组恢复失败");});
        Test("重启后可恢复保存在磁盘的中断事务",()=>
        {
            var game=NewGame("pending");var m=new Manager(game,app);m.Install(m.Preview(samplePak));var current=m.Store;var file=current.Mods.Single().Files.Single();
            Data.Save(m.JournalFile,new Journal {Old=new State(),Next=current,Operation="模拟崩溃",Changes=[new Change {Path=file.Path,Before=null,After=file.After}]});
            new Manager(game,app).Recover();Assert(!File.Exists(m.GamePath(file.Path))&&m.Store.Mods.Count==0&&!File.Exists(m.JournalFile),"持久化事务未回滚");
        });
        Test("首次安装共享UE4SS，脚本未卸载时禁止移除加载器",()=>
        {
            var m=new Manager(NewGame("runtime"),app);
            var zip=Zip("with-runtime.zip",new(){["ReadyOrNot/Binaries/Win64/dwmapi.dll"]=Bytes("fixture"),["ReadyOrNot/Binaries/Win64/ue4ss/UE4SS.dll"]=Bytes("fixture"),["ReadyOrNot/Binaries/Win64/ue4ss/UE4SS-settings.ini"]=Bytes("[General]\n"),["ReadyOrNot/Binaries/Win64/ue4ss/Mods/TestScript/Scripts/main.lua"]=Bytes("print('fixture')")});
            var p=m.Preview(zip);Assert(p.Errors.Count==0,string.Join(";",p.Errors));m.Install(p);Assert(m.Game().HasUE4SS,"没有安装加载器");
            var runtime=m.Scan().Mods.Single(x=>x.Record.Runtime);Reject(()=>m.Uninstall(runtime),"仍有脚本依赖加载器");m.Uninstall(m.Scan().Mods.Single(x=>!x.Record.Runtime));Assert(m.Game().HasUE4SS,"卸载脚本误删共享加载器");
        });
        Test("批量实测一次保存所有模组记录",()=>
        {
            var m=new Manager(NewGame("batch-tested"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk901-TestTwo_P.pak","[Global]\nSwatHealth=300\n")));
            m.MarkTestedBatch(m.Scan().Mods,"100");Assert(m.Store.Mods.Count==2&&m.Scan().Mods.All(x=>x.Compatibility=="当前 Build 已实测"),"批量实测没有全部保存");
        });
        Test("批量实测中一项文件变化时整批不保存",()=>
        {
            var m=new Manager(NewGame("batch-test-invalid"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk901-TestTwo_P.pak","[Global]\nSwatHealth=300\n")));
            var chosen=m.Scan().Mods;File.AppendAllText(m.GamePath(chosen[1].Record.Files[0].Path),"changed");Reject(()=>m.MarkTestedBatch(chosen,"100"),"批量实测错误");Assert(m.Store.Mods.All(x=>x.TestedBuild==""),"一部分实测记录被保存");
        });
        Test("批量卸载混合适配策略，匹配留备份不匹配删除",()=>
        {
            var m=new Manager(NewGame("batch-policies"),app);m.Install(m.Preview(samplePak));
            var other=Pak("pakchunk901-OldBuild_P.pak","[Global]\nSwatHealth=300\n");var zip=Zip("old.zip",new(){[Path.GetFileName(other)]=File.ReadAllBytes(other),["ronmod.json"]=Bytes("{\"gameBuilds\":[\"999\"]}")});m.Install(m.Preview(zip));
            var result=m.UninstallBatch(m.Scan().Mods,"100");Assert(result.Kept.Count==1&&result.Deleted.Count==1,"批量备份策略错误");Assert(m.Store.Mods.Count==1&&!m.Store.Mods[0].Active,"直接删除项仍有恢复记录");Assert(!Data.Files(m.GamePath("ReadyOrNot/Content/Paks")).Any(),"批量卸载残留PAK");
        });
        Test("批量卸载预检失败时所有模组保持原样",()=>
        {
            var m=new Manager(NewGame("batch-preflight"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk901-Second_P.pak","[Global]\nSwatHealth=300\n")));var selected=m.Scan().Mods;
            File.AppendAllText(m.GamePath(selected[1].Record.Files[0].Path),"changed");Reject(()=>m.UninstallBatch(selected,"100"),"批量卸载预检");Assert(selected.All(x=>File.Exists(m.GamePath(x.Record.Files[0].Path)))&&m.Store.Mods.All(x=>x.Active),"出现部分卸载");
        });
        Test("批量卸载写入失败时整批回滚",()=>
        {
            var m=new Manager(NewGame("batch-rollback"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk901-Second_P.pak","[Global]\nSwatHealth=300\n")));var selected=m.Scan().Mods;m.FailAfterChangesForTest=1;
            Reject(()=>m.UninstallBatch(selected,"100"),"批量卸载中断");Assert(selected.All(x=>File.Exists(m.GamePath(x.Record.Files[0].Path)))&&m.Store.Mods.All(x=>x.Active),"整批回滚失败");
        });
        Test("兼容补丁与源包可同批卸载，无须逐项确认",()=>
        {
            var m=new Manager(NewGame("batch-dependencies"),app);foreach(var name in Catalog.BasePaks)File.Copy(Pak(name,"[Global]\nPlayerHealth=160\nSwatHealth=250\nMaxTraps=3\n"),m.GamePath(Catalog.PakRoot+name));
            m.Install(m.BuildCompatibilityPatch());var result=m.UninstallBatch(m.Scan().Mods,"100");Assert(result.Kept.Count==4&&m.Store.Mods.All(x=>!x.Active),"补丁/源包批量卸载失败");
        });
        Test("多个脚本批量卸载只合并修改一次启用列表",()=>
        {
            var m=new Manager(NewGame("batch-scripts"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            foreach(var name in new[]{"ScriptA","ScriptB"})m.Install(m.Preview(Zip(name+".zip",new(){[name+"/Scripts/main.lua"]=Bytes("print('fixture')")})));
            m.UninstallBatch(m.Scan().Mods,"100");var list=File.ReadAllText(m.GamePath(Catalog.ModsRoot+"mods.txt"));Assert(!list.Contains("ScriptA")&&!list.Contains("ScriptB")&&m.Game().HasUE4SS,"批量卸载破坏共享加载器或遗留脚本启用项");
        });
        Test("中文用途与自定义别名持久化，保留原名和旧版数据库",()=>
        {
            var m=new Manager(NewGame("labels"),app);Directory.CreateDirectory(m.DataDir);File.WriteAllText(m.DbFile,"{\"Format\":1,\"Mods\":[]}");var record=new ModRecord{Id="nocrack",Name="No Crack For You"};
            Assert(ChineseNames.Lookup(record).ChineseName=="嫌疑人 AI 调整","内置翻译未命中");m.SetLabel(record,"我的 AI 设置","自己测试的难度配置");var read=new Manager(m.Root,app).GetLabel(record);Assert(read.ChineseName=="我的 AI 设置"&&read.Description=="自己测试的难度配置"&&record.Name=="No Crack For You","别名保存错误或改了原名");
            var extra=new ModRecord{Id="legacy-generated-id",Name="pakchunk99-Mod_PlayerLimitEditor",Files=[new FileRecord{Path=Catalog.PakRoot+"pakchunk99-Mod_PlayerLimitEditor.pak"}]};Assert(ChineseNames.Lookup(extra).ChineseName=="玩家人数上限编辑器"&&extra.Id=="legacy-generated-id","新收录名称破坏了旧安装身份");
        });
        Test("拖入ZIP和7Z在子控件上生效，自动接入导入队列",()=>
        {
            var zip=Zip("drag.zip",new(){["readme.txt"]=Bytes("fixture")});var seven=Path.Combine(root,"drag.7z");File.WriteAllText(seven,"extension fixture");using var panel=new Panel();using var surface=new DropSurface();panel.Controls.Add(surface);string[]? imported=null;
            DropSupport.Attach(panel,()=>true,paths=>{imported=paths;return Task.CompletedTask;},_=>{});var data=new DataObject();data.SetData(DataFormats.FileDrop,new[]{zip,seven,zip});Assert(surface.EnterFiles(data)==DragDropEffects.Copy,"子控件不接受拖入");surface.DropFiles(data);Assert(imported?.Length==2,"拖入未导入或未去重");
            using var late=new Label();panel.Controls.Add(late);Assert(late.AllowDrop,"后来加入的控件没有拖入支持");
        });
        Test("批量卸载确认后Build变化时阻止删除",()=>
        {
            var g=NewGame("batch-build");var m=new Manager(g,app);m.Install(m.Preview(samplePak));var views=m.Scan().Mods;File.WriteAllText(Path.GetFullPath(Path.Combine(g,"..","..","appmanifest_1144200.acf")),"\"buildid\" \"101\"");Reject(()=>m.UninstallBatch(views,"100"),"确认后Build变化");Assert(File.Exists(m.GamePath(views[0].Record.Files[0].Path)),"版本变化仍删除了文件");
        });
        Test("普通权限重启参数正确保留空格、中文、引号与末尾斜杠",()=>
        {
            string[] args=["app.exe","",@"E:\有 空格\mod.zip",@"C:\game\","quote\"inside"];
            var command=string.Join(" ",args.Select(NormalUserStartup.QuoteArgument));var ptr=CommandLineToArgvW(command,out var count);Assert(ptr!=IntPtr.Zero&&count==args.Length,"参数数量错误");
            try{for(var i=0;i<count;i++)Assert(System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(ptr,i*IntPtr.Size))==args[i],"启动参数发生变化");}finally{LocalFree(ptr);}
        });
        Test("启动权限识别与Windows当前令牌一致",()=>
        {
            using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();var principal=new System.Security.Principal.WindowsPrincipal(identity);Assert(NormalUserStartup.IsElevated()==principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator),"权限检测错误");
        });
        Test("永久删除适配且已实测的模组，不留恢复记录或独占副本",()=>
        {
            var m=new Manager(NewGame("permanent-tested"),app);var zip=Zip("supported.zip",new(){[Path.GetFileName(samplePak)]=File.ReadAllBytes(samplePak),["ronmod.json"]=Bytes("{\"gameBuilds\":[\"100\"]}")});m.Install(m.Preview(zip));m.MarkTestedBatch(m.Scan().Mods,"100");var view=m.Scan().Mods.Single();m.SetLabel(view.Record,"临时中文备注","待删除");
            var result=m.DeletePermanentlyBatch([view],"100");Assert(result.Deleted.Count==1&&result.Kept.Count==0&&m.Store.Mods.Count==0&&m.Store.Labels.Count==0,"永久删除留下恢复记录或备注");Assert(!File.Exists(m.GamePath(view.Record.Files[0].Path))&&!Directory.EnumerateFiles(Path.Combine(m.DataDir,"blobs")).Any(),"永久删除留下模组文件或独占备份");Assert(File.Exists(samplePak)&&File.Exists(zip),"误删下载源包");
        });
        Test("已安装项与已卸载恢复副本可同批永久删除",()=>
        {
            var m=new Manager(NewGame("permanent-mixed"),app);m.Install(m.Preview(samplePak));m.Uninstall(m.Scan().Mods.Single());m.Install(m.Preview(Pak("pakchunk901-Mixed_P.pak","[Global]\nSwatHealth=300\n")));
            var result=m.DeletePermanentlyBatch(m.Scan().Mods,"100");Assert(result.Deleted.Count==2&&m.Store.Mods.Count==0&&!Data.Files(m.GamePath("ReadyOrNot/Content/Paks")).Any(),"混合批量永久删除失败");Assert(!Directory.EnumerateFiles(Path.Combine(m.DataDir,"blobs")).Any(),"混合批量删除留下恢复副本");
        });
        Test("永久删除旧恢复副本不动后来占用同名路径的新文件",()=>
        {
            var m=new Manager(NewGame("permanent-inactive"),app);m.Install(m.Preview(samplePak));m.Uninstall(m.Scan().Mods.Single());var old=m.Scan().Mods.Single();var target=m.GamePath(old.Record.Files[0].Path);File.WriteAllText(target,"new occupant must remain");
            m.DeletePermanentlyBatch([old],"100");Assert(File.ReadAllText(target)=="new occupant must remain"&&m.Store.Mods.Count==0,"误删了后来安装的同名文件");
        });
        Test("永久删除不破坏其他模组引用的共享备份",()=>
        {
            var m=new Manager(NewGame("permanent-shared"),app);m.Install(m.Preview(samplePak));var second=Path.Combine(root,"fixtures","pakchunk902-Identical_P.pak");File.Copy(samplePak,second);m.Install(m.Preview(second));var views=m.Scan().Mods;var keep=views[1];var hash=keep.Record.Files[0].After;
            m.DeletePermanentlyBatch([views[0]],"100");Assert(File.Exists(Path.Combine(m.DataDir,"blobs",hash))&&File.Exists(m.GamePath(keep.Record.Files[0].Path)),"删除了其他模组仍使用的共享副本");m.Uninstall(m.Scan().Mods.Single());m.Restore(m.Store.Mods.Single());Assert(Data.Hash(m.GamePath(keep.Record.Files[0].Path))==hash,"其他模组恢复能力损坏");
        });
        Test("永久删除预检失败时整批保留",()=>
        {
            var m=new Manager(NewGame("permanent-preflight"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk903-Preflight_P.pak","[Global]\nSwatHealth=300\n")));var views=m.Scan().Mods;File.AppendAllText(m.GamePath(views[1].Record.Files[0].Path),"changed");
            Reject(()=>m.DeletePermanentlyBatch(views,"100"),"永久删除修改文件");Assert(m.Store.Mods.Count==2&&m.Store.Mods.All(x=>x.Active)&&views.All(v=>File.Exists(m.GamePath(v.Record.Files[0].Path))),"永久删除出现部分成功");
        });
        Test("永久删除执行中断时整批回滚，成功前不清理恢复副本",()=>
        {
            var m=new Manager(NewGame("permanent-rollback"),app);m.Install(m.Preview(samplePak));m.Install(m.Preview(Pak("pakchunk904-Rollback_P.pak","[Global]\nSwatHealth=300\n")));var views=m.Scan().Mods;m.FailAfterChangesForTest=1;
            Reject(()=>m.DeletePermanentlyBatch(views,"100"),"永久删除执行中断");Assert(m.Store.Mods.Count==2&&m.Store.Mods.All(x=>x.Active)&&views.All(v=>File.Exists(m.GamePath(v.Record.Files[0].Path)))&&!File.Exists(m.JournalFile),"永久删除回滚失败");
        });
        Test("永久删除可清理文件已缺失的模组及其恢复记录",()=>
        {
            var m=new Manager(NewGame("permanent-missing"),app);m.Install(m.Preview(samplePak));var view=m.Scan().Mods.Single();File.Delete(m.GamePath(view.Record.Files[0].Path));m.DeletePermanentlyBatch(m.Scan().Mods,"100");Assert(m.Store.Mods.Count==0&&!Directory.EnumerateFiles(Path.Combine(m.DataDir,"blobs")).Any(),"缺失文件记录未清理");
        });
        Test("永久删除兼容补丁及全部源模组可同批完成",()=>
        {
            var m=new Manager(NewGame("permanent-patch"),app);foreach(var name in Catalog.BasePaks)File.Copy(Pak(name,"[Global]\nPlayerHealth=160\nSwatHealth=250\nMaxTraps=3\n"),m.GamePath(Catalog.PakRoot+name));m.Install(m.BuildCompatibilityPatch());
            var result=m.DeletePermanentlyBatch(m.Scan().Mods,"100");Assert(result.Deleted.Count==4&&m.Store.Mods.Count==0&&!Data.Files(m.GamePath("ReadyOrNot/Content/Paks")).Any(),"兼容补丁整批永久删除失败");
        });
        Test("页面移出窗口后残留忙碌光标的回归修复",()=>
        {
            using var host=new Panel();using var view=new Panel();using var child=new TextBox();using var progress=new ProgressBar();
            view.Controls.Add(child);host.Controls.Add(view);host.UseWaitCursor=true;host.Controls.Remove(view);host.UseWaitCursor=false;
            Assert(view.UseWaitCursor&&child.UseWaitCursor,"未复现旧版页面移出后的光标残留");
            var state=new UiOperationState(host,[],progress,view);state.ResetIfIdle();host.Controls.Add(view);
            Assert(!host.UseWaitCursor&&!view.UseWaitCursor&&!child.UseWaitCursor,"重新显示的页面仍在忙碌");
        });
        Test("后台工作使用进度条且恢复按钮原状态及控件光标",()=>
        {
            using var host=new Panel();using var button=new Button{Cursor=Cursors.Hand};using var disabled=new Button{Enabled=false};using var text=new TextBox{Cursor=Cursors.IBeam};using var progress=new ProgressBar();
            host.Controls.Add(button);host.Controls.Add(disabled);host.Controls.Add(text);var state=new UiOperationState(host,[button,disabled],progress);
            Assert(state.TryBegin(out var scope)&&state.IsBusy&&!button.Enabled&&progress.Visible&&!host.UseWaitCursor,"任务开始状态错误");
            scope!.Dispose();Assert(!state.IsBusy&&button.Enabled&&!disabled.Enabled&&!progress.Visible&&button.Cursor==Cursors.Hand&&text.Cursor==Cursors.IBeam,"任务结束状态错误");
        });
        Test("报错及取消后清理可见与移出页面的忙碌状态",()=>
        {
            foreach(var cancel in new[]{false,true})
            {
                using var host=new Panel();using var view=new Panel();using var child=new Label();using var button=new Button();using var progress=new ProgressBar();view.Controls.Add(child);host.Controls.Add(view);
                var state=new UiOperationState(host,[button],progress,view);
                try{Assert(state.TryBegin(out var scope),"不能开始");using(scope){view.UseWaitCursor=true;host.Controls.Remove(view);if(cancel)throw new OperationCanceledException();throw new IOException("模拟任务失败");}}
                catch(Exception e)when(e is OperationCanceledException or IOException){}
                Assert(!state.IsBusy&&button.Enabled&&!progress.Visible&&!view.UseWaitCursor&&!child.UseWaitCursor,"错误或取消后残留忙碌状态");
            }
        });
        Test("重复操作被阻止且旧任务重复清理不影响新任务",()=>
        {
            using var host=new Panel();using var button=new Button();using var progress=new ProgressBar();var state=new UiOperationState(host,[button],progress);
            Assert(state.TryBegin(out var first)&&!state.TryBegin(out _),"未阻止重复工作");first!.Dispose();Assert(state.TryBegin(out var second),"任务后不能重新操作");first.Dispose();Assert(state.IsBusy&&!button.Enabled,"旧任务重复清理干扰新任务");second!.Dispose();Assert(!state.IsBusy&&button.Enabled,"后续任务未恢复");
        });
        Test("拖入完整解压目录区分PAK与UE4SS并保留源文件",()=>
        {
            var folder=Path.Combine(root,"loose-input","Bundle");var pak=Path.Combine(folder,"ReadyOrNot","Content","Paks",Path.GetFileName(samplePak));Directory.CreateDirectory(Path.GetDirectoryName(pak)!);File.Copy(samplePak,pak);
            var lua=Path.Combine(folder,"ReadyOrNot","Binaries","Win64","ue4ss","Mods","FolderScript","Scripts","main.lua");Directory.CreateDirectory(Path.GetDirectoryName(lua)!);File.WriteAllText(lua,"print('folder')");File.WriteAllText(Path.Combine(folder,"ReadyOrNot","Binaries","Win64","ue4ss","UE4SS.dll"),"runtime");File.WriteAllText(Path.Combine(folder,"ReadyOrNot","Binaries","Win64","dwmapi.dll"),"proxy");
            var m=new Manager(NewGame("folder-install"),app);var p=m.Preview(folder);Assert(p.Errors.Count==0,string.Join(";",p.Errors));Assert(p.Payload.ContainsKey(Catalog.ModsRoot+"FolderScript/Scripts/main.lua")&&p.Payload.ContainsKey(Catalog.PakRoot+Path.GetFileName(samplePak))&&p.RuntimePayload.Count==2,"文件夹安装位置错误");m.Install(p);m.UninstallBatch(m.Scan().Mods,"100");Assert(File.Exists(lua)&&Data.Hash(pak)==Data.Hash(samplePak),"修改或移动了拖入的原文件");
        });
        Test("拖入模组文件夹Scripts文件夹和main.lua均保留脚本名称",()=>
        {
            var mod=Path.Combine(root,"script-input","NamedScript");var scripts=Path.Combine(mod,"Scripts");Directory.CreateDirectory(scripts);var main=Path.Combine(scripts,"main.lua");File.WriteAllText(main,"print('script')");File.WriteAllText(Path.Combine(scripts,"helper.lua"),"return {}");
            var m=new Manager(NewGame("script-folder"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            foreach(var input in new[]{mod,scripts,main}){var p=m.Preview(input);Assert(p.Errors.Count==0&&p.Mod.Scripts.SequenceEqual(new[]{"NamedScript"}),"丢失脚本名："+input);Assert(p.Payload.Count==(input==main?1:2),"单文件自动带入其他文件或文件夹遗漏内容");}
        });
        Test("拖入Win64和ue4ss文件夹可识别加载器布局",()=>
        {
            var folder=Path.Combine(root,"loose-input","Bundle","ReadyOrNot","Binaries","Win64");var m=new Manager(NewGame("runtime-folder"),app);
            var p=m.Preview(folder);Assert(p.RuntimePayload.Count==2&&p.Mod.Scripts.Contains("FolderScript")&&p.Errors.Count==0,"Win64目录未识别");
            p=m.Preview(Path.Combine(folder,"ue4ss"));Assert(p.RuntimePayload.ContainsKey(Catalog.WinRoot+"ue4ss/UE4SS.dll")&&p.Mod.Scripts.Contains("FolderScript")&&p.Errors.Any(x=>x.Contains("不完整")),"缺少代理DLL的加载器未阻止安装");
        });
        Test("空文件夹无位置文件和多变体目录阻止安装",()=>
        {
            var m=new Manager(NewGame("folder-reject"),app);var empty=Path.Combine(root,"empty-folder");Directory.CreateDirectory(empty);Reject(()=>m.Preview(empty),"空文件夹");var lua=Path.Combine(empty,"unknown.lua");File.WriteAllText(lua,"print('unknown')");Assert(m.Preview(lua).Errors.Count>0,"无位置Lua被猜测安装");
            File.Copy(samplePak,Path.Combine(empty,"pakchunk900-A_P.pak"));File.Copy(samplePak,Path.Combine(empty,"pakchunk901-B_P.pak"));Assert(m.Preview(empty).Errors.Any(x=>x.Contains("互斥变体")),"互斥变体文件夹未拦截");
            Reject(()=>Archives.Extract(app,Path.Combine(app,"data","staging")),"导入包含暂存目录的上级文件夹");
        });
        Test("拖放混合文件夹文件压缩包可接受且动态子控件生效",()=>
        {
            using var surface=new DropSurface();var folder=Path.Combine(root,"script-input","NamedScript");var lua=Path.Combine(folder,"Scripts","main.lua");var data=new DataObject(DataFormats.FileDrop,new[]{folder,lua,samplePak});var received=Array.Empty<string>();
            DropSupport.Attach(surface,()=>true,paths=>{received=paths;return Task.CompletedTask;},_=>{});Assert(surface.EnterFiles(data)==DragDropEffects.Copy,"混合拖放被拒绝");surface.DropFiles(data);Assert(received.Length==3,"混合拖放丢失项目");
        });
        Test("Nexus下载编号识别两种命名格式且不猜测普通数字文件名",()=>
        {
            Assert(Manager.SourceUpdateKey("Example 12345 1.0 2026-12-08T08-00Z abc.zip")=="nexus-readyornot:12345","空格格式错误");Assert(Manager.SourceUpdateKey("Example-12345-2-0-1721785180.zip")=="nexus-readyornot:12345","连字符格式错误");Assert(Manager.SourceUpdateKey("pakchunk12345-Version2.pak")=="","误识别普通PAK编号");
        });
        Test("同一下载编号更新更名PAK清理旧版且保留中文名与清空实测",()=>
        {
            var m=new Manager(NewGame("update-source"),app);var old=Zip("Example 12345 1.0 2026-12-08T08-00Z old.zip",new(){["pakchunk910-Old_P.pak"]=File.ReadAllBytes(samplePak)});m.Install(m.Preview(old));var view=m.Scan().Mods.Single();var id=view.Record.Id;m.SetLabel(view.Record,"自定义名称","自定义用途");m.MarkTested(view);
            var newer=Zip("Example renamed 12345 2.0 2026-12-08T09-00Z new.zip",new(){["pakchunk911-New_P.pak"]=File.ReadAllBytes(samplePak)});var p=m.Preview(newer);Assert(p.UpdateTargetId==id&&p.UpdateSummary.Contains("1.0 → 2.0")&&p.UpdateSummary.Contains("pakchunk910-Old_P.pak"),"更名更新预览错误");m.Install(p);
            Assert(m.Store.Mods.Count==1&&!File.Exists(m.GamePath(Catalog.PakRoot+"pakchunk910-Old_P.pak"))&&File.Exists(m.GamePath(Catalog.PakRoot+"pakchunk911-New_P.pak")),"更名更新旧版残留");Assert(m.GetLabel(m.Store.Mods.Single()).ChineseName=="自定义名称"&&m.Store.Mods.Single().TestedBuild=="","别名或实测状态错误");m.Uninstall(m.Scan().Mods.Single());Assert(!Data.Files(m.GamePath(Catalog.PakRoot)).Any(),"卸载新版后出现旧版");
        });
        Test("ronmod稳定标识跨压缩包和PAK名称识别更新",()=>
        {
            var m=new Manager(NewGame("update-author"),app);var first=Zip("first.zip",new(){["pakchunk912-First_P.pak"]=File.ReadAllBytes(samplePak),["ronmod.json"]=Bytes("{\"modId\":\"author.example\",\"version\":\"1.0\"}")});m.Install(m.Preview(first));
            var next=Zip("other.zip",new(){["pakchunk913-Next_P.pak"]=File.ReadAllBytes(samplePak),["ronmod.json"]=Bytes("{\"modId\":\"author.example\",\"version\":\"2.0\"}")});var p=m.Preview(next);Assert(p.UpdateTargetId.Length>0,"稳定标识未识别");m.Install(p);Assert(m.Store.Mods.Count==1&&!File.Exists(m.GamePath(Catalog.PakRoot+"pakchunk912-First_P.pak")),"稳定标识更新失败");
        });
        Test("脚本更名更新清理旧脚本及运行生成文件并合并启用列表",()=>
        {
            var m=new Manager(NewGame("update-script"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            m.Install(m.Preview(Zip("Script 12346 1.0 2026-12-08T08-00Z old.zip",new(){["OldScript/Scripts/main.lua"]=Bytes("print('old')")})));File.WriteAllText(m.GamePath(Catalog.ModsRoot+"OldScript/Scripts/generated.lua"),"saved");
            var p=m.Preview(Zip("Script 12346 2.0 2026-12-08T09-00Z new.zip",new(){["NewScript/Scripts/main.lua"]=Bytes("print('new')")}));m.Install(p);
            Assert(!Data.Files(m.GamePath(Catalog.ModsRoot+"OldScript")).Any()&&m.Store.Mods.Single().Scripts.SequenceEqual(new[]{"NewScript"}),"旧脚本残留");var text=File.ReadAllText(m.GamePath(Catalog.ModsRoot+"mods.txt"));Assert(!text.Contains("OldScript")&&text.Contains("NewScript : 1"),"启用列表未更新");
        });
        Test("无法自动识别的更名文件夹可手动指定整体更新目标",()=>
        {
            var m=new Manager(NewGame("update-manual"),app);m.Install(m.Preview(samplePak));var old=m.Scan().Mods.Single();var folder=Path.Combine(root,"manual-update-folder");Directory.CreateDirectory(folder);File.Copy(samplePak,Path.Combine(folder,"pakchunk915-Replaced_P.pak"));
            var ordinary=m.Preview(folder);Assert(ordinary.UpdateTargetId=="","不应根据资源覆盖猜测同一模组");var p=m.Preview(folder,old.Record.Id);Assert(p.ReplaceAllComponents&&p.UpdateTargetId==old.Record.Id,"指定目标无效");m.Install(p);Assert(m.Store.Mods.Count==1&&!File.Exists(m.GamePath(old.Record.Files[0].Path)),"整体更新旧文件残留");
        });
        Test("更新旧版文件被修改时不删除原文件或写入新版",()=>
        {
            var m=new Manager(NewGame("update-tamper"),app);m.Install(m.Preview(samplePak));var old=m.Scan().Mods.Single();var newer=Pak("pakchunk916-Renamed_P.pak","[Global]\nSwatHealth=350\n");var p=m.Preview(newer,old.Record.Id);var dest=m.GamePath(old.Record.Files[0].Path);File.AppendAllText(dest,"user change");Reject(()=>m.Install(p),"更新旧版被修改");Assert(File.ReadAllText(dest).EndsWith("user change")&&!File.Exists(m.GamePath(Catalog.PakRoot+Path.GetFileName(newer))),"修改文件未保护");
        });
        Test("确认更新前目标状态变化时拒绝使用过期预览",()=>
        {
            var m=new Manager(NewGame("update-stale"),app);m.Install(m.Preview(samplePak));var old=m.Scan().Mods.Single();var p=m.Preview(samplePak);m.Uninstall(old);Reject(()=>m.Install(p),"旧预览目标状态变化");Assert(!m.Store.Mods.Single().Active,"过期预览重新启用了模组");
        });
        Test("更名更新写入中断恢复旧文件数据库和实测状态",()=>
        {
            var m=new Manager(NewGame("update-rollback"),app);m.Install(m.Preview(samplePak));var old=m.Scan().Mods.Single();m.MarkTested(old);var newer=Pak("pakchunk917-Newer_P.pak","[Global]\nSwatHealth=500\n");var p=m.Preview(newer,old.Record.Id);var before=File.ReadAllText(m.DbFile);m.FailAfterChangesForTest=1;Reject(()=>m.Install(p),"更新中断");Assert(File.ReadAllText(m.DbFile)==before&&File.Exists(m.GamePath(old.Record.Files[0].Path))&&!File.Exists(m.GamePath(Catalog.PakRoot+Path.GetFileName(newer))),"更新回滚未恢复原状");
        });
        Test("多个同来源模组匹配时阻止自动替换及保护其他文件所有权",()=>
        {
            var m=new Manager(NewGame("update-ambiguous"),app);m.Install(m.Preview(samplePak));var another=Pak("pakchunk918-Another_P.pak","[Global]\nSwatHealth=800\n");m.Install(m.Preview(another));var state=m.Store;foreach(var record in state.Mods)record.Source="Example 12347 1.0 2026-12-08T08-00Z old.zip";Data.Save(m.DbFile,state);
            var p=m.Preview(Zip("Example 12347 2.0 2026-12-08T09-00Z next.zip",new(){["pakchunk919-Third_P.pak"]=File.ReadAllBytes(samplePak)}));Assert(p.Errors.Any(x=>x.Contains("多个可能")),"多重匹配未阻止");
            p=m.Preview(another,state.Mods[0].Id);Assert(p.Errors.Count>0,"允许更新目标抢占另一个模组身份");
        });
        Test("已卸载旧记录被新版替换且版本降低给出提示",()=>
        {
            var m=new Manager(NewGame("update-inactive"),app);var first=Zip("Example 12348 2.0 2026-12-08T08-00Z old.zip",new(){["pakchunk920-BackupOld_P.pak"]=File.ReadAllBytes(samplePak)});m.Install(m.Preview(first));m.Uninstall(m.Scan().Mods.Single());
            var next=Zip("Example 12348 1.0 2026-12-08T09-00Z next.zip",new(){["pakchunk921-BackupNew_P.pak"]=File.ReadAllBytes(samplePak)});var p=m.Preview(next);Assert(p.UpdateTargetId.Length>0&&p.Warnings.Any(x=>x.Contains("降级")),"降级及恢复记录未识别");m.Install(p);Assert(m.Store.Mods.Count==1&&m.Store.Mods.Single().Active,"旧恢复记录重复保留");
        });
        Test("分组件更名更新PAK保留同一模组主脚本和共享加载器",()=>
        {
            var m=new Manager(NewGame("update-split"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            m.Install(m.Preview(Zip("steel-script.zip",new(){["OfficersAsHardAsSteel/Scripts/main.lua"]=Bytes("print('fixture')")})));var old=Pak("pakchunk930-OfficersAsHardAsSteel_P.pak","[Global]\nPlayerHealth=500\n");m.Install(m.Preview(old));var newer=Pak("pakchunk931-OfficersAsHardAsSteel_P.pak","[Global]\nPlayerHealth=600\n");m.Install(m.Preview(newer));
            Assert(m.Store.Mods.Count==1&&File.Exists(m.GamePath(Catalog.ModsRoot+"OfficersAsHardAsSteel/Scripts/main.lua"))&&!File.Exists(m.GamePath(Catalog.PakRoot+Path.GetFileName(old)))&&m.Game().HasUE4SS,"组件更新误删主脚本或保留旧版PAK");
        });
        Test("指定整体更新可移除旧脚本并清理启用列表",()=>
        {
            var m=new Manager(NewGame("update-kind"),app);var dll=m.GamePath(Catalog.WinRoot+"ue4ss/UE4SS.dll");Directory.CreateDirectory(Path.GetDirectoryName(dll)!);File.WriteAllText(dll,"fixture");File.WriteAllText(m.GamePath(Catalog.WinRoot+"dwmapi.dll"),"fixture");
            m.Install(m.Preview(Zip("oldscript.zip",new(){["OldKind/Scripts/main.lua"]=Bytes("print('fixture')")})));var old=m.Scan().Mods.Single();m.Install(m.Preview(samplePak,old.Record.Id));Assert(!Data.Files(m.GamePath(Catalog.ModsRoot+"OldKind")).Any()&&!File.ReadAllText(m.GamePath(Catalog.ModsRoot+"mods.txt")).Contains("OldKind")&&m.Store.Mods.Single().Scripts.Count==0&&m.Game().HasUE4SS,"整体替换未清理旧脚本或误删加载器");
        });
        Test("运行文件识别只作用于脚本日志及DragRevive按键临时记录",()=>
        {
            foreach(var name in new[]{"DragRevive/dr_log.txt","DragRevive/input_removed_chem.txt","DragRevive/input_removed_pistol.txt","Other/Logs/session.log","Other/log.txt"})Assert(RuntimeFiles.IsVolatile(Catalog.ModsRoot+name),"未识别运行文件："+name);
            foreach(var name in new[]{"DragRevive/config.ini","DragRevive/settings.json","DragRevive/Scripts/main.lua","DragRevive/Scripts/dr_log.txt","DragRevive/README.txt","Other/input_removed_chem.txt","DragRevive/dlls/main.dll"})Assert(!RuntimeFiles.IsVolatile(Catalog.ModsRoot+name),"误忽略代码或配置："+name);
            Assert(!RuntimeFiles.IsVolatile(Catalog.WinRoot+"ue4ss/UE4SS.log")&&!RuntimeFiles.IsVolatile(Catalog.PakRoot+"something_log.txt"),"运行文件范围越出独立模组");
        });
        Test("旧版日志变化及临时记录消失不再显示损坏且扫描不写数据库",()=>
        {
            var m=LegacyRuntimeGame("runtime-scan");var before=File.ReadAllText(m.DbFile);File.AppendAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt"),"fresh");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));var scan=m.Scan();Assert(scan.Mods.Single().Status=="已管理"&&!scan.Mods.Single().Warnings.Any(x=>x.Contains("缺失")||x.Contains("外部修改")),"运行变化误报损坏");Assert(File.ReadAllText(m.DbFile)==before,"扫描修改了用户数据库");
        });
        Test("日志变化后批量实测可完成且继续写日志不使实测失效",()=>
        {
            var m=LegacyRuntimeGame("runtime-tested");m.Install(m.Preview(samplePak));var views=m.Scan().Mods;File.AppendAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt"),"fresh");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));m.MarkTestedBatch(views,"100");File.AppendAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt"),"another session");Assert(m.Scan().Mods.All(v=>v.Compatibility=="当前 Build 已实测"),"日志变化阻止批量实测或导致已实测失效");
        });
        Test("批量卸载备份最新日志而不恢复已消失的临时输入记录",()=>
        {
            var m=LegacyRuntimeGame("runtime-uninstall");m.Install(m.Preview(samplePak));var logPath=m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt");File.WriteAllText(logPath,"latest session log");var journal=m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt");File.Delete(journal);var result=m.UninstallBatch(m.Scan().Mods,"100");Assert(result.Kept.Count==2&&!File.Exists(logPath),"批量卸载被日志阻止");var saved=m.Store.Mods.Single(x=>x.Scripts.Contains("DragRevive"));Assert(!saved.Files.Any(f=>f.Path.EndsWith("input_removed_chem.txt")),"保存了不存在的临时输入记录");m.Restore(saved);Assert(File.ReadAllText(logPath)=="latest session log"&&!File.Exists(journal),"没有恢复最新日志或恢复了过期输入记录");
        });
        Test("永久删除允许运行文件变化而核心文件改动仍整批阻止",()=>
        {
            var m=LegacyRuntimeGame("runtime-delete");File.WriteAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt"),"fresh");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));m.DeletePermanentlyBatch(m.Scan().Mods,"100");Assert(m.Store.Mods.Count==0&&!Data.Files(m.GamePath(Catalog.ModsRoot+"DragRevive")).Any(),"运行变化阻止永久删除");
            foreach(var name in new[]{"Scripts/main.lua","Scripts/helper.lua","config.ini"})
            {
                var n=LegacyRuntimeGame("runtime-core-"+Data.Id(name));n.Install(n.Preview(samplePak));var before=File.ReadAllText(n.DbFile);File.AppendAllText(n.GamePath(Catalog.ModsRoot+"DragRevive/"+name),"user modified");var views=n.Scan().Mods;Reject(()=>n.MarkTestedBatch(views,"100"),"核心改动批量实测");Reject(()=>n.UninstallBatch(views,"100"),"核心改动批量卸载");Reject(()=>n.DeletePermanentlyBatch(views,"100"),"核心改动永久删除");Assert(File.ReadAllText(n.DbFile)==before&&File.ReadAllText(n.GamePath(Catalog.ModsRoot+"DragRevive/"+name)).EndsWith("user modified"),"核心文件保护或批量原子性失效");
            }
        });
        Test("卸载中断回滚恢复最新日志及原有数据库",()=>
        {
            var m=LegacyRuntimeGame("runtime-rollback");var path=m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt");File.WriteAllText(path,"latest for rollback");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));var before=File.ReadAllText(m.DbFile);m.FailAfterChangesForTest=2;Reject(()=>m.UninstallBatch(m.Scan().Mods,"100"),"运行数据卸载中断");Assert(File.ReadAllText(path)=="latest for rollback"&&File.ReadAllText(m.DbFile)==before&&!File.Exists(m.JournalFile),"回滚未恢复最新运行数据和原数据库");
        });
        Test("更新保留同名脚本最新日志且不重新部署包内旧日志和输入记录",()=>
        {
            var m=LegacyRuntimeGame("runtime-update");var archive=Zip("DragRevive-new.zip",new(){["DragRevive/Scripts/main.lua"]=Bytes("print('new')"),["DragRevive/config.ini"]=Bytes("[Config]\nHealth=200"),["DragRevive/dr_log.txt"]=Bytes("stale packaged log"),["DragRevive/input_removed_chem.txt"]=Bytes("stale input journal")});var p=m.Preview(archive);Assert(!p.Payload.Keys.Any(RuntimeFiles.IsVolatile),"包内运行数据被部署");var logPath=m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt");File.WriteAllText(logPath,"keep latest log");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));m.Install(p);Assert(File.ReadAllText(logPath)=="keep latest log"&&!File.Exists(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"))&&File.ReadAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/Scripts/main.lua")).Contains("new"),"更新丢失日志或重建过期输入记录");
        });
        Test("更名更新运行文件与同步操作不被已消失临时文件阻止",()=>
        {
            var m=LegacyRuntimeGame("runtime-sync");File.Delete(m.GamePath(Catalog.ModsRoot+"DragRevive/input_removed_chem.txt"));File.WriteAllText(m.GamePath(Catalog.ModsRoot+"DragRevive/dr_log.txt"),"fresh");m.SyncCurrent(m.Scan().Mods.Single());Assert(!m.Store.Mods.Single().Files.Any(f=>f.Path.EndsWith("input_removed_chem.txt")),"同步仍保留缺失临时记录");var old=m.Scan().Mods.Single();var p=m.Preview(Zip("renamed.zip",new(){["NewDrag/Scripts/main.lua"]=Bytes("print('new')")}),old.Record.Id);m.Install(p);Assert(!Data.Files(m.GamePath(Catalog.ModsRoot+"DragRevive")).Any()&&File.Exists(m.GamePath(Catalog.ModsRoot+"NewDrag/Scripts/main.lua")),"更名更新未处理旧运行数据");
        });
        File.WriteAllText(Path.Combine(root,"test-report.txt"),string.Join("\r\n",log)+"\r\n\r\n"+(allPassed?"ALL PASSED":"FAILURES FOUND"));return allPassed;
    }
}
