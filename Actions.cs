using static Inventory.UI;
using System.Diagnostics;
using System.Text;
namespace Inventory;
internal sealed partial class MainForm
{
    void Replace(Device old,Device next){var list=store.Hosts.ToList();list[list.IndexOf(old)]=next;store.Save(list);if(picked.Remove(old))picked.Add(next);selected=next;}
    bool SaveDevice(){
        if(selected==null)return false;
        try{
            var copy=selected.Copy();copy.Update(address.Text.Trim(),(int)port.Value,user.Text.Trim(),pass.Text,pin.Text.Trim());
            if(copy.Address==""||copy.User=="")throw new InvalidDataException("请填写地址和用户名。");
            if(selected.Secret!=""&&copy.Secret==""&& !Ask("连接目标、账号或指纹已修改，保存会清除旧密码。确定继续？"))return false;
            if(selected.Pin!=""&&selected.Pin!=copy.Pin&&!Ask("将更改已核实的 SSH 身份。请先与运维台账核对。确定保存？"))return false;
            Replace(selected,copy);
            // An edited IP can invalidate the search. Keep the saved host selected for Test.
            if(!(copy.Name+" "+copy.Address).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)){
                loading=true;search.Clear();loading=false;
            }
            Reload();RenderResults();Log(copy.Name+"   本机配置已保存");stage=copy.Ready?"配置已保存":"已保存，尚未填写密码";Footer();return selected==copy;
        }catch(Exception e){Say(e is InvalidDataException?e.Message:"本机加密保存失败，未提交更改。请检查账号和写入权限。");return false;}
    }
    void Forget(){if(selected==null||!Ask("清除该服务器在本机保存的密码？"))return;try{var copy=selected.Copy();copy.Secret="";Replace(selected,copy);Reload();}catch{Say("未能保存更改。");}}
    void Remove(){if(selected==null||!Ask("仅从本机清单移除 "+selected.Name+" 及其凭据和查询结果？"))return;try{store.Save(store.Hosts.Where(x=>x!=selected).ToList());picked.Remove(selected);selected=null;group="";Reload();RenderResults();}catch{Say("移除失败，请检查本机配置文件。");}}
    void NewHost(){
        if(!Discard())return;
        using var f=Box("添加服务器",415,241);var name=UI.Text("按运维规范命名");var platform=Label("Linux  ·  SSH");var business=UI.Select("其他","生产","测试");
        Place(f,Label("服务器名称"),18,20,100,32);Place(f,name,127,20,265,32);Place(f,Label("系统"),18,70,100,32);Place(f,platform,127,70,265,32);Place(f,Label("分组"),18,120,100,32);Place(f,business,127,120,265,32);Accept(f,"添加",266,180);
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        try{
            var h=new Device{Name=name.Text.Trim(),Group=business.Text};
            store.Save([..store.Hosts,h]);selected=h;loading=true;search.Clear();group="";Reload();address.Focus();
        }catch(Exception e){Say(e is InvalidDataException?e.Message:"保存主机失败。");}
    }
    void Import(){if(!Discard())return;
        using var d=new OpenFileDialog{Filter="UTF-8 主机清单 (*.csv)|*.csv",Title="导入清单 · 不含密码"};if(d.ShowDialog(this)!=DialogResult.OK)return;
        try{
            var list=store.Import(d.FileName);int changed=list.Count(h=>!store.Hosts.Contains(h));
            if(!Ask($"按名称合并到本机清单，共 {list.Count} 台，新增或更新 {changed} 条。不会连接服务器。继续？"))return;
            store.Save(list);picked.Clear();selected=null;group="";loading=true;search.Clear();Reload();RenderResults();Log("导入完成，当前清单 "+list.Count+" 台");
        }catch(Exception e){Say(e is InvalidDataException?e.Message:"清单格式不正确或无法保存，请检查配套模板。");}
    }
    void Settings(){
        using var f=Box("查询设置",495,458);
        var concurrency=new NumericUpDown{Minimum=1,Maximum=3,Value=store.Parallelism};var seconds=new NumericUpDown{Minimum=15,Maximum=120,Value=store.Timeout};
        var full=new CheckBox{Text="识别独立应用进程、Java 应用及其端口",Checked=store.IncludeProcesses};
        Place(f,Label("同时查询台数（1–3）"),22,15,276,36);Place(f,concurrency,316,19,144,32);
        Place(f,Label("单台超时秒数（15–120）"),22,61,276,36);Place(f,seconds,316,65,144,32);
        Place(f,full,22,107,440,32);
        var apps=UI.Text("例如 order-worker,report-api");apps.MaxLength=512;apps.Text=store.AppNames;
        apps.Enabled=full.Checked;full.CheckedChanged+=(_,_)=>apps.Enabled=full.Checked;
        Place(f,Label("自研应用的进程短名（选填，所有勾选主机共用）"),22,149,445,32);
        Place(f,apps,22,186,440,32);
        Place(f,Label("按实际短名精确匹配，区分大小写，用逗号分隔。每项至多 15 个字符。请勿填写命令、路径、密码或 JAR 名称。",9.4f,false,Muted),22,224,440,57);
        Place(f,Label("批量查询始终读取本机监听。\n应用识别仅回传 JAR 文件名或已知标识，不回传完整启动参数、路径或环境变量。\n连接和读取会产生审计记录。",9.5f,false,Muted),22,285,450,97);
        Accept(f,"保存设置",334,393);
        f.FormClosing+=(_,e)=>{if(f.DialogResult==DialogResult.OK)try{Store.NormalizeApps(apps.Text);}catch(InvalidDataException ex){e.Cancel=true;Say(ex.Message);}};
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var backup=(store.Parallelism,store.Timeout,store.IncludeProcesses,store.AppNames);
        try{store.Parallelism=(int)concurrency.Value;store.Timeout=(int)seconds.Value;store.IncludeProcesses=full.Checked;store.AppNames=Store.NormalizeApps(apps.Text);store.Save();}
        catch{(store.Parallelism,store.Timeout,store.IncludeProcesses,store.AppNames)=backup;Say("设置未保存。");}
    }
    readonly Action<ServiceTable> writeClipboard=table=>Clipboard.SetDataObject(table.ToClipboardData(),true,5,100);
    void CopyServices(){
        if(job!=null||showLogs||showPorts)return;
        var rows=VisibleResults();if(rows.Count==0)return;
        try{
            var table=ServiceTable.Create(rows);
            writeClipboard(table);
            stage=$"已复制 {table.HostCount} 台服务器的 {rows.Count} 条服务（两列）";Footer();
        }
        catch(System.Runtime.InteropServices.ExternalException){stage="剪贴板暂不可用，请重试复制";Footer();}
    }
    void SaveFile(){
        var serviceRows=showPorts?[]:VisibleResults();var portRows=showPorts?VisiblePorts():[];
        int count=showPorts?portRows.Count:serviceRows.Count;var name=showPorts?"端口清单":"服务清单";
        if(count==0){Say("没有可导出的记录，请先完成查询或调整筛选。");return;}
        bool ledger=false;
        if(!showPorts){
            using var opt=Box("导出服务清单",520,224);
            Place(opt,Label($"导出当前筛选的 {count} 条服务，请选择表格格式：",10,false,Muted),22,14,476,30);
            var rbLedger=new RadioButton{Text="台账三列：运行服务 / 服务用途概述 / 服务版本（可直接贴入台账）",Checked=true,Font=Face(10),ForeColor=Ink};
            var rbDetail=new RadioButton{Text="详细五列：含服务器、完整版本依据、绑定说明和内嵌组件版本",Font=Face(10),ForeColor=Ink};
            Place(opt,rbLedger,24,54,472,32);Place(opt,rbDetail,24,90,472,32);
            Place(opt,Label("服务版本列格式：<服务>版本：<版本或无> 端口：<端口或无>，查不到填「无」。",9.2f,false,Muted),24,128,472,30);
            var next=Accept(opt,"下一步",356,168);var cancel=Button("取消");cancel.DialogResult=DialogResult.Cancel;Place(opt,cancel,224,168,108,36);opt.CancelButton=cancel;
            if(opt.ShowDialog(this)!=DialogResult.OK)return;ledger=rbLedger.Checked;
        }
        using var dlg=new SaveFileDialog{Filter="Excel 工作簿 (*.xlsx)|*.xlsx|CSV 文件 (*.csv)|*.csv",FileName=name+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),Title=$"导出当前筛选的 {count} 条记录",AddExtension=true,OverwritePrompt=true};
        if(dlg.ShowDialog(this)!=DialogResult.OK)return;
        try{
            if(showPorts)Export.WritePorts(dlg.FileName,portRows);else if(ledger)Export.WriteLedger(dlg.FileName,serviceRows);else Export.Write(dlg.FileName,serviceRows);
            stage=$"已导出 {count} 条记录"+(showPorts?"":ledger?"（台账三列）":"（详细五列）");Footer();Log(stage);
        }catch{Say("导出未完成，请检查目标路径或关闭已打开的表格。");}
    }
    void Status(Device h,string state,string msg=""){
        h.Status=state;h.Message=msg;
        foreach(DataGridViewRow row in grid.Rows)if(row.Tag==h){row.Cells[5].Value=state;row.Cells[5].ToolTipText=msg;break;}
        Log(h.Name+"    "+state+"   "+msg);
    }
    void Cancel(){if(job==null)return;job.Cancel();stop.Enabled=false;stage="正在停止，等待当前连接释放";Footer();}
    void ClosingWindow(object? sender,FormClosingEventArgs e){
        if(job!=null){e.Cancel=true;if(Ask("停止当前查询并退出？")){if(job==null){e.Cancel=false;return;}exitWhenDone=true;Cancel();}return;}
        if(!exitWhenDone&&dirty&&!Ask("有未保存的修改，仍要退出？"))e.Cancel=true;
    }
    bool VerifyPin(Device h,PinNeeded issue){
        if(issue.Changed){Say("SSH 主机指纹与记录不一致，连接已中止。请先通过独立渠道核实主机身份。\n\n已保存\n"+h.Pin+"\n\n本次收到\n"+issue.Observed);return false;}
        using var f=Box("核验 SSH 主机身份",590,286);
        Place(f,Label(h.Name+"    "+h.Address+":"+h.Port,11,true),20,12,549,38);
        Place(f,Label("已在发送登录凭据前停止连接。请与可信运维记录核对以下指纹。",10,false,Muted),20,58,557,35);
        var box=UI.Text();box.ReadOnly=true;box.Text=issue.Observed;box.Font=new Font("Consolas",11);Place(f,box,20,104,549,32);
        var match=new CheckBox{Text="已通过独立可信渠道核实此指纹与服务器一致"};Place(f,match,20,155,550,35);
        var yes=Accept(f,"保存并测试",440,218);yes.Enabled=false;match.CheckedChanged+=(_,_)=>yes.Enabled=match.Checked;
        var no=Button("取消");no.DialogResult=DialogResult.Cancel;f.CancelButton=no;Place(f,no,320,218,108,36);
        if(f.ShowDialog(this)!=DialogResult.OK||!match.Checked)return false;
        h.Pin=issue.Observed;try{store.Save();ShowDevice(h);foreach(DataGridViewRow row in grid.Rows)if(row.Tag==h)row.Cells[4].Value="已配置";return true;}catch{h.Pin="";throw new InvalidDataException("无法保存 SSH 指纹");}
    }
    readonly Func<Device,bool,bool,int,CancellationToken,string,Task<Report>> read=Collector.Read;
    readonly Func<string,bool> confirmRun=Ask;
    async Task Batch(List<Device> targets,bool testOnly){
        if(job!=null)return;if(targets.Count==0){Say("请先勾选要查询的服务器。");return;}
        var missing=targets.Where(x=>!x.Ready).ToList();var unverified=targets.Where(x=>x.Ready&&x.Pin==""&&!testOnly).ToList();
        var eligible=targets.Except(missing).Except(unverified).ToList();
        if(eligible.Count==0){foreach(var x in missing)Status(x,"缺少配置","请填写地址、用户名和密码");foreach(var x in unverified)Status(x,"待核验","请先测试连接并核对 SSH 主机指纹");Say($"没有可连接的主机。缺少配置 {missing.Count} 台，待核实 SSH 指纹 {unverified.Count} 台。\n请先保存右侧配置，首次使用 SSH 请点击测试连接。");return;}
        if(!testOnly){
            var hidden=targets.Count-grid.Rows.Cast<DataGridViewRow>().Count(r=>picked.Contains((Device)r.Tag!));
            if(!confirmRun($"已勾选 {targets.Count} 台，其中 {hidden} 台在当前筛选之外。\n将查询 {eligible.Count} 台，缺少配置 {missing.Count} 台，未核实 SSH 指纹 {unverified.Count} 台。\n\n并行数 {store.Parallelism}，单台限时 {store.Timeout} 秒。进程补充{(store.IncludeProcesses?"已开启":"已关闭")}。仅更新本轮成功读取的主机，其他记录标为上次结果，复制与导出也会保留标记。\n\n开始只读查询？"))return;
            foreach(var d in store.Hosts)d.Previous=d.CollectedAt!=null;
            hostOnly=false;filter.Clear();Reload();Switch(false);
        }
        job=new();var token=job.Token;BusyState();progress.Value=0;progress.Maximum=eligible.Count;watch.Restart();timer.Start();int done=0,ok=0,bad=0,warn=0;
        foreach(var x in missing)Status(x,"缺少配置","已跳过");foreach(var x in unverified)Status(x,"待核验","已跳过，请先测试连接");
        foreach(var x in eligible)Status(x,"等待中");
        void Update(){stage=$"完成 {done}/{eligible.Count}    成功 {ok}    失败 {bad}    待核查 {warn}    跳过 {targets.Count-eligible.Count}";Footer();}
        Update();var queue=new Queue<Device>(eligible);
        async Task Worker(){
            while(!token.IsCancellationRequested && queue.TryDequeue(out var h)){
                Status(h,testOnly?"测试中":"查询中");
                async Task<Report> Request()=>await Task.Run(()=>read(h,testOnly,store.IncludeProcesses,store.Timeout,token,store.AppNames),token);
                try{
                    Report report;
                    try{report=await Request();}
                    catch(PinNeeded first) when(testOnly&&!token.IsCancellationRequested){if(!VerifyPin(h,first))throw;report=await Request();}
                    token.ThrowIfCancellationRequested();
                    if(!testOnly){
                        if(report.Rows.Count==0&&report.ListenerSource==""&&report.Warning!="")
                            throw new InvalidDataException(report.Warning);
                        h.Rows=report.Rows;h.Listeners=report.Listeners??[];h.ListenerSource=report.ListenerSource;
                        h.CollectedAt=DateTimeOffset.Now;h.Previous=false;
                        if(h.Rows.Any(r=>r.NeedsReview(h)))
                            report=report with {Warning=(report.Warning+"，人工版本待复核").TrimStart('，')};
                    }
                    if(report.Warning!="")warn++;else ok++;
                    Status(h,testOnly?"连接成功":report.Warning!=""?"待核查":"成功",report.Actual+(testOnly?"":$"   {report.Rows.Count} 条服务   "+report.Warning));
                    if(!testOnly){
                        int matched=h.Rows.Count(r=>selectedKinds.Contains(r.Display(h).Kind));
                        Log(h.Name+$"    勾选分类 {matched} 条，共 {h.Rows.Count} 条，进程补充 {h.Rows.Count(r=>r.Source is "进程" or "Java 进程")} 条");
                        if(h.ListenerSource!="")Log(h.Name+$"    本机端口 {h.Listeners.Select(p=>(p.Protocol,p.Port)).Distinct().Count()} 个协议/端口组合，{h.Listeners.Count} 条绑定及归属记录，来源 {h.ListenerSource}");
                        RenderResults();
                    }
                }catch(Exception e){
                    if(token.IsCancellationRequested)Status(h,"已停止");
                    else{bad++;Status(h,e is PinNeeded p?(p.Changed?"指纹变化":"待核验"):"失败",Collector.Error(e));}
                }
                done++;progress.Value=done;Update();
            }
        }
        try{await Task.WhenAll(Enumerable.Range(0,Math.Min(store.Parallelism,eligible.Count)).Select(_=>Worker()));}
        finally{
            foreach(var pending in queue)Status(pending,"未执行");
            watch.Stop();timer.Stop();Update();if(token.IsCancellationRequested)stage="已停止    "+stage;else stage+="    用时 "+watch.Elapsed.ToString(@"mm\:ss");
            if(!testOnly&&store.Hosts.Any(h=>h.Previous))stage+=$"    上次结果 {store.Hosts.Count(h=>h.Previous)} 台";
            Log(stage);Footer();job.Dispose();job=null;BusyState();if(testOnly||(!store.Hosts.Any(h=>h.Rows.Count!=0)&&(bad>0||warn>0)))Switch(true);
            else if(store.Hosts.Any(h=>h.Rows.Count!=0)&&VisibleResults().Count==0){stage="当前筛选无结果，请调整勾选分类或搜索条件";Footer();}
            if(exitWhenDone)Close();
        }
    }
}
