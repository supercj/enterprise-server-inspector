using static Inventory.UI;
namespace Inventory;
internal sealed partial class MainForm
{
    void LoadLegacy(){
        using var file=new OpenFileDialog{Filter="加密配置 (*.dpapi)|*.dpapi",Title="选择旧版 Linux 加密配置",CheckFileExists=true};
        if(file.ShowDialog(this)!=DialogResult.OK)return;
        var source=file.FileName;
        if(!Ask("从选定的本机配置复制已配置的 Linux 地址、账号、加密密码和 SSH 指纹？仅填充空白主机或新增主机，跳过已有配置和重复地址。不会连接服务器或修改旧版。"))return;
        try{
            var list=store.MergeV1(source);int changed=list.Count(h=>!store.Hosts.Contains(h));
            if(changed==0){Say("没有可新增的 Linux 配置。已有配置、重复地址和未填写地址的旧记录会跳过。");return;}
            store.Save(list);picked.Clear();selected=null;group="";loading=true;search.Clear();Reload();RenderResults();
            stage=$"已从旧版导入 {changed} 台 Linux 主机，请核对地址和指纹";Log(stage);Footer();
        }catch{Say("无法导入旧版配置。请核实登录账号和原配置文件。旧版不会被修改。");}
    }
    void ReviewSelected(){
        if(job!=null||dirty||results.CurrentRow?.Tag is not ServiceRow row)return;
        var host=store.Hosts.Single(h=>h.Name==row.Host);
        var raw=host.Rows.First(r=>r.Key==row.Key);
        var prior=raw.ReviewFor(host);
        using var dlg=Box("校对服务信息",554,410);
        Place(dlg,Label(row.Host+"   /   "+row.Service+"   ·   "+row.Source,10.4f,true,Blue),20,12,512,38);
        var kind=UI.Select(Catalog.Kinds);kind.SelectedItem=row.Kind;
        var purpose=UI.Text();purpose.Text=row.Purpose;purpose.MaxLength=120;
        var version=UI.Text("留空沿用自动识别的版本");version.Text=prior?.Version??"";version.MaxLength=60;
        Place(dlg,Label("服务分类"),20,61,102,32);Place(dlg,kind,129,61,397,32);
        Place(dlg,Label("用途概述"),20,107,102,32);Place(dlg,purpose,129,107,397,32);
        Place(dlg,Label("人工版本"),20,153,102,32);Place(dlg,version,129,153,397,32);
        Place(dlg,Label("自动版本  "+raw.Version,9.5f,false,Muted),20,194,505,28);
        var compBox=UI.Text();compBox.ReadOnly=true;compBox.Text=raw.Components==""?"未识别到 Spring Boot 内嵌 Tomcat / log4j 组件（非 Spring Boot 应用或读取受限）":raw.Components;Place(dlg,compBox,129,225,397,30);
        Place(dlg,Label("内嵌组件"),20,224,102,32);tip.SetToolTip(compBox,raw.Components==""?"非 Spring Boot JAR 或内嵌组件未识别":raw.Components);
        Place(dlg,Label(raw.NeedsReview(host)?"自动版本与原校对不一致。请核实后保存，或清空人工版本以沿用自动识别。":"仅在本机保存。多版本 Java 应用分别校对；自动版本变化时将提示复核。",9.4f,false,Muted),20,264,513,60);
        var clear=Button("恢复自动识别");clear.Enabled=prior!=null;clear.DialogResult=DialogResult.Retry;Place(dlg,clear,20,346,138,36);
        var cancel=Button("取消");cancel.DialogResult=DialogResult.Cancel;dlg.CancelButton=cancel;Place(dlg,cancel,281,346,106,36);Accept(dlg,"保存校对",400,346);
        var response=dlg.ShowDialog(this);
        if(response is not (DialogResult.OK or DialogResult.Retry))return;
        var updated=response==DialogResult.Retry?null:new Review(kind.Text,string.IsNullOrWhiteSpace(purpose.Text)?"待确认":purpose.Text.Trim(),version.Text.Trim());
        try{SaveReview(host,raw,updated);stage=updated==null?"已恢复自动识别":"校对已保存在本机";Footer();Log(host.Name+"  "+stage);}
        catch{Say("校对保存失败，请检查本机配置路径。");}
    }
    void SaveReview(Device host,ServiceRow row,Review? value){
        var original=host.Reviews;
        host.Reviews=new(original);
        if(value==null){
            host.Reviews.Remove(row.Key);
            if(row.Key!=row.BaseKey&&host.Reviews.ContainsKey(row.BaseKey))
                host.Reviews[row.Key]=new("","","",Reset:true);
        }else host.Reviews[row.Key]=value with {AutoVersion=row.Version};
        try{store.Save();}catch{host.Reviews=original;throw;}
        RenderResults();
    }
}
