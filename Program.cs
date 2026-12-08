namespace RoNModManager;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--self-test")
        {
            var result=SelfTests.Run(args.Length>1?args[1]:Path.Combine(AppContext.BaseDirectory,"test-results"));
            Environment.ExitCode=result?0:1;return;
        }
        if(args.Length>1 && args[0]=="--scan")
        {
            try {var app=args.Length>3?args[3]:AppContext.BaseDirectory;var manager=new Manager(args[1],app);Data.Save(args.Length>2?args[2]:Path.Combine(app,"scan-report.json"),manager.Scan());}
            catch(Exception e){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"scan-error.txt"),e.ToString());Environment.ExitCode=1;}
            return;
        }
        if(args.Length>3 && args[0]=="--preview")
        {
            try
            {
                var manager=new Manager(args[2],AppContext.BaseDirectory);var p=manager.Preview(args[1]);
                Data.Save(args[3],new{p.Mod,p.Errors,p.Warnings,p.Compatibility,p.Evidence,Files=p.Payload.Keys,RuntimeFiles=p.RuntimePayload.Keys,Conflicts=p.Conflicts});
                Archives.Cleanup(p.Temp,Path.Combine(AppContext.BaseDirectory,"data","staging"));
                if(p.Errors.Count>0)Environment.ExitCode=2;
            }
            catch(Exception e){Data.Save(args[3],new{Error=e.ToString()});Environment.ExitCode=1;}
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.ThreadException+=(_,e)=>MessageBox.Show(e.Exception.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Error);
        try
        {
            if(NormalUserStartup.IsElevated())
            {
                if(NormalUserStartup.TryRelaunchStandard(args,out var error))return;
                MessageBox.Show("当前以管理员权限启动，Windows 会阻止从普通资源管理器拖入文件。\n\n请直接双击程序，以普通权限打开；如果设置了“始终以管理员身份运行”，请取消该程序的这个选项。\n\n自动切换未完成："+error,"请以普通权限打开",MessageBoxButtons.OK,MessageBoxIcon.Information);return;
            }
            Application.Run(new MainForm(args.Length>1&&args[0]=="--game"?args[1]:null));
        }
        catch(Exception e){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"startup-error.txt"),e.ToString());MessageBox.Show("软件启动失败："+e.Message+"\n详细信息已保存到 startup-error.txt。","启动失败",MessageBoxButtons.OK,MessageBoxIcon.Error);Environment.ExitCode=1;}
    }
}
