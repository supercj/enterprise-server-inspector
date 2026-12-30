using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Inventory;
internal static class Program
{
    [STAThread]
    static int Main(string[] args){
        ApplicationConfiguration.Initialize();
#if QA
        if(args is ["--self-test"])return Tests.Run();
#endif
        using var mutex=new Mutex(true,"Local\\LinuxInventory.Desktop.1",out bool first);
        if(!first){MessageBox.Show("盘点助手已经运行，请切换到已打开的窗口。","服务盘点");return 1;}
        try{
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EnterpriseServerInspector","hosts.dpapi");
            if(args is ["--profile", var profile]){
                path=Path.GetFullPath(profile);
                if(!Path.GetExtension(path).Equals(".dpapi",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            }
            var cfg=new Store(path);
            cfg.Load();Application.Run(new MainForm(cfg));return 0;
        }catch(Exception ex){MessageBox.Show("无法启动或打开加密配置。请使用原 Windows 账号并保留配置文件。\n"+ex.GetType().Name,"服务盘点助手",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
internal static class UI
{
    public static Color Ink=Color.FromArgb(26,47,73),Blue=Color.FromArgb(20,99,206),Mint=Color.FromArgb(4,126,89),Light=Color.FromArgb(232,242,255),Muted=Color.FromArgb(79,101,130),Line=Color.FromArgb(216,226,238),Bg=Color.FromArgb(241,245,250),Red=Color.FromArgb(189,60,43);
    public static Font Face(float size=10,bool bold=false)=>new("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular);
    public static Label Label(string text,float size=10,bool bold=false,Color? color=null)=>new(){Text=text,ForeColor=color??Ink,TextAlign=ContentAlignment.MiddleLeft,Font=Face(size,bold),AutoEllipsis=true,UseMnemonic=false};
    public static Button Button(string text,bool primary=false){
        var b=new Button{Text=text,Font=Face(9.8f,primary),BackColor=primary?Blue:Color.White,ForeColor=primary?Color.White:Ink,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseMnemonic=false};
        b.FlatAppearance.BorderColor=primary?Blue:Line;b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(14,82,173):Light;return b;
    }
    public static TextBox Text(string hint="")=>new(){PlaceholderText=hint,BorderStyle=BorderStyle.FixedSingle,Font=Face(10.4f),ForeColor=Ink,AutoSize=false,MaxLength=256};
    public static ComboBox Select(params string[] values){var f=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.System,ForeColor=Ink,Font=Face()};f.Items.AddRange(values);f.SelectedIndex=0;return f;}
    public static void Add(Control parent,params Control[] children)=>parent.Controls.AddRange(children);
    public static bool Ask(string text)=>MessageBox.Show(Form.ActiveForm,text,"服务盘点助手",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    public static void Say(string text)=>MessageBox.Show(Form.ActiveForm,text,"服务盘点助手",MessageBoxButtons.OK,MessageBoxIcon.Information);
    public static Form Box(string title,int width,int height){
        return new Form{Text=title,ClientSize=new Size(width,height),Font=Face(),BackColor=Color.White,ForeColor=Ink,AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false};
    }
    public static void Place(Control parent,Control c,int x,int y,int w,int h){parent.Controls.Add(c);c.SetBounds(x,y,w,h);}
    public static Button Accept(Form f,string text,int x,int y){var b=Button(text,true);Place(f,b,x,y,126,36);b.DialogResult=DialogResult.OK;f.AcceptButton=b;return b;}
    public static DataGridView Grid(params (string name,int weight)[] cols){
        var g=new SmoothGrid{BorderStyle=BorderStyle.None,BackgroundColor=Color.White,ReadOnly=true,MultiSelect=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,EnableHeadersVisualStyles=false,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,GridColor=Color.FromArgb(230,236,244),ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableWithoutHeaderText};
        var pad=new Padding(8,0,0,0);
        g.ColumnHeadersDefaultCellStyle=new(){BackColor=Bg,ForeColor=Muted,SelectionBackColor=Bg,SelectionForeColor=Muted,Font=Face(9.5f,true),Padding=pad,WrapMode=DataGridViewTriState.False};
        g.DefaultCellStyle=new(){BackColor=Color.White,ForeColor=Ink,SelectionBackColor=Light,SelectionForeColor=Ink,Font=Face(9.8f),Padding=pad,WrapMode=DataGridViewTriState.False};
        foreach(var (title,weight) in cols){g.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=title,FillWeight=weight,MinimumWidth=56,SortMode=DataGridViewColumnSortMode.NotSortable});}
        return g;
    }
    sealed class SmoothGrid:DataGridView { public SmoothGrid(){DoubleBuffered=true;} }
    public static Bitmap Glyph(string symbol,int size,Color color){
        var image=new Bitmap(size,size);using var g=Graphics.FromImage(image);
        using var font=new Font("Segoe UI Symbol",size*0.78f,FontStyle.Regular,GraphicsUnit.Pixel);
        using var fill=new SolidBrush(color);using var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap};
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(symbol,font,fill,new RectangleF(0,0,size-2,size),format);return image;
    }
    public static Icon AppIcon(){
        using var bmp=new Bitmap(48,48);using var g=Graphics.FromImage(bmp);g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Blue);using var pen=new Pen(Color.White,3);
        foreach(int y in new[]{9,27}){g.DrawRectangle(pen,7,y,34,12);g.FillEllipse(Brushes.White,12,y+4,4,4);g.FillEllipse(Brushes.White,19,y+4,4,4);}
        var handle=bmp.GetHicon();var icon=(Icon)Icon.FromHandle(handle).Clone();DestroyIcon(handle);return icon;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr hIcon);
}
