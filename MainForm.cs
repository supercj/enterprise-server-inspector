using static Inventory.UI;
using System.Diagnostics;
using System.Text;
namespace Inventory;
internal sealed partial class MainForm:Form
{
    readonly Store store;
    readonly Panel top=new(),left=new(),right=new(),bottom=new(),footer=new();
    readonly Button add=Button("＋ 添加服务器"),import=Button("导入清单"),run=Button("批量查询",true),stop=Button("停止查询"),export=Button("导出服务清单"),settings=Button("设置");
    readonly Button all=Button("全部"),prod=Button("生产"),staging=Button("测试"),other=Button("其他"),test=Button("测试连接"),save=Button("保存配置",true),forget=Button("清除凭据"),remove=Button("移除"),resultTab=Button("查询结果"),logTab=Button("运行日志");
    readonly Label protect=Label("只读模式",10,true,Mint),heading=Label("服务器列表",12,true),config=Label("连接配置",12,true),current=Label("",11,true,Blue),summary=Label("就绪",9.5f),counts=Label("",9.5f,false,Muted),safe=Label("仅读取服务信息，不启停服务或修改配置",9,false,Muted),lockNote=Label("凭据仅在本机加密保存",9,false,Muted);
    readonly Label[] names=[Label("IP / 主机名",9.4f),Label("连接方式",9.4f),Label("用户名",9.4f),Label("密码",9.4f),Label("SSH 指纹",9.4f),Label("端口",9.4f)];
    readonly TextBox search=UI.Text("搜索服务器名称或 IP"),address=UI.Text("IPv4 或完整域名"),user=UI.Text(),pass=UI.Text(),pin=UI.Text("首次请先测试连接并核实指纹"),filter=UI.Text("搜索服务、主机、用途、版本或端口"),log=new(){Multiline=true,ScrollBars=ScrollBars.Vertical,ReadOnly=true,Font=Face(9.6f),BackColor=Color.White,BorderStyle=BorderStyle.None};
    readonly Label protocol=Label("",10,true,Muted);
    readonly Button undo=Button("撤销修改");
    readonly Label hostSearch=Label("搜索",9.5f,false,Muted),resultSearch=Label("结果筛选",9.5f,false,Muted);
    readonly NumericUpDown port=new(){Minimum=1,Maximum=65535,Font=Face(10)};
    readonly DataGridView grid=Grid(("服务器名称",234),("IP 地址",135),("SSH 端口",94),("配置状态",114),("查询状态",122));
    readonly DataGridView results=Grid(("服务器名称",20),("运行服务",13),("分类",9),("服务用途概述",22),("服务版本",17),("监听端口",13),("来源",8));
    readonly DataGridView portsGrid=Grid(("服务器名称",23),("协议",8),("端口",8),("本地绑定地址",20),("绑定范围",15),("所属进程",16),("来源",10));
    readonly Button portsTab=Button("本机端口");
    readonly Button category=Button("业务服务、中间件 ▾");
    readonly ContextMenuStrip categoryMenu=new();
    readonly HashSet<string> selectedKinds=[Catalog.Business,Catalog.Middleware];
    void SetupCategories(){
        category.AccessibleName="筛选分类（多选）";
        categoryMenu.Font=Font;
        foreach(var kind in Catalog.Kinds){
            var item=new ToolStripMenuItem(kind){Checked=selectedKinds.Contains(kind),CheckOnClick=true};
            item.Click+=(_,_)=>{
                if(item.Checked)selectedKinds.Add(kind);else selectedKinds.Remove(kind);
                UpdateCategories();
            };
            categoryMenu.Items.Add(item);
        }
        categoryMenu.Items.Add(new ToolStripSeparator());
        categoryMenu.Items.Add("仅业务服务和中间件",null,(_,_)=>SetCategories(Catalog.Business,Catalog.Middleware));
        categoryMenu.Items.Add("全选",null,(_,_)=>SetCategories(Catalog.Kinds));
        categoryMenu.Items.Add("清空",null,(_,_)=>SetCategories());
        categoryMenu.Closing+=(_,e)=>{if(e.CloseReason==ToolStripDropDownCloseReason.ItemClicked)e.Cancel=true;};
        category.Click+=(_,_)=>categoryMenu.Show(category,0,category.Height);
        Disposed+=(_,_)=>categoryMenu.Dispose();
    }
    void SetCategories(params string[] kinds){
        selectedKinds.Clear();selectedKinds.UnionWith(kinds);
        foreach(var item in categoryMenu.Items.OfType<ToolStripMenuItem>().Take(Catalog.Kinds.Length))
            item.Checked=selectedKinds.Contains(item.Text!);
        UpdateCategories();
    }
    void UpdateCategories(){
        var names=string.Join("、",Catalog.Kinds.Where(selectedKinds.Contains));
        category.Text=(selectedKinds.Count switch {
            0=>"未选分类",1=>names, _ when selectedKinds.Count==Catalog.Kinds.Length=>"全部分类",
            _ when names.Length<=8=>names,_=>$"已选 {selectedKinds.Count} 类"
        })+" ▾";
        tip.SetToolTip(category,"勾选分类以筛选显示、复制和导出。当前："+(names==""?"无":names));
        RenderResults();
    }
    readonly Button review=Button("校对用途"),legacy=Button("导入旧版");
    readonly Button copyServices=Button("复制服务");
    readonly Button scope=Button("全部结果");
    readonly Label stats=Label("",9.2f,false,Muted);
    readonly CheckBox mark=new(){ThreeState=false,BackColor=Bg,AccessibleName="勾选当前筛选中的主机"};
    readonly ProgressBar progress=new(){Style=ProgressBarStyle.Continuous};
    readonly ToolTip tip=new(){AutoPopDelay=18000,InitialDelay=400};
    readonly HashSet<Device> picked=[];
    string group="";
    Device? selected;
    CancellationTokenSource? job;
    bool loading,dirty,ready,exitWhenDone,showLogs,showPorts,hostOnly;
    readonly Stopwatch watch=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=500};
    string stage="就绪";
    int Px(int n)=>(int)Math.Round(n*DeviceDpi/96d);
    void Pos(Control c,int x,int y,int w,int h)=>c.SetBounds(Px(x),Px(y),Math.Max(1,Px(w)),Math.Max(1,Px(h)));
    public MainForm(Store source){
        store=source;Text="Linux 服务盘点助手  1.3.12";Font=Face();Icon=AppIcon();BackColor=Bg;StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize=new Size(Math.Min(Px(1080),area.Width),Math.Min(Px(706),area.Height));
        ClientSize=new Size(Math.Min(Px(1440),area.Width-20),Math.Min(Px(924),area.Height-Px(55)));
        if(area.Width<Px(1160)||area.Height<Px(780))WindowState=FormWindowState.Maximized;
        AutoScroll=true; AutoScrollMinSize=new Size(Px(1060),Px(658));
        Add(this,top,left,right,bottom,footer);
        foreach(var p in new[]{top,left,right,bottom})p.BackColor=Color.White;
        footer.BackColor=Color.FromArgb(229,237,247);
        Add(top,add,import,run,stop,protect,export,settings);
        Add(left,heading,all,prod,staging,other,search,grid);
        Add(left,hostSearch);Add(bottom,resultSearch);
        Add(right,config,current,remove,address,user,pass,protocol,port,pin,test,save,safe,lockNote,forget);Add(right,names);
        Add(top,legacy);Add(bottom,resultTab,portsTab,logTab,filter,results,portsGrid,log,category,review,copyServices,scope,stats);
        SetupCategories();review.Click+=(_,_)=>ReviewSelected();
        copyServices.Click+=(_,_)=>CopyServices();
        scope.Click+=(_,_)=>{hostOnly=!hostOnly;RenderResults();};
        tip.SetToolTip(scope,"当前查看全部查询结果。点选服务器可只看该台，也可在这里切换。");
        results.CellDoubleClick+=(_,e)=>{if(e.RowIndex>=0)ReviewSelected();};legacy.Click+=(_,_)=>LoadLegacy();
        tip.SetToolTip(legacy,"从选定的本机加密配置导入已配置的 Linux 主机，跳过已维护的主机");
        tip.SetToolTip(review,"双击一行，可在本机校对分类、用途和版本");
        tip.SetToolTip(copyServices,"复制筛选结果，每台服务器一行。左列为服务名，右列为 <服务>版本：… 端口：…，同一台的多条服务在单元格内换行，可分别贴入台账运行服务列和服务版本列。");
        tip.SetToolTip(category,"勾选分类以筛选显示、复制和导出。默认：业务服务、中间件");Add(footer,progress,summary,counts);
        grid.Columns.Insert(0,new DataGridViewCheckBoxColumn{AutoSizeMode=DataGridViewAutoSizeColumnMode.None,Width=40,Resizable=DataGridViewTriState.False,DefaultCellStyle=new(){Alignment=DataGridViewContentAlignment.MiddleCenter,Padding=Padding.Empty}});
        grid.Controls.Add(mark);mark.BringToFront();mark.Click+=(_,_)=>{foreach(DataGridViewRow row in grid.Rows){var h=(Device)row.Tag!;if(mark.Checked)picked.Add(h);else picked.Remove(h);row.Cells[0].Value=mark.Checked;}RefreshSelection();};
        grid.CellClick+=(_,e)=>{if(e.RowIndex>=0&&job==null){
            if(e.ColumnIndex==0)Toggle(grid.Rows[e.RowIndex]);
            if(!hostOnly){hostOnly=true;RenderResults();}
        }};
        grid.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Space&&grid.CurrentRow!=null&&job==null){Toggle(grid.CurrentRow);e.Handled=true;e.SuppressKeyPress=true;}};
        Add(right,undo);undo.Click+=(_,_)=>ShowDevice(selected);
        grid.CurrentCellChanged+=(_,_)=>{if(!loading && grid.CurrentRow?.Tag is Device h && h!=selected){hostOnly=true;ShowDevice(h);}};
        results.CellFormatting+=(_,e)=>{if((e.ColumnIndex is 2 or 4 or 5)&&Equals(e.Value,"待确认"))e.CellStyle!.SelectionForeColor=e.CellStyle.ForeColor=Color.FromArgb(157,98,11);};
        results.Columns[5].ToolTipText="仅汇总能归属该服务的本机端口。完整记录见「本机端口」。";
        results.Columns[4].ToolTipText="双击可在校对窗口查看内嵌 Tomcat/log4j 组件版本。";
        portsGrid.Columns[4].ToolTipText="绑定范围仅描述主机本地套接字，不代表网络可达性。";
        portsGrid.Columns[5].ToolTipText="系统返回的进程短名。当前账号看不到归属时仍列出端口。";
        results.Columns[4].DefaultCellStyle.WrapMode=results.Columns[5].DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        results.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
        results.RowTemplate.MinimumHeight=Px(35);
        grid.CellFormatting+=(_,e)=>{if(e.ColumnIndex!=5||e.RowIndex<0)return;var color=e.Value?.ToString() switch{"成功" or "连接成功"=>Mint,"失败" or "指纹变化"=>Red,"查询中" or "测试中"=>Blue,"待核查" or "待核验"=>Color.DarkGoldenrod,_=>Muted};e.CellStyle!.SelectionForeColor=e.CellStyle.ForeColor=color;};
        pass.UseSystemPasswordChar=true;pass.ShortcutsEnabled=true;pass.MaxLength=1024;log.Visible=false;
        foreach(var t in new Control[]{address,user,pass,pin})t.TextChanged+=(_,_)=>Changed();port.ValueChanged+=(_,_)=>Changed();
        foreach(var b in new[]{all,prod,staging,other})b.Click+=(_,_)=>{if(!Discard())return;group=b==all?"":b==prod?"生产":b==staging?"测试":"其他";Reload();};
        search.TextChanged+=(_,_)=>{if(!loading&&!dirty)Reload();};filter.TextChanged+=(_,_)=>RenderResults();
        save.Click+=(_,_)=>SaveDevice();test.Click+=async(_,_)=>{if(selected!=null && (!dirty||SaveDevice()))await Batch([selected!],true);};
        stop.Click+=(_,_)=>Cancel();run.Click+=async(_,_)=>{if(dirty&&!SaveDevice())return;await Batch(store.Hosts.Where(picked.Contains).ToList(),false);};
        forget.Click+=(_,_)=>Forget();remove.Click+=(_,_)=>Remove();add.Click+=(_,_)=>NewHost();import.Click+=(_,_)=>Import();settings.Click+=(_,_)=>Settings();export.Click+=(_,_)=>SaveFile();
        logTab.Click+=(_,_)=>Switch(true);resultTab.Click+=(_,_)=>Switch(false);portsTab.Click+=(_,_)=>Switch(false,true);
        timer.Tick+=(_,_)=>Footer();FormClosing+=ClosingWindow;
        FormClosed+=(_,_)=>{timer.Dispose();tip.Dispose();};
        tip.SetToolTip(mark,"全选或取消当前列表。切换筛选会保留已勾选的服务器。");tip.SetToolTip(test,"使用当前配置进行一次身份验证，不查询服务。修改后测试会先保存配置。");tip.SetToolTip(protect,"固定只读查询。建议使用专用低权限账号，连接和读取将留下审计记录。");tip.SetToolTip(pin,"填写运维台账中的 SHA256 主机指纹，或使用测试连接进行首次核对。");tip.SetToolTip(export,"导出下方符合搜索条件的服务记录，可选台账三列或详细五列。不会导出凭据或运行日志。");
        safe.BackColor=Bg;safe.TextAlign=ContentAlignment.MiddleCenter;counts.TextAlign=ContentAlignment.MiddleRight;
        protect.TextAlign=ContentAlignment.MiddleCenter;protect.BackColor=Color.FromArgb(231,248,240);
        tip.SetToolTip(search,"按名称或地址筛选服务器");tip.SetToolTip(filter,"按服务器、服务、用途、版本或监听端口筛选结果");
        tip.SetToolTip(pass,"密码按主机单独保存，未更改目标时留空沿用已保存的密码。");
        pin.Font=new Font("Consolas",9.3f);search.AccessibleName="服务器搜索";filter.AccessibleName="查询结果搜索";
        add.Text="添加服务器";
        foreach(var (button,symbol) in new[]{(add,"＋"),(import,"▤"),(run,"▶"),(stop,"□"),(export,"↓"),(save,"▣"),(test,"↔"),(resultTab,"▦"),(logTab,"▤")}){
            button.Image=Glyph(symbol,Px(20),button==save||button==run?Color.White:button==resultTab?Blue:Ink);button.TextImageRelation=TextImageRelation.ImageBeforeText;
        }
        ready=true;Arrange();Reload();RenderResults();Switch(false);Log("就绪。未自动连接任何主机。勾选后可批量查询，未核实的 SSH 主机须先测试连接。");
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);if(ready)Arrange();}
    protected override void OnDpiChanged(DpiChangedEventArgs e){base.OnDpiChanged(e);if(ready)Arrange();}
    void Arrange(){
        SuspendLayout();int w=Math.Max(1060,ClientSize.Width*96/DeviceDpi),h=Math.Max(658,ClientSize.Height*96/DeviceDpi);
        int side=Math.Clamp(w*30/100,350,437),body=Math.Clamp((h-128)*59/100,382,650),l=w-side-46,bt=body+87;
        Pos(top,0,0,w,59);Pos(add,15,11,123,37);Pos(import,146,11,101,37);Pos(run,266,11,153,37);Pos(stop,428,11,100,37);Pos(legacy,548,11,107,37);Pos(protect,w-379,11,112,37);Pos(export,w-258,11,144,37);Pos(settings,w-103,11,86,37);
        Pos(left,16,72,l,body);Pos(right,l+30,72,side,body);Pos(bottom,16,bt,w-32,h-bt-46);Pos(footer,0,h-35,w,35);
        Pos(heading,16,0,110,56);Pos(all,130,11,88,33);Pos(prod,217,11,93,33);Pos(staging,309,11,91,33);Pos(other,399,11,77,33);
        int start=other.Visible?486:413;Pos(search,Math.Max(start+52,l-248),13,Math.Min(232,l-start-68),30);Pos(grid,0,56,l,body-56);
        Pos(hostSearch,Math.Max(start+52,l-248)-43,13,42,30);
        grid.Columns[0].Width=Px(43);grid.ColumnHeadersHeight=Px(36);grid.RowTemplate.Height=Px(40);Pos(mark,13,9,18,18);
        foreach(DataGridViewRow r in grid.Rows)r.Height=Px(40);
        Pos(config,18,0,128,43);Pos(remove,side-79,8,61,29);Pos(current,18,41,side-36,32);
        Pos(undo,side-178,8,92,29);
        int gap=Math.Clamp((body-178)/5,36,49),y=78;
        for(int i=0;i<5;i++)Pos(names[i],17,y+i*gap,87,30);
        Pos(address,105,y,side-124,30);Pos(protocol,105,y+gap,side-238,30);Pos(names[5],side-133,y+gap,43,30);Pos(port,side-91,y+gap,72,30);Pos(user,105,y+gap*2,side-124,30);Pos(pass,105,y+gap*3,side-124,30);Pos(pin,105,y+gap*4,side-124,30);
        y+=gap*5;Pos(lockNote,17,y-1,side-131,26);Pos(forget,side-110,y-3,91,29);y+=33;
        Pos(test,18,y,(side-48)/2,36);Pos(save,29+(side-48)/2,y,(side-48)/2,36);Pos(safe,17,y+43,side-34,Math.Max(24,Math.Min(36,body-y-45)));
        Pos(resultTab,14,8,114,34);Pos(portsTab,135,8,106,34);Pos(logTab,248,8,85,34);Pos(scope,340,8,96,34);
        Pos(category,444,11,148,30);Pos(review,600,8,78,34);Pos(copyServices,686,8,85,34);
        int fx=Math.Max(779,w-303), rx=fx-71;
        Pos(resultSearch,rx,10,70,30);Pos(stats,showPorts?444:779,10,rx-(showPorts?450:785),30);Pos(filter,fx,10,w-48-fx,30);
        stats.Visible=!showLogs&&(showPorts||w>=1240);
        resultSearch.Visible=!showLogs&&rx>=779;
        Pos(results,0,50,w-32,h-bt-96);Pos(portsGrid,0,50,w-32,h-bt-96);Pos(log,16,52,w-64,h-bt-107);results.ColumnHeadersHeight=portsGrid.ColumnHeadersHeight=Px(34);results.RowTemplate.Height=portsGrid.RowTemplate.Height=Px(35);
        Pos(progress,17,13,126,9);Pos(summary,159,0,w-500,34);Pos(counts,w-333,0,313,34);
        ResumeLayout();
    }
    void Switch(bool logs,bool sockets=false){
        showLogs=logs;showPorts=sockets;log.Visible=logs;results.Visible=!logs&&!sockets;portsGrid.Visible=sockets;
        category.Visible=review.Visible=copyServices.Visible=!logs&&!sockets;filter.Visible=scope.Visible=!logs;
        filter.PlaceholderText=sockets?"搜索主机、协议、端口、地址或进程":"搜索服务、主机、用途、版本或端口";
        export.Text=sockets?"导出端口清单":"导出服务清单";
        Highlight(logTab,logs);Highlight(resultTab,!logs&&!sockets);Highlight(portsTab,sockets);Arrange();RenderResults();
    }
    static void Highlight(Button b,bool active){b.ForeColor=active?Blue:Muted;b.BackColor=active?Light:Color.White;}
    void Log(string s){log.AppendText($"{DateTime.Now:HH:mm:ss}    {s}\r\n");if(showLogs)log.ScrollToCaret();}
    void Footer(){summary.Text=stage+(watch.IsRunning?"    已用时 "+watch.Elapsed.ToString(@"mm\:ss"):"");counts.Text=$"Linux {store.Hosts.Count} 台    ·    SSH 已配置 {store.Hosts.Count(h=>h.Ready&&h.Pin!="")} 台";}
    void Toggle(DataGridViewRow row){var h=(Device)row.Tag!;if(!picked.Add(h))picked.Remove(h);row.Cells[0].Value=picked.Contains(h);RefreshSelection();}
    void RefreshSelection(){
        int n=grid.Rows.Cast<DataGridViewRow>().Count(r=>picked.Contains((Device)r.Tag!));
        mark.CheckState=n==0?CheckState.Unchecked:n==grid.RowCount?CheckState.Checked:CheckState.Indeterminate;
        run.Text="批量查询 ("+picked.Count+")";
    }
    void Reload(){
        loading=true;string term=search.Text.Trim();grid.Rows.Clear();
        foreach(var h in store.Hosts.Where(h=>(group==""||h.Group==group)&&(h.Name+" "+h.Address).Contains(term,StringComparison.OrdinalIgnoreCase))){
            int i=grid.Rows.Add(picked.Contains(h),h.Name,h.Address==""?"—":h.Address,h.Port,!h.Ready?"待配置":h.Pin==""?"待核验":"已配置",h.Status);
            grid.Rows[i].Tag=h;grid.Rows[i].Cells[5].ToolTipText=h.Message;
        }
        RestoreSelection();loading=false;ShowDevice(grid.CurrentRow?.Tag as Device);
        all.Text="全部 "+store.Hosts.Count;prod.Text="生产 "+store.Hosts.Count(h=>h.Group=="生产");staging.Text="测试 "+store.Hosts.Count(h=>h.Group=="测试");other.Visible=store.Hosts.Any(h=>h.Group=="其他");
        Highlight(all,group=="");Highlight(prod,group=="生产");Highlight(staging,group=="测试");Highlight(other,group=="其他");
        RefreshSelection();Arrange();Footer();
    }
    void RestoreSelection(){bool old=loading;loading=true;var row=grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r=>r.Tag==selected);if(row!=null)grid.CurrentCell=row.Cells[1];else if(grid.RowCount>0)grid.CurrentCell=grid.Rows[0].Cells[1];loading=old;}
    void ShowDevice(Device? h){
        loading=true;selected=h;current.Text=h?.Name??"没有匹配的主机";address.Text=h?.Address??"";user.Text=h?.User??"";pin.Text=h?.Pin??"";port.Value=h?.Port??22;pass.Clear();
        protocol.Text=h?.Protocol??"";bool has=h?.Secret.Length>0;
        pass.PlaceholderText=has?"已保存，留空沿用":"输入此主机的密码";user.PlaceholderText="SSH 用户名";
        names[4].Visible=pin.Visible=h!=null;lockNote.Text=has?"已加密保存 · 当前 Windows 用户":"凭据仅在本机加密保存";
        dirty=false;loading=false;BusyState();RenderResults();
    }
    void Changed(){if(!loading){dirty=true;lockNote.Text="有未保存的修改";BusyState();}}
    bool Discard()=>!dirty||Ask("当前配置有未保存的修改。放弃修改并切换吗？");
    void BusyState(){bool free=job==null;foreach(Control c in new Control[]{add,import,settings,run,export,grid,mark})c.Enabled=free;
        foreach(Control c in new Control[]{search,all,prod,staging,other})c.Enabled=free&&!dirty;
        review.Enabled=free&&!dirty&&results.RowCount>0;UpdateCopyState();export.Enabled=free&&!showLogs;legacy.Enabled=free&&!dirty;undo.Visible=dirty;grid.Enabled=free&&!dirty;mark.Enabled=free&&!dirty;remove.Enabled=!dirty;
        right.Enabled=free&&selected!=null;stop.Enabled=!free;forget.Enabled=!dirty&&selected?.Secret.Length>0;}
    IEnumerable<Device> ResultHosts()=>hostOnly?(selected==null?[]:[selected]):store.Hosts;
    List<ServiceRow> VisibleResults(){
        var term=filter.Text.Trim();
        return ResultHosts().SelectMany(h=>h.Rows.Select(r=>r.Display(h)))
            .Where(r=>selectedKinds.Contains(r.Kind))
            .Where(r=>term==""||string.Join(' ',r.Host,r.Service,r.Purpose,r.Version,r.Ports,r.Kind,r.Source).Contains(term,StringComparison.OrdinalIgnoreCase))
            .OrderBy(r=>Array.IndexOf(Catalog.Kinds,r.Kind)).ToList();
    }
    void RenderResults(){
        scope.Text=hostOnly?"当前服务器":"全部结果";
        Highlight(scope,hostOnly);
        tip.SetToolTip(scope,hostOnly?$"当前范围：{selected?.Name??"无匹配服务器"}。点击切回全部结果。":"当前查看全部查询结果。点击仅查看当前服务器。");
        portsTab.Text=$"本机端口  {ResultHosts().Sum(h=>h.Listeners.Count)}";
        if(showPorts){UpdateCopyState();RenderPorts();return;}
        results.SuspendLayout();results.Rows.Clear();var list=VisibleResults();
        foreach(var r in list){
            var row=results.Rows[results.Rows.Add(r.Host,r.Service,r.Kind,r.Purpose,r.Version,r.Ports,r.Source)];
            if(r.Ports!="")row.Cells[5].ToolTipText="本机监听汇总 · "+r.Ports;
            if(r.Components!=""){row.Cells[1].ToolTipText="内嵌组件："+r.Components;row.Cells[4].ToolTipText="版本："+r.Version+"\n内嵌组件："+r.Components;}
            row.Tag=r;
            row.Cells[2].Style.ForeColor=r.Kind switch{Catalog.Business=>Mint,Catalog.Middleware=>Blue,Catalog.Unknown=>Color.DarkGoldenrod,_=>Muted};
        }
        int total=ResultHosts().Sum(h=>h.Rows.Count);
        stats.Text=total==0?"":$"显示 {list.Count} / {total} 条";
        tip.SetToolTip(resultTab,stats.Text);
        resultTab.Text=$"查询结果  {list.Count}";results.ResumeLayout();
        review.Enabled=job==null&&!dirty&&list.Count>0;
        UpdateCopyState();
        export.Enabled=job==null&&!showLogs;
    }
    void UpdateCopyState()=>copyServices.Enabled=job==null&&!showLogs&&!showPorts&&results.RowCount>0;
    List<string[]> VisiblePorts(){
        var term=filter.Text.Trim();
        return ResultHosts().SelectMany(h=>h.Listeners.Select(p=>new[]{h.Name,p.Protocol.ToUpperInvariant(),p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),p.Address,p.Scope,p.Owner=="-"?"归属不可见":p.Owner,h.ListenerSource+h.AgeLabel}))
            .Where(p=>term==""||string.Join(' ',p).Contains(term,StringComparison.OrdinalIgnoreCase)).ToList();
    }
    void RenderPorts(){
        portsGrid.SuspendLayout();portsGrid.Rows.Clear();
        var list=VisiblePorts();int total=ResultHosts().Sum(h=>h.Listeners.Count),scanned=ResultHosts().Count(h=>h.ListenerSource!="");
        foreach(var p in list)portsGrid.Rows.Add(p.Cast<object>().ToArray());
        portsGrid.ResumeLayout();portsTab.Text=$"本机端口  {total}";
        stats.Text=scanned==0?"尚未取得端口结果，详情见运行日志":$"已读取 {scanned} 台 · 显示 {list.Count} / {total} 条 · 外部可达性未测";
        export.Enabled=job==null;
    }
}
