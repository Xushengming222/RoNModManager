using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RoNModManager;

// A drop target must run at the desktop user's normal integrity level.
// Never relax UIPI or elevate Explorer to make dragging work.
public static class NormalUserStartup
{
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int type,out int value,int size,out int needed);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool DuplicateTokenEx(IntPtr token,uint access,IntPtr attributes,int impersonationLevel,int type,out IntPtr duplicate);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessWithTokenW(IntPtr token,uint flags,string application,StringBuilder command,uint creationFlags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo process);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct StartupInfo
    {
        public int cb;public string? reserved;public string? desktop;public string? title;
        public int x,y,width,height,xChars,yChars,fill,flags;public short show,reservedSize;
        public IntPtr reservedBytes,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr process,thread;public int pid,threadId;}
    static bool ElevatedToken(IntPtr token)
    {
        if(!GetTokenInformation(token,20,out var elevation,4,out _))throw new Win32Exception(Marshal.GetLastWin32Error());
        return elevation!=0;
    }
    public static bool IsElevated()
    {
        using var process=Process.GetCurrentProcess();
        if(!OpenProcessToken(process.Handle,8,out var token))throw new Win32Exception(Marshal.GetLastWin32Error());
        try{return ElevatedToken(token);}finally{CloseHandle(token);}
    }
    public static string QuoteArgument(string argument)
    {
        var result=new StringBuilder("\"");var slashes=0;
        foreach(var ch in argument)
        {
            if(ch=='\\'){slashes++;continue;}
            if(ch=='\"')result.Append('\\',slashes*2+1);else result.Append('\\',slashes);
            result.Append(ch);slashes=0;
        }
        return result.Append('\\',slashes*2).Append('"').ToString();
    }
    public static bool TryRelaunchStandard(string[] args,out string error)
    {
        IntPtr process=IntPtr.Zero,token=IntPtr.Zero,primary=IntPtr.Zero;
        try
        {
            var shell=GetShellWindow();if(shell==IntPtr.Zero)throw new IOException("未找到普通权限的桌面资源管理器。");
            GetWindowThreadProcessId(shell,out var shellPid);if(shellPid<=0)throw new IOException("无法识别桌面进程。");
            process=OpenProcess(0x1000,false,shellPid);if(process==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            if(!OpenProcessToken(process,0x000B,out token))throw new Win32Exception(Marshal.GetLastWin32Error());
            if(ElevatedToken(token))throw new IOException("桌面资源管理器本身使用管理员权限，无法自动切换。");
            if(!DuplicateTokenEx(token,0x000B,IntPtr.Zero,2,1,out primary))throw new Win32Exception(Marshal.GetLastWin32Error());
            var executable=Environment.ProcessPath??throw new IOException("无法获取程序路径。");
            var command=new StringBuilder(string.Join(" ",new[]{executable}.Concat(args).Select(QuoteArgument)));
            var startup=new StartupInfo{cb=Marshal.SizeOf<StartupInfo>(),desktop="winsta0\\default"};
            if(!CreateProcessWithTokenW(primary,0,executable,command,0,IntPtr.Zero,AppContext.BaseDirectory,ref startup,out var child))throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(child.thread);CloseHandle(child.process);error="";return true;
        }
        catch(Exception e){error=e.Message;return false;}
        finally{if(primary!=IntPtr.Zero)CloseHandle(primary);if(token!=IntPtr.Zero)CloseHandle(token);if(process!=IntPtr.Zero)CloseHandle(process);}
    }
}
