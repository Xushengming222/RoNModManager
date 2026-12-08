namespace RoNModManager;

public static class DropSupport
{
    public static bool Supported(string path)=>Directory.Exists(path)||File.Exists(path);
    public static string[] Paths(IDataObject? data)
    {
        if(data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length==0 || !paths.All(Supported))return [];
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static void Attach(Control root,Func<bool> ready,Func<string[],Task> import,Action<int> hover)
    {
        var attached=new HashSet<Control>();
        void Bind(Control control)
        {
            if(!attached.Add(control))return;
            control.AllowDrop=true;
            DragEventHandler accept=(_,e)=>
            {
                var paths=Paths(e.Data);e.Effect=ready()&&paths.Length>0?DragDropEffects.Copy:DragDropEffects.None;
                if(e.Effect!=DragDropEffects.None)hover(paths.Length);
            };
            control.DragEnter+=accept;control.DragOver+=accept;
            control.DragDrop+=async(_,e)=>{var paths=Paths(e.Data);if(ready()&&paths.Length>0)await import(paths);};
            control.ControlAdded+=(_,e)=>{if(e.Control!=null)Bind(e.Control);};
            foreach(Control child in control.Controls)Bind(child);
        }
        Bind(root);
    }
}
