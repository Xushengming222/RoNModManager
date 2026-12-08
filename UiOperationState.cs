using System.ComponentModel;

namespace RoNModManager;

// Work runs in the background. Indicate it with the status bar and disabled
// actions, never with a recursive UseWaitCursor that can stick to detached views.
public sealed class UiOperationState
{
    readonly Control root;
    readonly Control[] detachedViews;
    readonly Control[] actions;
    readonly ProgressBar indicator;
    public bool IsBusy { get; private set; }

    public UiOperationState(Control root,IEnumerable<Control> actions,ProgressBar indicator,params Control[] detachedViews)
    {this.root=root;this.actions=actions.ToArray();this.indicator=indicator;this.detachedViews=detachedViews;}

    public bool TryBegin(out IDisposable? scope)
    {
        scope=null;if(IsBusy)return false;
        var previous=actions.Select(c=>(Control:c,Enabled:c.Enabled)).ToArray();
        IsBusy=true;
        try
        {
            foreach(var action in actions)if(!action.IsDisposed)action.Enabled=false;
            ResetWaitCursor();if(!indicator.IsDisposed)indicator.Visible=true;
            scope=new OperationScope(()=>
            {
                try {ResetWaitCursor();}
                finally
                {
                    if(!indicator.IsDisposed)indicator.Visible=false;
                    foreach(var item in previous)if(!item.Control.IsDisposed)item.Control.Enabled=item.Enabled;
                    IsBusy=false;
                }
            });return true;
        }
        catch
        {
            if(!indicator.IsDisposed)indicator.Visible=false;
            foreach(var item in previous)if(!item.Control.IsDisposed)item.Control.Enabled=item.Enabled;
            IsBusy=false;throw;
        }
    }

    public void ResetIfIdle(){if(!IsBusy)ResetWaitCursor();}

    void ResetWaitCursor()
    {
        // Clear both visible controls and detached report/library views.
        Application.UseWaitCursor=false;
        var visited=new HashSet<Control>();
        void Clear(Control control)
        {
            if(control.IsDisposed||!visited.Add(control))return;
            control.UseWaitCursor=false;
            foreach(Control child in control.Controls)Clear(child);
        }
        Clear(root);foreach(var view in detachedViews)Clear(view);
        // UseWaitCursor only updates control state. Refresh an already displayed
        // busy cursor without waiting for the user to move the mouse again.
        var form=root as Form??root.FindForm();
        if(form?.IsHandleCreated!=true||!form.ContainsFocus||!form.RectangleToScreen(form.ClientRectangle).Contains(Cursor.Position))return;
        try
        {
            var current=Cursor.Current;
            if(current!=null&&(current.Handle==Cursors.WaitCursor.Handle||current.Handle==Cursors.AppStarting.Handle))Cursor.Current=Cursors.Default;
        }
        catch(Win32Exception) { /* desktop may be locked; next mouse message refreshes the cursor */ }
    }

    sealed class OperationScope(Action finish):IDisposable
    {
        Action? end=finish;
        public void Dispose(){var action=end;end=null;action?.Invoke();}
    }
}
