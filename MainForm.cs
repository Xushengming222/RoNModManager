using System.Diagnostics;
using System.Text;

namespace RoNModManager;

public class MainForm : Form
{
    static readonly Color Navy=Color.FromArgb(21,34,45), Teal=Color.FromArgb(19,106,93), Paper=Color.FromArgb(244,247,248), Ink=Color.FromArgb(33,48,61), Muted=Color.FromArgb(103,119,131);
    readonly TextBox gamePath=new(){ReadOnly=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.FixedSingle};
    readonly DataGridView grid=new(){Dock=DockStyle.Fill,ReadOnly=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White,BorderStyle=BorderStyle.None};
    readonly TextBox detail=new(){Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,BackColor=Color.White};
    readonly Label status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Muted,Text="准备就绪"};
    readonly Label buildValue=new(),countValue=new(),loaderValue=new();
    readonly Label selectionCount=new(){AutoSize=true,ForeColor=Muted,Padding=new Padding(6,8,0,0)};
    readonly List<Button> actionButtons=[];
    readonly List<string> logs=[];
    readonly string appDir=AppContext.BaseDirectory;
    ScanResult? scan;
    Manager? manager;
    UiOperationState? operations;
    bool busy=>operations?.IsBusy??false;
    readonly ProgressBar workIndicator=new(){Dock=DockStyle.Fill,Style=ProgressBarStyle.Marquee,MarqueeAnimationSpeed=35,Visible=false};
    string initialPath;
    string view="mods";
    readonly SplitContainer split=new(){Dock=DockStyle.Fill,FixedPanel=FixedPanel.Panel2,SplitterWidth=12,BackColor=Paper};
    readonly Panel content=new(){Dock=DockStyle.Fill,BackColor=Color.White};
    readonly TextBox report=new(){Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,BackColor=Color.White};

    public MainForm(string? root)
    {
        AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
        Text="严阵以待 · 模组管家 v1.4.0";Font=new Font("Microsoft YaHei UI",10);ForeColor=Ink;BackColor=Paper;
        MinimumSize=new Size(1150,720);Size=new Size(1390,850);StartPosition=FormStartPosition.CenterScreen;
        initialPath=root??Manager.DiscoverGames().FirstOrDefault()??"";
        var shell=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Paper,Margin=Padding.Empty};
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,210));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(shell);
        var sidebar=new Panel {Dock=DockStyle.Fill,BackColor=Navy,Margin=Padding.Empty,Padding=new Padding(22,28,18,20)};shell.Controls.Add(sidebar,0,0);
        var brand=new Label {Text="RON / MODS",ForeColor=Color.White,Font=new Font(Font.FontFamily,17,FontStyle.Bold),Dock=DockStyle.Top,Height=45};sidebar.Controls.Add(brand);
        var nav=new FlowLayoutPanel {FlowDirection=FlowDirection.TopDown,WrapContents=false,Dock=DockStyle.Fill,Padding=new Padding(0,22,0,0)};
        sidebar.Controls.Add(nav);nav.BringToFront();brand.BringToFront();nav.Top=80;
        foreach(var pair in new[]{("模组库","mods"),("冲突与适配","conflicts"),("操作记录","logs"),("使用说明","help")})
        {var mode=pair.Item2;var btn=new Button{Text=pair.Item1,Width=168,Height=45,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Navy,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,8,0,0)};btn.FlatAppearance.BorderSize=0;btn.Click+=(_,_)=>SetView(mode);nav.Controls.Add(btn);}
        var dropHint=new Label{Text="拖入模组文件或文件夹\n压缩包 / PAK / UE4SS",ForeColor=Color.White,BackColor=Teal,Width=168,Height=76,Padding=new Padding(8),Margin=new Padding(0,24,0,0)};nav.Controls.Add(dropHint);
        var local=new Label{Text="本地文件管理\n不上传模组或个人文件\n\nv1.4.0 · 普通权限",ForeColor=Color.FromArgb(163,184,194),Dock=DockStyle.Bottom,Height=105,Font=new Font(Font.FontFamily,9)};sidebar.Controls.Add(local);local.BringToFront();
        var main=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,Padding=new Padding(26,20,26,12)};shell.Controls.Add(main,1,0);
        foreach(var h in new[]{76f,44f,96f,52f,42f,42f})main.RowStyles.Add(new RowStyle(SizeType.Absolute,h));main.RowStyles.Add(new RowStyle(SizeType.Percent,100));main.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        var heading=new Panel{Dock=DockStyle.Fill};heading.Controls.Add(new Label{Text="你的模组，一处管理。",Font=new Font(Font.FontFamily,20,FontStyle.Bold),AutoSize=true,Location=new Point(0,0)});heading.Controls.Add(new Label{Text="拖入压缩包、文件夹或文件 · 自动分配 Paks 与 UE4SS · 安装前核对",AutoSize=true,ForeColor=Muted,Location=new Point(2,45)});main.Controls.Add(heading,0,0);
        var pathRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,Margin=Padding.Empty};pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,92));pathRow.Controls.Add(gamePath,0,0);
        var choose=Button("选择游戏",()=>ChooseGame());var refresh=Button("重新扫描",async()=>await RefreshScan());pathRow.Controls.Add(choose,1,0);pathRow.Controls.Add(refresh,2,0);main.Controls.Add(pathRow,0,1);
        var cards=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,Margin=new Padding(0,10,0,8)};for(var i=0;i<3;i++)cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.333f));
        cards.Controls.Add(Card("游戏版本 · Steam Build",buildValue),0,0);cards.Controls.Add(Card("已安装模组 / 保留恢复副本",countValue),1,0);cards.Controls.Add(Card("UE4SS 加载器",loaderValue),2,0);main.Controls.Add(cards,0,2);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Padding=new Padding(0,6,0,0)};
        var install=Button("＋ 安装文件",async()=>await InstallPackages(),true);install.Width=142;actions.Controls.Add(install);
        var uninstall=Button("批量卸载所选",async()=>await UninstallSelected());uninstall.Width=136;actions.Controls.Add(uninstall);
        var permanent=Button("永久删除所选",async()=>await DeletePermanentlySelected());permanent.Width=136;permanent.BackColor=Color.FromArgb(164,48,43);permanent.ForeColor=Color.White;actions.Controls.Add(permanent);
        var restore=Button("恢复单项",async()=>await RestoreSelected());restore.Width=106;actions.Controls.Add(restore);
        var patch=Button("重建兼容补丁",async()=>await RebuildPatch());patch.Width=132;actions.Controls.Add(patch);
        var recover=Button("恢复中断操作",async()=>{if(manager!=null)await Work(()=>{manager.Recover();return true;},"恢复完成");});recover.Width=132;actions.Controls.Add(recover);main.Controls.Add(actions,0,3);
        var secondary=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        var tested=Button("批量确认已实测",async()=>await MarkTested());tested.Width=168;tested.Height=32;secondary.Controls.Add(tested);
        var source=Button("打开作者页面",()=>OpenSource());source.Width=126;source.Height=32;secondary.Controls.Add(source);
        var backup=Button("打开备份目录",()=>OpenBackups());backup.Width=126;backup.Height=32;secondary.Controls.Add(backup);main.Controls.Add(secondary,0,4);
        var sync=Button("同步外部文件改动",async()=>await SyncSelected());sync.Width=156;sync.Height=32;secondary.Controls.Add(sync);
        var update=Button("更新单项",()=>{});update.Width=110;update.Height=32;secondary.Controls.Add(update);
        var updateMenu=new ContextMenuStrip();updateMenu.Items.Add("从压缩包或文件更新",null,async(_,_)=>await UpdateSelected(false));updateMenu.Items.Add("从已解压文件夹更新",null,async(_,_)=>await UpdateSelected(true));update.ContextMenuStrip=updateMenu;update.Click+=(_,_)=>updateMenu.Show(update,new Point(0,update.Height));Disposed+=(_,_)=>updateMenu.Dispose();
        var selectionBar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        selectionBar.Controls.Add(Button("全选已安装",()=>SelectInstalled()));selectionBar.Controls.Add(Button("全选全部",()=>SelectAllMods()));selectionBar.Controls.Add(Button("清空选择",()=>ClearChosen()));
        var rename=Button("中文名称/用途",async()=>await EditChineseName());rename.Width=140;selectionBar.Controls.Add(rename);selectionBar.Controls.Add(selectionCount);main.Controls.Add(selectionBar,0,5);
        grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(233,239,242),ForeColor=Muted,Font=new Font(Font.FontFamily,9,FontStyle.Bold),SelectionBackColor=Color.FromArgb(233,239,242)};
        grid.ColumnHeadersHeight=40;grid.RowTemplate.Height=38;grid.DefaultCellStyle=new DataGridViewCellStyle{SelectionBackColor=Color.FromArgb(222,240,235),SelectionForeColor=Ink,Padding=new Padding(7,0,3,0)};grid.GridColor=Color.FromArgb(235,239,241);grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="Pick",HeaderText="选择",AutoSizeMode=DataGridViewAutoSizeColumnMode.None,Width=56,SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Name",HeaderText="中文名称",FillWeight=27,ReadOnly=true});grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Original",HeaderText="原名",FillWeight=23,ReadOnly=true});grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Version",HeaderText="版本",FillWeight=10,ReadOnly=true});grid.Columns.Add(new DataGridViewTextBoxColumn{Name="State",HeaderText="状态",FillWeight=18,ReadOnly=true});grid.Columns.Add(new DataGridViewTextBoxColumn{Name="Compatibility",HeaderText="适配判断",FillWeight=22,ReadOnly=true});
        grid.CurrentCellDirtyStateChanged+=(_,_)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        grid.CellValueChanged+=(_,_)=>ShowSelection();grid.SelectionChanged+=(_,_)=>ShowSelection();
        grid.KeyDown+=(_,e)=>{if(e.Control&&e.KeyCode==Keys.A){SelectInstalled();e.SuppressKeyPress=true;}else if(e.KeyCode==Keys.Escape){ClearChosen();e.SuppressKeyPress=true;}};
        split.Panel1.Controls.Add(grid);split.Panel2.Padding=new Padding(15);split.Panel2.BackColor=Color.White;split.Panel2.Controls.Add(detail);content.Controls.Add(split);main.Controls.Add(content,0,6);
        var statusRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty};statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,115));statusRow.Controls.Add(status,0,0);workIndicator.Margin=new Padding(6,8,0,8);statusRow.Controls.Add(workIndicator,1,0);main.Controls.Add(statusRow,0,7);
        operations=new UiOperationState(this,actionButtons,workIndicator,report,split);
        Activated+=(_,_)=>operations.ResetIfIdle();
        gamePath.Text=initialPath;Shown+=async(_,_)=>
        {
            var area=Screen.FromControl(this).WorkingArea;
            MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width-24),Math.Min(MinimumSize.Height,area.Height-24));
            Size=new Size(Math.Min(Width,area.Width-24),Math.Min(Height,area.Height-24));
            Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
            split.SplitterDistance=Math.Max(split.Panel1MinSize,Math.Min(split.Width-split.Panel2MinSize-split.SplitterWidth,split.Width-(int)(310*DeviceDpi/96f)));
            if(initialPath!="")await RefreshScan();else status.Text="请先选择游戏目录。";
        };
        DropSupport.Attach(this,()=>!busy,async files=>await ImportFiles(files),n=>status.Text="松开鼠标导入 "+n+" 个文件或文件夹；先预览，再安装。");
        FormClosing+=(_,e)=>{if(busy){e.Cancel=true;MessageBox.Show(this,"正在完成文件操作，请等待完成后关闭。","正在操作");}};
    }
    Button Button(string text,Action action,bool primary=false)
    {
        var b=new Button{Text=text,Height=35,Width=104,MinimumSize=new Size(96,32),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(7,0,7,0),FlatStyle=FlatStyle.Flat,BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Ink,Margin=new Padding(0,0,8,0),Cursor=Cursors.Hand};b.FlatAppearance.BorderColor=Color.FromArgb(211,221,227);b.Click+=(_,_)=>{if(!busy)action();};actionButtons.Add(b);return b;
    }
    Panel Card(string title,Label value)
    {
        var p=new Panel{Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(14,9,10,7),Margin=new Padding(0,0,10,0)};
        var label=new Label{Text=title,ForeColor=Muted,Dock=DockStyle.Top,Height=23,Font=new Font(Font.FontFamily,9)};
        value.Text="—";value.Font=new Font(Font.FontFamily,17,FontStyle.Bold);value.Dock=DockStyle.Fill;p.Controls.Add(value);p.Controls.Add(label);return p;
    }
    void ChooseGame()
    {
        using var dialog=new FolderBrowserDialog{Description="选择游戏根目录（包含 ReadyOrNot 文件夹）",UseDescriptionForTitle=true,InitialDirectory=gamePath.Text};
        if(dialog.ShowDialog(this)==DialogResult.OK){gamePath.Text=dialog.SelectedPath;_ = RefreshScan();}
    }
    async Task RefreshScan()
    {
        if(busy)return;
        await Work(()=>{manager=new Manager(gamePath.Text,appDir);manager.Log=Log;return manager.Scan();},"扫描完成",result=>Bind(result),false);
    }
    async Task Work<T>(Func<T> action,string success,Action<T>? done=null,bool rescan=true)
    {
        if(operations==null||!operations.TryBegin(out var scope))return;
        status.Text="正在处理，请稍候…";Exception? failure=null;
        try
        {
            var result=await Task.Run(action);done?.Invoke(result);Log(success);
            if(rescan&&manager!=null)Bind(await Task.Run(manager.Scan));status.Text=success+" · 不会自动启动游戏";
        }
        catch(OperationCanceledException){Log("操作已取消");status.Text="操作已取消";}
        catch(Exception e){Log("未完成："+e.Message);status.Text="操作未完成："+e.Message.Split('\n')[0];failure=e;}
        finally{scope?.Dispose();}
        // End the work state before opening a dialog that waits for user input.
        if(failure!=null)MessageBox.Show(this,failure.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    void Log(string message)
    {
        if(InvokeRequired){BeginInvoke(()=>Log(message));return;}logs.Add(DateTime.Now.ToString("HH:mm:ss")+"  "+message);if(view=="logs")report.Text=string.Join(Environment.NewLine,logs);
    }
    void Bind(ScanResult result)
    {
        scan=result;buildValue.Text=result.Game.Build;countValue.Text=result.Mods.Count(x=>x.Record.Active)+" / "+result.Mods.Count(x=>!x.Record.Active);loaderValue.Text=result.Game.HasUE4SS?"已安装":result.Game.FlatUE4SS?"旧布局 · 需迁移":"未安装";
        grid.Rows.Clear();foreach(var m in result.Mods.OrderByDescending(x=>x.Record.Active).ThenBy(x=>x.Record.Name))
        {var label=manager?.GetLabel(m.Record)??ChineseNames.Lookup(m.Record);var i=grid.Rows.Add(false,label.ChineseName,m.Record.Name,m.Record.Version,m.Status,m.Compatibility);grid.Rows[i].Tag=m;grid.Rows[i].Cells["Name"].ToolTipText=label.Description;grid.Rows[i].Cells["Compatibility"].Style.ForeColor=m.Compatibility.StartsWith("已知不匹配")?Color.FromArgb(175,61,45):m.Compatibility.Contains("匹配")||m.Compatibility.Contains("实测")?Teal:Muted;}
        grid.ClearSelection();SetView(view);ShowSelection();
    }
    List<ModView> Chosen
    {
        get
        {
            var checkedRows=grid.Rows.Cast<DataGridViewRow>().Where(r=>r.Cells["Pick"].Value is true).ToList();
            return (checkedRows.Count>0?checkedRows:grid.SelectedRows.Cast<DataGridViewRow>()).Select(r=>r.Tag).OfType<ModView>().ToList();
        }
    }
    ModView? Selected=>Chosen.FirstOrDefault();
    void SelectInstalled(){foreach(DataGridViewRow row in grid.Rows)row.Cells["Pick"].Value=row.Tag is ModView m&&m.Record.Active;grid.ClearSelection();ShowSelection();}
    void SelectAllMods(){foreach(DataGridViewRow row in grid.Rows)row.Cells["Pick"].Value=row.Tag is ModView;grid.ClearSelection();ShowSelection();}
    void ClearChosen(){foreach(DataGridViewRow row in grid.Rows)row.Cells["Pick"].Value=false;grid.ClearSelection();ShowSelection();}
    void ShowSelection()
    {
        var chosen=Chosen;selectionCount.Text="已选择 "+chosen.Count+" 项 · 勾选，或 Ctrl / Shift 多选";
        if(chosen.Count>1){detail.Text="已选择 "+chosen.Count+" 个模组\r\n\r\n可一次确认已实测或一次卸载。\r\n整批预检通过后才会统一执行。\r\n\r\n"+string.Join("\r\n\r\n",chosen.Select(x=>(manager?.GetLabel(x.Record)??ChineseNames.Lookup(x.Record)).ChineseName+"\r\n"+x.Compatibility));return;}
        var selected=chosen.FirstOrDefault();if(selected==null){detail.Text="勾选左侧模组，可批量确认实测或批量卸载。\r\n\r\n也支持 Ctrl / Shift 多选。\r\n\r\nZIP / 7Z / RAR 可直接拖到窗口任意区域，无需填写路径。";return;}
        var m=selected.Record;
        var label=manager?.GetLabel(m)??ChineseNames.Lookup(m);
        detail.Text=label.ChineseName+"\r\n原名："+m.Name+"\r\n\r\n用途\r\n"+label.Description+"\r\n\r\n"+selected.Compatibility+"\r\n"+selected.Evidence.Replace("\n","\r\n")+"\r\n\r\n来源："+(string.IsNullOrEmpty(m.Source)?"手动安装 / 未记录":m.Source)+"\r\n\r\n卸载策略\r\n"+(selected.Compatibility.StartsWith("已知不匹配")?"直接删除，不保留本工具的恢复副本。":"保留备份，可恢复。信息不足时也保留。")+"\r\n\r\n文件（"+m.Files.Count+"）\r\n"+string.Join("\r\n",m.Files.Take(120).Select(x=>x.Path));
    }
    void SetView(string mode)
    {
        operations?.ResetIfIdle();
        view=mode;if(mode=="mods"){content.Controls.Clear();content.Controls.Add(split);return;}
        content.Controls.Clear();var panel=new Panel{Dock=DockStyle.Fill,Padding=new Padding(18),BackColor=Color.White};panel.Controls.Add(report);content.Controls.Add(panel);
        if(mode=="conflicts")report.Text="冲突与适配检查\r\n\r\n"+(scan==null?"请先扫描游戏。":string.Join("\r\n\r\n",scan.Notices.Concat(scan.Conflicts.Count>0?scan.Conflicts:["未检测到 PAK 同路径资源覆盖。检查不完整时请查看单个模组的警告。"])))+"\r\n\r\n同路径覆盖表示文件会相互取代，不一定造成崩溃。脚本运行时逻辑冲突无法仅靠路径扫描完整识别。";
        if(mode=="logs")report.Text=logs.Count==0?"本次打开后还没有操作。":string.Join("\r\n",logs);
        if(mode=="help")report.Text=HelpText;
        if(mode=="help")report.Text+="\r\n\r\n批量与中文功能\r\n\r\n勾选左侧复选框，或 Ctrl / Shift 多选；Ctrl+A / 全选已安装会选中全部已安装模组，Esc / 清空选择取消选择。\r\n批量确认实测、批量卸载各只需一次确认。一次卸载可同时选择兼容补丁与源模组；未选中的依赖仍会阻止卸载。整批预检通过后执行，失败时整批恢复。\r\n压缩包、PAK 和已解压模组文件夹可从资源管理器直接拖到窗口任意区域，多项自动排队，先预览再安装。UE4SS 建议拖入含 Scripts/main.lua 的完整模组文件夹；单独文件只导入自身，无法判断位置时会提示改拖文件夹。\r\n中文名称列提供已收录模组的中文名，详情显示用途；原名和实际文件名保留。未收录模组可用“中文名称/用途”添加自己的备注，存储在游戏的管理数据库中。\r\n\r\nv1.2 永久删除\r\n\r\n勾选单项或多项后，点击红色“永久删除所选”。无论是否适配，均不保留管家的恢复记录，不进入回收站，完成后不能从管家恢复。\r\n已安装项会移除模组文件；已卸载项只清理恢复副本，不影响后来装到同一路径的新文件。下载原包及其他位置的备份不受影响；其他模组仍引用的共享数据会保留。\r\n“全选全部”包含已安装项与已卸载副本。";
    }
    async Task InstallPackages()
    {
        if(manager==null){MessageBox.Show(this,"请先选择并扫描游戏目录。");return;}
        using var picker=new OpenFileDialog{Title="选择模组压缩包或文件",Filter="模组文件|*.zip;*.rar;*.7z;*.pak;*.lua;*.dll;*.ini;*.json;*.txt|所有文件|*.*",Multiselect=true};if(picker.ShowDialog(this)!=DialogResult.OK)return;
        await ImportFiles(picker.FileNames);
    }
    async Task UpdateSelected(bool folder)
    {
        if(manager==null)return;var chosen=Chosen;
        if(chosen.Count!=1||chosen[0].Record.Runtime){MessageBox.Show(this,"请只选中一个需要更新的模组；共享加载器不能在此更新。");return;}
        string path;
        if(folder){using var picker=new FolderBrowserDialog{Description="选择该模组的完整新版文件夹",UseDescriptionForTitle=true};if(picker.ShowDialog(this)!=DialogResult.OK)return;path=picker.SelectedPath;}
        else{using var picker=new OpenFileDialog{Title="选择该模组的完整新版压缩包或文件",Filter="模组文件|*.zip;*.rar;*.7z;*.pak;*.lua|所有文件|*.*"};if(picker.ShowDialog(this)!=DialogResult.OK)return;path=picker.FileName;}
        await ImportFiles([path],chosen[0].Record.Id);
    }
    async Task ImportFiles(IEnumerable<string> paths,string? updateTarget=null)
    {
        if(manager==null){MessageBox.Show(this,"请先选择并扫描游戏目录，再拖入模组文件或文件夹。");return;}
        foreach(var file in paths)
        {
            PackagePlan? plan=null;await Work(()=>manager.Preview(file,updateTarget),"安装预览已生成",p=>plan=p,false);if(plan==null)continue;
            try
            {
                using var preview=new PreviewDialog(plan,manager.GetLabel(plan.Mod));if(preview.ShowDialog(this)!=DialogResult.OK)continue;
                await Work(()=>{manager.Install(plan);return true;},"安装完成："+plan.Mod.Name);
            }
            finally {try{Archives.Cleanup(plan.Temp,Path.Combine(appDir,"data","staging"));}catch(Exception e){Log("临时文件未清理："+e.Message);}}
        }
    }
    async Task UninstallSelected()
    {
        if(manager==null)return;var chosen=Chosen.Where(x=>x.Record.Active).ToList();
        if(chosen.Count==0){MessageBox.Show(this,"请先勾选要卸载的已安装模组。");return;}
        var build=scan?.Game.Build??manager.Game().Build;
        var delete=chosen.Where(x=>manager.ShouldDiscard(x.Record)).ToList();var keep=chosen.Except(delete).ToList();
        var text="本次卸载 "+chosen.Count+" 项 · 当前游戏 Build "+build+"\r\n\r\n";
        text+="保留备份，可恢复（"+keep.Count+" 项）\r\n"+string.Join("\r\n",keep.Select(x=>"  "+manager.GetLabel(x.Record).ChineseName));
        text+="\r\n\r\n声明不匹配，直接删除且不可恢复（"+delete.Count+" 项）\r\n"+string.Join("\r\n",delete.Select(x=>"  "+manager.GetLabel(x.Record).ChineseName));
        text+="\r\n\r\n整批预检通过后统一执行；失败会恢复整批文件。\r\n兼容补丁与其源模组可以一起勾选卸载。未选择的模组不会一并卸载。";
        using var dialog=new BatchDialog("批量卸载确认",text,"确认卸载 "+chosen.Count+" 项");if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        await Work(()=>manager.UninstallBatch(chosen,build),"批量卸载完成",result=>Log("保留备份 "+result.Kept.Count+" 项；直接删除 "+result.Deleted.Count+" 项"));
    }
    async Task RestoreSelected()
    {
        if(Chosen.Count!=1){MessageBox.Show(this,"恢复操作请选择一个模组。");return;}
        var selected=Selected;if(manager==null||selected==null||selected.Record.Active)return;
        if(MessageBox.Show(this,"恢复「"+selected.Record.Name+"」？恢复会检查文件占用，游戏更新后仍需重新核对适配。","恢复模组",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        await Work(()=>{manager.Restore(selected.Record);return true;},"模组已恢复");
    }
    async Task DeletePermanentlySelected()
    {
        if(manager==null)return;var chosen=Chosen;
        if(chosen.Count==0){MessageBox.Show(this,"请先勾选要永久删除的模组或恢复副本。");return;}
        var active=chosen.Count(x=>x.Record.Active);var backups=chosen.Count-active;var build=scan?.Game.Build??manager.Game().Build;
        var text="永久删除 "+chosen.Count+" 项（已安装 "+active+" 项，已卸载的恢复副本 "+backups+" 项）\r\n\r\n"+string.Join("\r\n",chosen.Select(x=>"  "+manager.GetLabel(x.Record).ChineseName+"（"+(x.Record.Active?"已安装":"恢复副本")+"）"));
        text+="\r\n\r\n无论是否适配当前游戏，均直接删除，不保留管家的恢复记录或独占恢复副本，不进入回收站。完成后不能从管家恢复。\r\n\r\n已安装项：删除对应模组文件；已卸载项：只删除管家里的恢复副本，不动后来安装的同名文件。\r\n下载目录中的原压缩包、其他位置的旧备份不会被删除。其他模组仍引用的共享数据会保留。\r\n\r\n整批预检通过后统一执行；未选中的依赖或被修改的文件会阻止操作。";
        using var dialog=new BatchDialog("永久删除确认 · 无法恢复",text,"永久删除 "+chosen.Count+" 项",true);if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        await Work(()=>manager.DeletePermanentlyBatch(chosen,build),"永久删除完成",result=>Log("已永久删除 "+result.Deleted.Count+" 项，未保留管家的恢复记录"));
    }
    async Task MarkTested()
    {
        if(manager==null)return;var chosen=Chosen.Where(x=>x.Record.Active).ToList();
        if(chosen.Count==0){MessageBox.Show(this,"请先勾选你已经实测正常的模组。");return;}
        var build=scan?.Game.Build??manager.Game().Build;
        var text="请确认已在 Build "+build+" 实际进入任务，且以下 "+chosen.Count+" 个模组功能正常：\r\n\r\n"+string.Join("\r\n",chosen.Select(x=>"  "+manager.GetLabel(x.Record).ChineseName+"（"+x.Record.Name+"）"))+"\r\n\r\n这是你的实测记录，不是软件自动测试结论。游戏 Build 或文件变化后记录失效。整批检查通过后一次保存。";
        using var dialog=new BatchDialog("批量确认已实测",text,"确认 "+chosen.Count+" 项已实测");if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        await Work(()=>{manager.MarkTestedBatch(chosen,build);return true;},"已批量记录 "+chosen.Count+" 项实测结果");
    }
    async Task EditChineseName()
    {
        if(manager==null)return;var chosen=Chosen;
        if(chosen.Count!=1){MessageBox.Show(this,"请选择一个模组设置中文名称和用途。");return;}
        var mod=chosen[0].Record;using var dialog=new NameDialog(mod,manager.GetLabel(mod));
        if(dialog.ShowDialog(this)==DialogResult.OK)await Work(()=>{manager.SetLabel(mod,dialog.ChineseName,dialog.Purpose);return true;},"中文名称与用途已保存");
    }
    async Task SyncSelected()
    {
        if(Chosen.Count!=1){MessageBox.Show(this,"同步文件改动请选择一个模组。");return;}
        var selected=Selected;if(manager==null||selected==null||!selected.Record.Active)return;
        if(MessageBox.Show(this,"将当前磁盘文件作为「"+selected.Record.Name+"」的新版本保存备份？\n\n仅在确认这些外部修改属于该模组时使用。同步后会清除旧实测结论，原始卸载恢复基线保留。","同步外部改动",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        await Work(()=>{manager.SyncCurrent(selected);return true;},"已同步当前文件，请重新核对适配");
    }
    async Task RebuildPatch()
    {
        if(manager==null)return;PackagePlan? plan=null;
        await Work(()=>manager.BuildCompatibilityPatch(),"兼容补丁已构建，等待安装",p=>plan=p,false);if(plan==null)return;
        try {using var preview=new PreviewDialog(plan,manager.GetLabel(plan.Mod));if(preview.ShowDialog(this)==DialogResult.OK)await Work(()=>{manager.Install(plan);return true;},"兼容补丁已安装，仍需游戏内验证");}
        finally {try{Archives.Cleanup(plan.Temp,Path.Combine(appDir,"data","staging"));}catch(Exception e){Log("临时文件未清理："+e.Message);}}
    }
    void OpenSource()
    {
        var selected=Selected;if(selected==null)return;
        var id=Catalog.Identify(selected.Record.Files.FirstOrDefault(x=>x.Path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase))?.Path.Split('/').Last()??selected.Record.Scripts.FirstOrDefault()??"").Nexus;
        if(id==0){MessageBox.Show(this,"没有记录此模组的作者页面。");return;}
        Process.Start(new ProcessStartInfo("https://www.nexusmods.com/readyornot/mods/"+id){UseShellExecute=true});
    }
    void OpenBackups()
    {
        if(manager==null)return;if(!Directory.Exists(manager.DataDir)){MessageBox.Show(this,"还没有操作备份。首次安装、卸载或标记实测时创建。");return;}
        Process.Start(new ProcessStartInfo("explorer.exe",manager.DataDir){UseShellExecute=true});
    }
    public const string HelpText="如何使用\r\n\r\n1. 选择包含 ReadyOrNot 文件夹的游戏根目录。软件自动读取 Steam appmanifest_1144200.acf 中的 Build ID；它比文件日期更可靠。程序资源版本仅供参考，不强行当作游戏版本。\r\n\r\n2. 安装压缩包：支持 ZIP、RAR、7Z、单个 PAK、已解压文件夹和可识别目录中的脚本文件，可多选。UE4SS 建议拖入含 Scripts/main.lua 的完整模组文件夹；单文件只导入自身。可以直接拖入软件，先看预览，再确认安装。本工具不执行包内 CMD / PS1 / EXE 安装器；只部署识别出的标准 PAK / UE4SS 文件。自定义安装步骤可能需要按作者说明完成。\r\n\r\n3. 卸载规则：Build 声明匹配或你标记已实测时保留恢复副本；明确声明不匹配时直接删除，不保留本工具的恢复记录。信息不足时也保留备份。直接删除会清理本工具中不再被引用的副本，不会清理你在其他地方保存的下载包或旧备份。\r\n\r\n4. 同名旧模组会接管管理，卸载后不会遗留一个仍启用的旧版。发现文件被外部改动时停止，避免覆盖你的修改。卸载后的模组可选中后恢复；直接删除的不能从软件恢复。\r\n\r\n5. 版本判断：模组版本不等于游戏版本。只有作者在包内 Build JSON / ronmod.json 声明，或你记录的实测，才能给出相应结论。“声明匹配”不等于经过运行测试；作者声明未列出的 Build 按不匹配处理。没有信息就显示信息不足。\r\n\r\n6. 冲突检查：读取 PAK 内部路径，找出互相覆盖的资产/INI。Lua 逻辑冲突、地图硬编码和运行时错误无法完整静态判断。请实际进入任务验证。\r\n\r\n7. 更新：导入新版时，会按已知模组身份、Nexus 下载编号或 ronmod.json 的 modId 识别旧版；确认后替换并清理旧文件。自动识别更新只替换本次导入的一类组件，保留另一类 PAK / 脚本组件。识别不出或存在多个候选时，只选中目标，点“更新单项”，提供完整更新包或文件夹，将替换整个所选模组。更新后需重新实测，失败恢复原状；不会自动联网下载。现有 UE4SS 不会被整合包覆盖；本版不自动升级共享加载器。\r\n\r\n8. “重建兼容补丁”只针对 No Crack + NoTraps + OfficersAsHardAsSteel 三个指定包。更新任一包后应重建。修改现有血量键为500，关闭陷阱配置，仍需验证。\r\n\r\n9. 管理数据在游戏根目录 RoNModManagerData。请不要删除或单独编辑它；保留整个目录即可保留恢复能力。操作中断时点击恢复中断操作。旧的 ModInstallBackups 是此前手动安装的备份，本工具不会清理。\r\n\r\n10. 软件不会自动启动游戏、下载模组、访问账号或上传文件。作者页面按钮只打开浏览器。\r\n\r\n运行环境：Windows 10/11 x64，.NET Desktop Runtime 10。当前电脑已具备。\r\n第三方 PAK 工具 repak 随包提供，许可证见 tools 目录。";
}

public class PreviewDialog : Form
{
    public PreviewDialog(PackagePlan p,ModLabel? label=null)
    {
        AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
        Text="安装前检查 · "+p.Mod.Name;Size=new Size(880,720);MinimumSize=new Size(700,500);StartPosition=FormStartPosition.CenterParent;Font=new Font("Microsoft YaHei UI",10);BackColor=Color.White;
        var body=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Both,WordWrap=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=Color.White,Margin=new Padding(20)};
        label??=ChineseNames.Lookup(p.Mod);
        var sections=new List<string>{label.ChineseName+"  /  模组版本 "+p.Mod.Version+"\r\n原名："+p.Mod.Name+"\r\n用途："+label.Description,"适配判断："+p.Compatibility+"\r\n"+p.Evidence,"将部署 "+p.Payload.Count+" 个模组文件\r\n"+string.Join("\r\n",p.Payload.Keys)};
        if(p.UpdateSummary.Length>0)sections.Insert(1,"更新替换\r\n"+p.UpdateSummary+"\r\n更新后需重新实测；执行失败会恢复原状。");
        if(p.RuntimePayload.Count>0)sections.Add("另检测到 "+p.RuntimePayload.Count+" 个共享加载器文件：已有完整 UE4SS 时跳过，首次安装时部署。");
        if(p.Errors.Count>0)sections.Add("禁止安装\r\n"+string.Join("\r\n",p.Errors));
        if(p.Warnings.Count>0)sections.Add("需要留意\r\n"+string.Join("\r\n",p.Warnings));
        if(p.Conflicts.Count>0)sections.Add("与已装模组的资源覆盖\r\n"+string.Join("\r\n\r\n",p.Conflicts));
        sections.Add("确认后才写入游戏。覆盖前备份；失败时恢复。仅靠静态扫描不能保证游戏内效果。");body.Text=string.Join("\r\n\r\n────────────────────\r\n\r\n",sections);
        var padding=new Panel{Dock=DockStyle.Fill,Padding=new Padding(22)};padding.Controls.Add(body);Controls.Add(padding);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=65,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12)};
        var okay=new Button{Text=p.Errors.Count>0?"存在阻止项":p.UpdateTargetId.Length>0?"确认替换更新":p.Conflicts.Count>0||p.Warnings.Count>0?"已阅读，确认安装":"确认安装",DialogResult=DialogResult.OK,Enabled=p.Errors.Count==0,Width=180,Height=36};var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Width=95,Height=36};buttons.Controls.Add(okay);buttons.Controls.Add(cancel);Controls.Add(buttons);CancelButton=cancel;
    }
}
