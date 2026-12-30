using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Inventory;

internal sealed class Device
{
    public string Name { get; set; }="";
    public string Group { get; set; }="其他";
    public string OS { get; set; }="Linux";
    public string Address { get; set; }="";
    public string User { get; set; }="";
    public int Port { get; set; }=22;
    public string Pin { get; set; }="";
    public string Secret { get; set; }="";
    public Dictionary<string,Review> Reviews {get;set;}=new();
    [JsonIgnore] public string Protocol=>"SSH";
    [JsonIgnore] public bool Ready=>Address!="" && User!="" && Secret!="";
    [JsonIgnore] public string Status {get;set;}="未查询";
    [JsonIgnore] public string Message {get;set;}="";
    [JsonIgnore] public List<ServiceRow> Rows {get;set;}=[];
    [JsonIgnore] public List<Listener> Listeners {get;set;}=[];
    [JsonIgnore] public string ListenerSource {get;set;}="";
    [JsonIgnore] public DateTimeOffset? CollectedAt {get;set;}
    [JsonIgnore] public bool Previous {get;set;}
    [JsonIgnore] public string AgeLabel=>Previous?$"（上次结果 {CollectedAt:MM-dd HH:mm:ss}）":"";
    [JsonIgnore] public byte[] Binding=>Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{Name,OS,Address,Port.ToString(),User}));
    public Device Copy()=> (Device)MemberwiseClone();
    public void ClearResult(){Rows=[];Listeners=[];ListenerSource="";Status="未查询";Message="";CollectedAt=null;Previous=false;}
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>100||Name.Any(char.IsControl)||OS!="Linux"||Port is <1 or >65535) throw new InvalidDataException("请检查主机名称、平台和端口。");
        if(Address.Length>0){
            var ip=IPAddress.TryParse(Address,out var addr);
            if(ip && (addr!.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || addr.ToString()!=Address || addr.GetAddressBytes()[0] is 0 or >=224))throw new InvalidDataException("请使用单台主机的标准 IPv4 地址。");
            if(!ip && (!Regex.IsMatch(Address,@"^(?=.{1,253}$)(?=.*[A-Za-z])[A-Za-z0-9](?:[a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?)*$")|| Uri.CheckHostName(Address)!=UriHostNameType.Dns)) throw new InvalidDataException("请填写单台服务器的 IPv4 地址或 DNS 名称。");
        }
        if(User.Length>160||User.Any(char.IsControl))throw new InvalidDataException("请检查用户名。");
        if(Pin!=""&&!Regex.IsMatch(Pin,@"^SHA256:[a-zA-Z0-9+/]{43}$"))throw new InvalidDataException("SSH 指纹应为 SHA256: 开头的完整主机指纹。");
    }
    public void Update(string address,int port,string user,string password,string pin)
    {
        bool other=Address!=address||Port!=port;
        if(other || user!=User || (Pin!="" && Pin!=pin))Reviews=new();
        if(other || user!=User || (Pin!="" && Pin!=pin))Secret="";
        if(other && pin==Pin)pin="";
        Address=address;Port=port;User=user;Pin=pin;
        Validate();
        if(password!="") {
            if(Address==""||User=="")throw new InvalidDataException("保存密码前请先填写地址和用户名。");
            var bytes=Encoding.UTF8.GetBytes(password);
            try{Secret=Convert.ToBase64String(ProtectedData.Protect(bytes,Binding,DataProtectionScope.CurrentUser));}
            finally{CryptographicOperations.ZeroMemory(bytes);}
        }
        ClearResult();
    }
    public byte[] Unlock()=>ProtectedData.Unprotect(Convert.FromBase64String(Secret),Binding,DataProtectionScope.CurrentUser);
}
internal record Review(string Kind,string Purpose,string Version,string? AutoVersion=null,bool Reset=false);
internal record ServiceRow(string Host,string Service,string Purpose,string Version,string Kind="待确认",string Source="systemd",string Ports=""){
    internal string ExportPurpose=>Ports==""?Purpose:$"{Purpose}（监听端口 {Ports}）";
    static string SingleLine(string s)=>s.ReplaceLineEndings(" ").Replace('\t',' ').Trim();
    internal string CopyName=>SingleLine(Service);
    static string CopyVersion(string value){
        var version=SingleLine(value);
        int marker=version.IndexOf('（');
        string notes=marker<0?"":version[marker..];
        if(marker>=0)version=version[..marker].TrimEnd();
        var source=Regex.Match(notes,@"\A（(安装包|运行文件所属包|服务文件所属包|程序|运行时|JAR 文件名|类路径 JAR 文件名|JAR 清单|运行路径线索)）");
        if(source.Success)notes=notes[source.Length..];
        if(version is "" or "待确认" or "未取得应用版本" or "未取得程序版本" or "未取得服务端版本" or "未取得版本元数据")
            version="无";
        string[] versions=version.Split([" / ",", "],StringSplitOptions.None);
        if(source.Groups[1].Value is "安装包" or "运行文件所属包" or "服务文件所属包"){
            // Remove identifiable Enterprise Linux release tags only from package metadata.
            for(int i=0;i<versions.Length;i++)
                versions[i]=Regex.Replace(versions[i],@"-[0-9]+(?:\.[0-9]+)*\.el[0-9]+(?:[._][0-9]+)*\z","");
        }
        return string.Join(", ",versions.Distinct(StringComparer.Ordinal))+notes;
    }
    internal string CopyLine{
        get{
            var ports=SingleLine(Ports);
            if(ports is "" or "见各应用或本机端口") ports="无";
            else if(ports=="见各应用或本机端口（部分结果）") ports="无（部分结果）";
            else if(Regex.IsMatch(ports,@"^(?:(?:TCP|UDP) )?\d+(?:,\s*\d+)*(?:\s*/\s*(?:TCP|UDP) \d+(?:,\s*\d+)*)*$")){
                var numbers=Regex.Matches(ports,@"\d+")
                    .Select(m=>int.Parse(m.Value,System.Globalization.CultureInfo.InvariantCulture)).Distinct().Order();
                ports=string.Join(", ",numbers);
            }
            return $"{CopyName}版本：{CopyVersion(Version)} 端口：{ports}";
        }
    }
    internal string Instance {get;init;}="";
    internal string Components {get;init;}="";
    internal string BaseKey=>Source+"/"+Service;
    internal string Key=>Instance==""?BaseKey:BaseKey+"/"+Instance;
    internal Review? ReviewFor(Device h){
        var r=h.Reviews.GetValueOrDefault(Key) ?? h.Reviews.GetValueOrDefault(BaseKey);
        return r?.Reset==true?null:r;
    }
    internal bool NeedsReview(Device h)=>ReviewFor(h) is {Version.Length: >0} r &&
        r.AutoVersion!=Version && r.Version!=Version && Version is not ("待确认" or "未取得应用版本" or "未取得程序版本" or "未取得服务端版本" or "未取得版本元数据");
    internal ServiceRow Display(Device h){
        var r=ReviewFor(h);
        if(r==null)return h.Previous?this with {Version=Version+h.AgeLabel}:this;
        var shown=r.Version==""?Version:NeedsReview(h)?$"{Version}（原人工：{r.Version}，待复核）":r.Version+"（人工）";
        return this with {Kind=r.Kind,Purpose=r.Purpose,Version=shown+h.AgeLabel};
    }
}
internal record Listener(string Protocol,int Port,string Address,string Owner){
    internal string Scope=>Address is "*" or "0.0.0.0" or "::"?"通配绑定":
        System.Net.IPAddress.TryParse(Address,out var ip)&&System.Net.IPAddress.IsLoopback(ip)?"回环地址":"指定地址或接口";
}
internal record Report(string Actual,List<ServiceRow> Rows,string Warning="",List<Listener>? Listeners=null,string ListenerSource="");
internal sealed class Store(string path)
{
    internal static readonly JsonSerializerOptions Options=new(){PropertyNameCaseInsensitive=true};
    public List<Device> Hosts {get;private set;}=[];
    public int Parallelism {get;set;}=1;
    public bool IncludeProcesses {get;set;}=true;
    public int Timeout {get;set;}=60;
    public string AppNames {get;set;}="";
    internal record Settings(List<Device> Hosts,int Parallelism,int Timeout,bool IncludeProcesses,string AppNames="");
    internal static string NormalizeGroup(string group)=>group is "生产" or "测试"?group:"其他";
    internal static string NormalizeApps(string input){
        string[] names=input.Split([',','，',' '],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();
        if(names.Length>32||names.Any(name=>!Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,14}\z")))
            throw new InvalidDataException("最多填写 32 个进程短名，每个 1–15 个字符，以字母或数字开头，仅允许英文字母、数字、点、下划线或短横线。用逗号分隔，不能填写路径、参数或命令。");
        return string.Join(',',names);
    }
    internal static string Resource(string file){using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Inventory."+file)??throw new InvalidDataException(file);using var reader=new StreamReader(stream);return reader.ReadToEnd().Replace("\r","");}
    public void Load(){
        if(!File.Exists(path)){
            Hosts=JsonSerializer.Deserialize<List<Device>>(Resource("hosts.json"),Options)!;

        }else{
            var cfg=JsonSerializer.Deserialize<Settings>(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser))!;
            Hosts=cfg.Hosts;Parallelism=Math.Clamp(cfg.Parallelism,1,3);Timeout=Math.Clamp(cfg.Timeout,15,120);IncludeProcesses=cfg.IncludeProcesses;
            AppNames=NormalizeApps(cfg.AppNames);
        }
        Check(Hosts);
    }
    internal static void Check(List<Device> list){
        foreach(var h in list)h.Validate();
        if(list.GroupBy(h=>h.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw new InvalidDataException("服务器名称重复，请核对清单。");
        var dup=list.Where(h=>h.Address!="").GroupBy(h=>$"{h.Address}:{h.Port}",StringComparer.OrdinalIgnoreCase).FirstOrDefault(g=>g.Count()>1);
        if(dup!=null)throw new InvalidDataException("同一地址和端口不能重复配置。请核对 "+string.Join("、",dup.Select(x=>x.Name)));
    }
    public void Save(List<Device>? list=null){
        var target=list??Hosts; Check(target);
        var blob=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Settings(target,Parallelism,Timeout,IncludeProcesses,NormalizeApps(AppNames))),null,DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{ File.WriteAllBytes(temp,blob); File.Move(temp,path,true); Hosts=target; }
        finally{if(File.Exists(temp)) File.Delete(temp);}
    }
    // Old password blobs stay encrypted. Never alter the original store or replace configured entries.
    internal List<Device> MergeV1(string oldPath){
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(oldPath),null,DataProtectionScope.CurrentUser);
        try{
            using var doc=JsonDocument.Parse(bytes);
            var list=Hosts.ToList();
            foreach(var node in doc.RootElement.GetProperty("Hosts").EnumerateArray()){
                if(node.GetProperty("OS").GetString()!="Linux")continue;
                var h=node.Deserialize<Device>()!;h.Group=NormalizeGroup(h.Group);
                if(h.Address=="")continue;
                var i=list.FindIndex(x=>x.Name.Equals(h.Name,StringComparison.OrdinalIgnoreCase));
                if(i>=0 && (list[i].Address!=""||list[i].User!=""||list[i].Secret!=""||list[i].Pin!=""||list[i].Port!=22))continue;
                if(list.Any(x=>x.Address.Equals(h.Address,StringComparison.OrdinalIgnoreCase)&&x.Port==h.Port))continue;
                h.Validate();
                if(i<0)list.Add(h);else list[i]=h;
            }
            Check(list);return list;
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal List<Device> Import(string file){
        using var parser=new TextFieldParser(file,Encoding.UTF8,true){HasFieldsEnclosedInQuotes=true};parser.SetDelimiters(",");
        var keys=parser.ReadFields()??[];
        int Find(params string[] names)=>Array.FindIndex(keys,k=>names.Contains(k.Trim(),StringComparer.OrdinalIgnoreCase));
        int name=Find("Name","服务器名称"),os=Find("OS","系统"),group=Find("Group","分组"),ip=Find("Address","IP","IP 地址"),port=Find("Port","端口"),user=Find("UserName","用户名"),pin=Find("Fingerprint","指纹");
        if(name<0||os<0||ip<0||keys.Length!=new[]{name,os,group,ip,port,user,pin}.Count(i=>i>=0))throw new InvalidDataException("请使用配套 CSV 清单，不支持密码或额外列。");
        var list=Hosts.ToList();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(!parser.EndOfData){
            var cols=parser.ReadFields()??[];
            if(cols.Length!=keys.Length)throw new InvalidDataException("某行列数不匹配，请检查 CSV。");
            string At(int i)=>i<0?"":cols[i].Trim();
            if(At(os)!="Linux")throw new InvalidDataException("仅支持 Linux 清单。请核对系统列。");
            var n=At(name); if(!seen.Add(n))throw new InvalidDataException("同一文件出现重复名称。");
            var idx=list.FindIndex(x=>x.Name.Equals(n,StringComparison.OrdinalIgnoreCase));
            var d=idx<0?new Device{Name=n,OS=At(os),Group=NormalizeGroup(At(group))}:list[idx].Copy();
            if(d.OS!=At(os))throw new InvalidDataException("已有主机的系统不一致，请核对 "+n);
            var p=At(port)==""?d.Port:int.Parse(At(port));
            if(idx>=0 && d.Secret!="" && (At(ip)!="" && At(ip)!=d.Address || At(user)!="" && At(user)!=d.User || p!=d.Port || At(pin)!="" && At(pin)!=d.Pin))throw new InvalidDataException(n+" 已有凭据，请在右侧单独修改连接信息。");
            if(idx>=0 && d.Pin!="" && At(pin)!="" && At(pin)!=d.Pin)throw new InvalidDataException(n+" 已核实过指纹，请在右侧单独核对后修改。");
            if(idx>=0 && (d.Secret!="" || ((At(ip)==""||At(ip)==d.Address) && p==d.Port && (At(user)==""||At(user)==d.User) && (At(pin)==""||At(pin)==d.Pin))))continue;
            d.Update(At(ip)==""?d.Address:At(ip),p,At(user)==""?d.User:At(user),"",At(pin)==""?d.Pin:At(pin));
            if(idx<0)list.Add(d);else list[idx]=d;
        }
        Check(list);return list;
    }
}
