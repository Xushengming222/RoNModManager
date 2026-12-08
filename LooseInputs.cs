namespace RoNModManager;

public static class LooseInputs
{
    public static string Relative(string path)
    {
        var full=Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var bits=full.Split(Path.DirectorySeparatorChar);
        foreach(var anchor in new[]{"ReadyOrNot","Win64","ue4ss","Content","Paks"})
        {
            var index=Array.FindLastIndex(bits,x=>x.Equals(anchor,StringComparison.OrdinalIgnoreCase));
            if(index<0)continue;
            var prefix=anchor switch{"Win64"=>"ReadyOrNot/Binaries/","ue4ss"=>Catalog.WinRoot,"Content"=>"ReadyOrNot/","Paks"=>"ReadyOrNot/Content/",_=>""};
            return prefix+string.Join('/',bits[index..]);
        }
        // Keep the mod name even when Scripts or main.lua is dragged directly.
        var scripts=Array.FindLastIndex(bits,x=>x.Equals("Scripts",StringComparison.OrdinalIgnoreCase));
        if(scripts>0)return string.Join('/',bits[(scripts-1)..]);
        var dir=File.Exists(full)?Path.GetDirectoryName(full):full;
        while(dir!=null)
        {
            if(File.Exists(Path.Combine(dir,"Scripts","main.lua")))return dir.Equals(full,StringComparison.OrdinalIgnoreCase)?Path.GetFileName(dir):Path.GetFileName(dir)+"/"+Path.GetRelativePath(dir,full).Replace('\\','/');
            dir=Path.GetDirectoryName(dir);
        }
        return Path.GetFileName(full);
    }

    public static void Copy(string source,string destination,string tempRoot)
    {
        source=Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
        for(string? ancestor=source;ancestor!=null;ancestor=Path.GetDirectoryName(ancestor))
            if(File.GetAttributes(ancestor).HasFlag(FileAttributes.ReparsePoint))throw new IOException("不接受通过符号链接或目录联接导入的文件夹或文件。");
        if(Directory.Exists(source)&&Path.GetFullPath(tempRoot).StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("请选择具体模组文件夹，不要导入包含管家自身的上级目录。");
        var relative=Relative(source);var count=0;long size=0;
        foreach(var file in Directory.Exists(source)?Data.Files(source):new[]{source})
        {
            if(++count>20000||(size=checked(size+new FileInfo(file).Length))>8L*1024*1024*1024)throw new IOException("导入内容超过20,000文件或8GB限制。");
            var target=Data.SafePath(destination,Directory.Exists(source)?relative+"/"+Path.GetRelativePath(source,file):relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
        }
        if(count==0)throw new IOException("文件夹为空，请拖入含有模组文件的文件夹。");
    }
}
