namespace RoNModManager;

public class BatchDialog : Form
{
    public BatchDialog(string title,string text,string confirm,bool destructive=false)
    {
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;Text=title;Font=new Font("Microsoft YaHei UI",10);Size=new Size(780,620);MinimumSize=new Size(640,450);StartPosition=FormStartPosition.CenterParent;
        var body=new TextBox{Text=text,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Color.White,BorderStyle=BorderStyle.None};
        var pad=new Panel{Dock=DockStyle.Fill,Padding=new Padding(22)};pad.Controls.Add(body);Controls.Add(pad);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=62,Padding=new Padding(12),FlowDirection=FlowDirection.RightToLeft};
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Width=100,Height=35};
        var accept=new Button{Text=confirm,DialogResult=DialogResult.OK,Width=210,Height=35};
        if(destructive){accept.BackColor=Color.FromArgb(164,48,43);accept.ForeColor=Color.White;accept.FlatStyle=FlatStyle.Flat;}
        bar.Controls.Add(accept);bar.Controls.Add(cancel);Controls.Add(bar);CancelButton=cancel;ActiveControl=cancel;
    }
}

public class NameDialog : Form
{
    readonly TextBox nameBox=new(){Dock=DockStyle.Fill,MaxLength=100};
    readonly TextBox purpose=new(){Dock=DockStyle.Fill,Multiline=true,MaxLength=1000,ScrollBars=ScrollBars.Vertical};
    public string ChineseName=>nameBox.Text;
    public string Purpose=>purpose.Text;
    public NameDialog(ModRecord mod,ModLabel value)
    {
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;Text="中文名称与用途";Font=new Font("Microsoft YaHei UI",10);Size=new Size(640,440);StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),RowCount=6,ColumnCount=1};
        foreach(var size in new[]{48f,28f,40f,28f})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,size));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
        layout.Controls.Add(new Label{Text="原名："+mod.Name+"\n只修改软件显示，不重命名实际模组文件。",Dock=DockStyle.Fill},0,0);layout.Controls.Add(new Label{Text="中文名称",Dock=DockStyle.Fill},0,1);layout.Controls.Add(nameBox,0,2);layout.Controls.Add(new Label{Text="用途说明 / 自己的备注",Dock=DockStyle.Fill},0,3);layout.Controls.Add(purpose,0,4);nameBox.Text=value.ChineseName;purpose.Text=value.Description;
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,12,0,0)};
        var save=new Button{Text="保存",Width=110,Height=32};save.Click+=(_,_)=>{if(string.IsNullOrWhiteSpace(nameBox.Text)){MessageBox.Show(this,"请填写名称。");return;}DialogResult=DialogResult.OK;};
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Width=100,Height=32};bar.Controls.Add(save);bar.Controls.Add(cancel);layout.Controls.Add(bar,0,5);Controls.Add(layout);CancelButton=cancel;
    }
}
