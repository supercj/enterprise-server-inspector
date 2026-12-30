using System.Security.Cryptography;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Inventory;
internal sealed class PinNeeded(string observed,bool changed):Exception(changed?"SSH 主机指纹变化，已拒绝登录":"请先核实 SSH 主机指纹"){
    public string Observed=>observed;
    public bool Changed=>changed;
}
internal static class Collector
{
    private const int Limit=4*1024*1024;
    internal static Report ParseLinux(string host,string text,bool test,string appNames=""){
        var business=appNames.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var lines=text.Replace("\r","").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length<2||lines[^1]!="END"||!lines[0].StartsWith("HOST\t"))throw new InvalidDataException("Linux 返回不完整");
        var actual=lines[0][5..];
        if(actual.Length is 0 or >255 || actual.Any(char.IsControl))throw new InvalidDataException("主机名格式异常");
        if(test&&lines.Length!=2)throw new InvalidDataException("测试连接返回异常");
        var packages=new Dictionary<string,HashSet<string>>();
        var builds=new Dictionary<string,SortedSet<string>>{
            ["nginx"]=new(StringComparer.Ordinal),["java"]=new(StringComparer.Ordinal),["node"]=new(StringComparer.Ordinal),
            ["redis-server"]=new(StringComparer.Ordinal),["mysql"]=new(StringComparer.Ordinal),["mariadb"]=new(StringComparer.Ordinal),
            ["mongod"]=new(StringComparer.Ordinal),["memcached"]=new(StringComparer.Ordinal),["apache2"]=new(StringComparer.Ordinal),
            ["haproxy"]=new(StringComparer.Ordinal),["caddy"]=new(StringComparer.Ordinal),["kibana"]=new(StringComparer.Ordinal)
        };
        var tcp=new SortedSet<int>();var udp=new SortedSet<int>();
        var listeners=new HashSet<Listener>();string socketSource="";
        var owners=new Dictionary<string,HashSet<(string Package,string Version)>>();
        var diskNginx=new SortedSet<string>(StringComparer.Ordinal);
        var javaPathVersions=new SortedSet<string>(StringComparer.Ordinal);
        var javaApps=new SortedSet<string>(StringComparer.Ordinal);
        var manifestVersions=new Dictionary<string,string>(StringComparer.Ordinal);
        var manifestConflict=new HashSet<string>(StringComparer.Ordinal);
        var embeddedLibs=new Dictionary<string,SortedSet<string>>(StringComparer.Ordinal);
        var standaloneApps=new HashSet<string>(StringComparer.Ordinal);
        var defaultModeApps=new HashSet<string>(StringComparer.Ordinal);
        var boundPorts=new Dictionary<(string Type,string Name),HashSet<(string Protocol,int Port)>>();
        var javaUnits=new SortedSet<string>(StringComparer.Ordinal);
        var agentNames=new SortedSet<string>(StringComparer.Ordinal);
        var incomplete=new HashSet<string>();
        var units=new HashSet<string>();var processes=new HashSet<string>();
        var warnings=new List<string>();
        foreach(var line in lines.Skip(1).SkipLast(1)){
            var p=line.Split('\t');
            if(p.Length<3||p.Skip(1).Any(s=>s.Length>256||s.Any(char.IsControl))||p[1].Length is 0 or >255)throw new InvalidDataException("Linux 数据格式异常");
            if(p.Length!=(p[0] switch{"SOCK"=>5,"OWN" or "JPORT" or "PGPORT" or "JLIB"=>4,_=>3}))throw new InvalidDataException("Linux 数据字段数异常");
            var key=p[1];
            switch(p[0]){
                case "VER":
                    if(!builds.TryGetValue(key,out var set)||p[2].Length>64||
                        !System.Text.RegularExpressions.Regex.IsMatch(p[2],key=="nginx"?@"^[0-9]{1,4}(\.[0-9]{1,4}){2,3}$":key=="node"?@"^[0-9]{1,4}(\.[0-9]{1,4}){2}$":IsNativeDirKey(key)?@"^[0-9]{1,4}\.[0-9]{1,4}(\.[0-9]{1,4})?$":@"^[0-9][0-9A-Za-z.+_-]*$"))
                        throw new InvalidDataException("版本元数据格式异常");
                    set.Add(p[2]);break;
                case "DISK":
                    if(key=="nginx"&&Match(p[2],@"\A[0-9]{1,4}(\.[0-9]{1,4}){2,3}\z"))diskNginx.Add(p[2]);
                    else if(key=="java"&&Match(p[2],@"\A1\.8\.0_[0-9]{1,8}\z"))javaPathVersions.Add(p[2]);
                    else throw new InvalidDataException("磁盘程序版本格式异常");
                    break;
                case "UNIT":
                    if(key!="java"||!Match(p[2],@"^[A-Za-z0-9][A-Za-z0-9_.@-]{0,119}$"))throw new InvalidDataException("进程归属格式异常");
                    javaUnits.Add(p[2]);break;
                case "AGENT":
                    if(key!="vm-agent"||!Match(p[2],@"^[A-Za-z0-9][A-Za-z0-9_.+-]{0,63}$"))throw new InvalidDataException("代理程序名称格式异常");
                    agentNames.Add(p[2]);break;
                case "OWN":
                    if((key is not ("nginx" or "java" or "vm-agent" or "vm-agent-unit" or "redis-server" or "mysql" or "mariadb" or "mongod" or "memcached" or "apache2" or "haproxy" or "caddy" or "rabbitmq-server" or "node" or "kibana")&&!Catalog.PostgresUnit(key))||!Match(p[2],@"^[A-Za-z0-9][A-Za-z0-9.+_-]{0,119}$")||!Match(p[3],@"^[A-Za-z0-9][A-Za-z0-9.+_~:-]{0,99}$")||(IsNativeOwnKey(key)&&!NativePackageMatches(key,p[2])))
                        throw new InvalidDataException("文件所属包格式异常");
                    if(Catalog.PostgresUnit(key)&&!Match(p[2],@"\A(?:postgresql[0-9]*-server|postgresql-[0-9]+(?:\.[0-9]+)?)\z"))
                        throw new InvalidDataException("PostgreSQL 服务端软件包名称异常");
                    if(!owners.TryGetValue(key,out var files))owners[key]=files=[];
                    files.Add((p[2],p[3]));break;
                case "JAPP":
                    if(!JavaIdentifier(key)||(p[2]!="-"&&!(p[2]=="standalone"&&Catalog.JavaApp(key).Name=="Nacos")))throw new InvalidDataException("Java 应用标识格式异常");
                    if(p[2]=="standalone"||key=="nacos-standalone")standaloneApps.Add(key);
                    else defaultModeApps.Add(key);
                    javaApps.Add(key);break;
                case "JMVER":
                    if(!JavaIdentifier(key)||!Match(p[2],@"^[0-9][0-9A-Za-z.+_-]{0,63}$"))throw new InvalidDataException("JAR 清单版本格式异常");
                    if(manifestVersions.TryGetValue(key,out var priorManifest)&&priorManifest!=p[2]){manifestVersions.Remove(key);manifestConflict.Add(key);}
                    else if(!manifestConflict.Contains(key))manifestVersions[key]=p[2];
                    break;
                case "JLIB":
                    if(!JavaIdentifier(key)||p[2] is not ("tomcat-embed-core" or "log4j-core" or "log4j")||!Match(p[3],@"^[0-9][0-9A-Za-z.+-]{0,63}$"))
                        throw new InvalidDataException("内嵌组件版本格式异常");
                    if(!embeddedLibs.TryGetValue(key,out var libset))embeddedLibs[key]=libset=new SortedSet<string>(StringComparer.Ordinal);
                    if(libset.Count<16)libset.Add(p[2]+" "+p[3]);
                    break;
                case "JPORT": case "PGPORT":
                    if(socketSource is not ("ss" or "netstat")||
                        !(p[0] switch{"JPORT"=>javaApps.Contains(key),_=>units.Contains(key)&&Catalog.PostgresUnit(key)})||
                        p[2] is not ("tcp" or "udp")||!ReadPort(p[3],out var assigned))
                        throw new InvalidDataException("按进程归属的端口格式异常");
                    if(!boundPorts.TryGetValue((p[0],key),out var portsForApp))boundPorts[(p[0],key)]=portsForApp=[];
                    portsForApp.Add((p[2],assigned));break;
                case "SOCKSRC":
                    if(socketSource!=""||key is not ("ss" or "netstat" or "proc")||p[2]!="-")throw new InvalidDataException("端口来源格式异常");
                    socketSource=key;break;
                case "SOCK":
                    if(socketSource==""||key is not ("tcp" or "udp")||!ReadPort(p[2],out var local)||
                       !Match(p[3],@"^[A-Za-z0-9.*:%_@-]{1,100}$")||!Match(p[4],@"^[A-Za-z0-9_.@+-]{1,64}$"))
                        throw new InvalidDataException("本机套接字格式异常");
                    listeners.Add(new(key,local,p[3],p[4]));break;
                case "PORT":
                    if(key is not ("tcp" or "udp")||!ReadPort(p[2],out var port))
                        throw new InvalidDataException("监听端口格式异常");
                    (key=="tcp"?tcp:udp).Add(port);break;
                case "PKG":
                    if(!packages.TryGetValue(key,out var versions))packages[key]=versions=[];
                    if(!string.IsNullOrWhiteSpace(p[2]))versions.Add(p[2]);
                    break;
                case "ROW":units.Add(key);break;
                case "APP":processes.Add(key);break;
                case "WARN":incomplete.Add(key);warnings.Add(key switch{
                    "java-limit"=>"Java 应用超过 96 个，应用及端口归属不完整",
                    "postgres-unit-limit"=>"PostgreSQL 单元超过 32 个，实例详情不完整",
                    "postgres-process-limit"=>"PostgreSQL 候选进程超过 24 个，版本核对不完整",
                    "agent-limit"=>"代理候选进程超过 12 个，结果不完整",
                    "systemd"=>"systemd 列表不可用，可能缺少服务",
                    "process"=>"进程补充不可用",
                    "java-meta"=>"部分 Java 进程无法读取对应的运行时版本",
                    "java-exe"=>"Java 运行文件不可读，可能受 SSH 账号权限限制或进程已退出",
                    "java-image"=>"Java 运行文件与磁盘路径无法核对，可能已更新或位于隔离环境",
                    "java-release"=>"Java release 文件缺失、不可读或没有可识别版本，已尝试所属软件包及目录线索",
                    "java-app"=>"部分 Java 进程没有可读的 JAR 或已知启动标识，具体应用无法拆分",
                    "jar-tools"=>"目标机缺少 unzip 或 Python，未读取 JAR 清单与内嵌组件版本",
                    "jar-inspect-limit"=>"待核对 JAR 超过 32 个，部分 JAR 清单与内嵌组件未读取",
                    "jar-lib-limit"=>"内嵌组件记录超过上限，部分未列出",
                    "native-pkg"=>"部分原生运行服务未能取得所属软件包或路径版本（常见于源码安装到无版本号目录、包装脚本启动或权限受限），可核实后在服务上双击人工填写版本",
                    "native-limit"=>"待核对原生运行进程超过 64 个，部分所属包版本未读取",
                    "postgres-exe"=>"无法读取 PostgreSQL 运行文件所属服务端包，已检查对应的已安装包",
                    "nginx-meta"=>"部分 Nginx 进程无法读取对应的程序版本",
                    "nginx-exe"=>"当前 SSH 账号无法读取部分 Nginx 进程的运行文件，或进程已退出",
                    "nginx-banner"=>"部分 Nginx 运行文件未匹配到唯一版本标记，已尝试软件包和磁盘候选",
                    "vm-agent-meta"=>"vm-agent 未找到可读取的代理程序或服务文件所属包，请运维方核对安装来源",
                    "sockets"=>"ss、netstat 和内核套接字表均无法读取，不能判断本机端口是否开启",
                    "sockets-limit"=>"本机端口记录超过采集上限，结果不完整",
                    "sockets-format"=>"部分本机监听记录格式无法识别，结果不完整",
                    "packages"=>"无法查询软件包版本",
                    _=>"部分数据不可用"});break;
                default:throw new InvalidDataException("SSH 会话含额外输出");
            }
        }
        var sortedListeners=listeners.OrderBy(s=>s.Protocol).ThenBy(s=>s.Port).ThenBy(s=>s.Address,StringComparer.Ordinal).ThenBy(s=>s.Owner,StringComparer.Ordinal).ToList();
        var portText=FormatPorts(tcp,udp);
        var rows=new List<ServiceRow>();var registered=new HashSet<string>();
        bool hasPgUnits=units.Any(Catalog.PostgresUnit);
        string Assigned(string type,IEnumerable<string> names){
            var values=names.SelectMany(name=>boundPorts.TryGetValue((type,name),out var p)?p:[]).ToList();
            return FormatPorts(values.Where(p=>p.Protocol=="tcp").Select(p=>p.Port),values.Where(p=>p.Protocol=="udp").Select(p=>p.Port));
        }
        void Add(string name,bool process){
            var info=Catalog.Identify(name);
            if(business.Contains(name)&&info.Kind==Catalog.Unknown&&info.Purpose=="服务用途待确认")
                info=info with {Kind=Catalog.Business,Purpose="已登记的业务应用，具体用途待确认"};
            if(process&&registered.Contains(info.Id))return;
            bool instance=name.Contains('@')&&info.Id is "nginx" or "java";
            if(!process&&!instance)registered.Add(info.Id);
            var matches=info.Packages.Where(packages.ContainsKey).SelectMany(k=>packages[k]).Distinct().ToArray();
            var ver=matches.Length==1?matches[0]+"（安装包）":"待确认";
            if(IsNativeOwnKey(info.Id)){
                if(owners.TryGetValue(info.Id,out var runPkgs))
                    ver=string.Join(", ",runPkgs.Select(p=>p.Version).Distinct().Order(StringComparer.Ordinal))+"（运行文件所属包）";
                else if(info.Id!="node"&&IsNativeDirKey(info.Id)&&builds[info.Id].Count>0)
                    ver=string.Join(", ",builds[info.Id])+"（运行路径线索）";
            }
            if(info.Id=="node"&&builds["node"].Count>0)ver=string.Join(", ",builds["node"])+"（运行路径线索）";
            string ports="";
            if(!instance&&socketSource!=""&&!(info.Id=="postgresql"&&hasPgUnits)&&!(info.Id=="java"&&javaApps.Count>0)){
                // Exact process short name, or a built-in service alias. A templated unit requires its own mapping.
                var matching=sortedListeners.Where(s=>s.Owner!="-"&&!name.Contains('@')&&
                    (Catalog.SameService(name,s.Owner)||(name=="vm-agent"&&agentNames.Contains(s.Owner))||(info.Id=="rabbitmq-server"&&s.Owner=="beam.smp"&&owners.ContainsKey("rabbitmq-server"))||(info.Id=="kibana"&&(s.Owner=="node"||s.Owner=="nodejs")))).ToList();
                ports=FormatPorts(matching.Where(s=>s.Protocol=="tcp").Select(s=>s.Port),matching.Where(s=>s.Protocol=="udp").Select(s=>s.Port));
            }
            if(info.Id=="postgresql"){
                if(owners.TryGetValue(hasPgUnits?name:"postgresql",out var pkgs)){
                    var versions=pkgs.Select(p=>p.Version).Distinct().ToArray();
                    ver=versions.Length==1?versions[0]+"（运行文件所属包）":"服务端包版本不一致";
                }else if(matches.Length>1)ver="服务端包版本不一致";
                else if(matches.Length==0)ver="未取得服务端版本";
                if(hasPgUnits)ports=Assigned("PGPORT",[name]);
                if(ports=="")ports=socketSource==""?"未取得监听数据":"未匹配该实例端口";
            }
            if(name=="vm-agent"){
                var agentOwners=owners.GetValueOrDefault(name);
                var unitOwners=owners.GetValueOrDefault("vm-agent-unit");
                var evidence=agentOwners?.Count==1?agentOwners.Single():unitOwners?.Count==1?unitOwners.Single():default;
                if(evidence.Package!=null){
                    bool binary=agentOwners?.Count==1;
                    var evidenceText=binary?"运行文件所属包":"服务文件所属包";
                    ver=$"{evidence.Version}（{evidenceText}）";
                    var agent=binary?Catalog.AgentPurpose(evidence.Package):null;
                    info=info with {Kind=agent==null?Catalog.Unknown:Catalog.Ops,Purpose=agent??$"代理服务，{evidenceText} {evidence.Package}，具体职责未核实"};
                }else if(incomplete.Contains("vm-agent-meta"))ver="未取得版本元数据";
                if(info.Kind==Catalog.Unknown&&agentNames.Count>0)info=info with {Purpose=$"代理进程 {string.Join("、",agentNames)}，具体职责未核实"};
            }
            if(!instance&&info.Id is "nginx" or "java"){
                var versions=builds[info.Id];
                if(versions.Count>0)ver=string.Join(" / ",versions)+(info.Id=="java"?"（运行时）":"（程序）");
                if(info.Id=="nginx"){
                    if(versions.Count==0&&owners.TryGetValue("nginx",out var pkgs)&&pkgs.Count==1)
                        ver=pkgs.Single().Version+"（运行文件所属包）";
                    else if(versions.Count==0&&matches.Length==0&&diskNginx.Count==1)
                        ver=diskNginx.Single()+"（磁盘候选，非运行证据）";
                    else if(versions.Count==0&&(socketSource!=""||incomplete.Contains("nginx-meta")||incomplete.Contains("sockets"))&&ver=="待确认")
                        ver=diskNginx.Count>1||matches.Length>1?"候选版本不一致":"未取得程序版本";
                    if(ports=="")ports=portText!=""?portText:socketSource==""?"未取得监听数据":"未见 Nginx 归属";
                }else{
                    if(versions.Count==0&&owners.TryGetValue("java",out var javaPkgs)&&javaPkgs.Count>0)
                        ver=string.Join(", ",javaPkgs.Select(p=>p.Version).Distinct().Order(StringComparer.Ordinal))+"（运行文件所属包）";
                    if(versions.Count==0&&ver=="待确认"&&javaPathVersions.Count>0)
                        ver=string.Join(", ",javaPathVersions)+"（目录名线索）";
                    if(versions.Count==0&&ver=="待确认"&&incomplete.Contains("java-release"))ver="未读到 Java 版本文件";
                    if(versions.Count==0&&ver=="待确认"&&(incomplete.Contains("java-exe")||incomplete.Contains("java-image")))ver="无法核对运行文件";
                    if(javaApps.Count>0){
                        info=info with {Kind=Catalog.Middleware,Purpose="Java 运行环境，已识别的应用各自列出"};
                        ports="见各应用或本机端口";
                    }else if(javaUnits.Count>0){
                        var unitsText=string.Join("、",javaUnits.Take(8))+(javaUnits.Count>8?" 等":"");
                        info=info with {Purpose="Java 运行进程，已识别所属单元 "+unitsText+"。业务版本需独立核实"};
                    }else if(versions.Count>0){
                        info=info with {Purpose="Java 运行进程，未识别对应的业务应用"};
                    }
                }
            }
            rows.Add(new(host,name,info.Purpose,ver,info.Kind,process?"进程":"systemd",ports));
        }
        foreach(var n in units.Order(StringComparer.Ordinal))Add(n,false);
        foreach(var n in processes.Order(StringComparer.Ordinal))Add(n,true);
        var applications=javaApps.Select(id=>{
            var bi=Catalog.JavaApp(id);
            bool fromManifest=bi.Version==""&&manifestVersions.TryGetValue(id,out var mv);
            return (Id:id,Name:bi.Name,Purpose:bi.Purpose,Kind:bi.Kind,Version:fromManifest?manifestVersions[id]:bi.Version,FromManifest:fromManifest);
        });
        foreach(var product in applications.GroupBy(a=>a.Name,StringComparer.OrdinalIgnoreCase))
        foreach(var app in product.GroupBy(a=>a.Version)){
            var first=app.First();
            var ports=Assigned("JPORT",app.Select(a=>a.Id));
            var purpose=app.All(a=>standaloneApps.Contains(a.Id)&&!defaultModeApps.Contains(a.Id))?Catalog.JavaApp("nacos-standalone").Purpose:first.Purpose;
            var evidence=app.All(a=>KafkaBrokerIdentifier(a.Id)||ZooKeeperIdentifier(a.Id))?"（类路径 JAR 文件名）":app.All(a=>a.FromManifest)?"（JAR 清单）":"（JAR 文件名）";
            var comps=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var a in app)if(embeddedLibs.TryGetValue(a.Id,out var libs))foreach(var lib in libs)if(comps.Count<24)comps.Add(lib);
            rows.Add(new(host,first.Name,purpose,first.Version==""?"未取得应用版本":first.Version+evidence,first.Kind,"Java 进程",
                ports!=""?ports:socketSource==""?"未取得监听数据":"未匹配该进程端口") { Instance=first.Version, Components=FormatComponents(comps) });
        }
        if(rows.Any(r=>Catalog.Identify(r.Service).Id=="nginx"&&r.Ports=="未取得监听数据")&&!incomplete.Contains("sockets"))warnings.Add("未读到 Nginx 监听端口，请核对进程可见性及 ss 或 netstat 可用性");
        if(rows.Any(r=>Catalog.Identify(r.Service).Id=="nginx"&&r.Version is "待确认" or "未取得程序版本" or "候选版本不一致"))warnings.Add("Nginx 运行版本缺少可靠证据，请核对运行文件读取权限及安装台账");
        if(rows.Any(r=>r.Ports=="未见 Nginx 归属"))warnings.Add("未看到能归属 Nginx 的监听，请查看本机端口及无归属记录");
        if(rows.Any(r=>Catalog.Identify(r.Service).Id=="java"&&r.Version=="待确认"))warnings.Add("Java 版本待确认，请核对运行时 release 文件及账号读取权限");
        if(rows.Any(r=>Catalog.Identify(r.Service).Id=="postgresql"&&r.Version=="未取得服务端版本"))warnings.Add("未取得 PostgreSQL 服务端包版本，可能是源码安装或账号无法核对运行文件");
        if(sortedListeners.Any(s=>s.Owner=="-"))warnings.Add("部分监听的所属进程不可见，端口已单独列出");
        if(!test&&rows.Count==0)warnings.Add("未读取到运行服务");
        var sourceLabel=socketSource=="proc"?"/proc/net":socketSource;
        bool partial=incomplete.Contains("sockets-limit")||incomplete.Contains("sockets-format");
        bool failed=incomplete.Contains("sockets");
        bool blind=sortedListeners.Any(s=>s.Owner=="-");
        for(int i=0;i<rows.Count;i++){
            var row=rows[i];
            string value=row.Ports;
            if(failed)value="采集失败";
            else if(partial)value=(value==""?"未匹配":value)+"（部分结果）";
            else if(blind&&value=="")value="部分归属不可见";
            if(value!=row.Ports)rows[i]=row with {Ports=value};
        }
        return new(actual,rows,string.Join("，",warnings.Distinct()),sortedListeners,partial?sourceLabel+"（部分结果）":sourceLabel);
    }
    static string FormatComponents(SortedSet<string> values){
        if(values.Count==0)return "";
        int Rank(string k)=>k switch{"tomcat-embed-core"=>0,"log4j-core"=>1,_=>2};
        return string.Join("; ",values.GroupBy(c=>c.Split(' ')[0]).OrderBy(g=>Rank(g.Key)).ThenBy(g=>g.Key,StringComparer.Ordinal)
            .Select(g=>g.Key+" "+string.Join(", ",g.Select(c=>c[(c.IndexOf(' ')+1)..]).Order(StringComparer.Ordinal))));
    }
    static bool IsNativeOwnKey(string key)=>key is "redis-server" or "mysql" or "mariadb" or "mongod" or "memcached" or "apache2" or "haproxy" or "caddy" or "rabbitmq-server" or "node" or "kibana";
    static bool IsNativeDirKey(string key)=>key is "redis-server" or "mysql" or "mariadb" or "mongod" or "memcached" or "apache2" or "haproxy" or "caddy" or "kibana";
    static bool NativePackageMatches(string key,string package)=>key switch{
        "redis-server"=>Match(package,@"\A(redis[0-9]*(-server)?|rh-redis[0-9]+-redis)\z"),
        "mysql"=>package is "mysql-server" or "mysql-community-server" or "percona-server-server",
        "mariadb"=>package is "mariadb-server" or "MariaDB-server",
        "mongod"=>package is "mongodb-org-server" or "mongodb-server" or "mongodb-server-core",
        "memcached"=>package=="memcached",
        "apache2"=>Match(package,@"\A(httpd|apache2|httpd[0-9]+-httpd)\z"),
        "haproxy"=>Match(package,@"\Ahaproxy[0-9]*\z"),
        "caddy"=>package=="caddy",
        "rabbitmq-server"=>package=="rabbitmq-server",
        "node"=>package is "nodejs" or "node",
        "kibana"=>package=="kibana",
        _=>false};
    static bool ZooKeeperIdentifier(string value)=>Match(value,@"\Azookeeper\.ZK(?:@[0-9]+(?:\.[0-9]+)+(?:[.+_-][A-Za-z0-9]+)*)?\z");
    static bool JavaIdentifier(string value)=>value=="nacos-standalone"||KafkaBrokerIdentifier(value)||ZooKeeperIdentifier(value)||Match(value,@"\A[A-Za-z0-9][A-Za-z0-9_.+-]{0,123}\.jar\z");
    static bool KafkaBrokerIdentifier(string value)=>value=="kafka.Kafka"||(value.Length<=76&&
        Match(value,@"\Akafka\.Kafka@[0-9]+(?:\.[0-9]+)+(?:[.+_-][A-Za-z0-9]+)*\z"));
    static bool Match(string value,string pattern)=>System.Text.RegularExpressions.Regex.IsMatch(value,pattern,System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static bool ReadPort(string value,out ushort port)=>ushort.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out port)&&port!=0;
    static string FormatPorts(IEnumerable<int> tcp,IEnumerable<int> udp){
        static string Format(string protocol,IEnumerable<int> ports){var list=ports.Distinct().Order().ToArray();return list.Length==0?"":protocol+" "+string.Join(", ",list);}
        return string.Join(" / ",new[]{Format("TCP",tcp),Format("UDP",udp)}.Where(s=>s!=""));
    }
    internal static async Task<Report> Read(Device h,bool test,bool apps,int seconds,CancellationToken stop,string appNames){
        h.Validate();if(!h.Ready)throw new InvalidDataException("连接配置不完整");
        var names=!test&&apps?Store.NormalizeApps(appNames):"";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try{return await Linux(h,test,apps,timeout.Token,names);}
        catch(OperationCanceledException) when(!stop.IsCancellationRequested){throw new TimeoutException();}
    }
    internal static bool Trusted(string saved,string received)=>saved.Length!=0 && StringComparer.Ordinal.Equals(saved,received);
    static async Task<Report> Linux(Device d,bool test,bool apps,CancellationToken token,string names){
        byte[] password=d.Unlock();
        try{
            using var auth=new PasswordAuthenticationMethod(d.User,password);
            var ci=new ConnectionInfo(d.Address,d.Port,d.User,auth){Timeout=TimeSpan.FromSeconds(12),RetryAttempts=1};
            using var client=new SshClient(ci);
            string? rejected=null;
            client.HostKeyReceived+=(_,e)=>{
                var presented="SHA256:"+e.FingerPrintSHA256;
                e.CanTrust=Trusted(d.Pin,presented);
                if(!e.CanTrust)rejected=presented;
            };
            try{await client.ConnectAsync(token);}catch when(rejected!=null){throw new PinNeeded(rejected,d.Pin!="");}
            token.ThrowIfCancellationRequested();
            string script=test?"printf 'HOST\\t%s\\nEND\\n' \"$(uname -n)\"":Store.Resource("Linux.sh");
            // Only validated short names may enter the one quoted positional value.
            using var cmd=client.CreateCommand("sh -c '"+script.Replace("'","'\\''")+"' inventory "+(apps?"apps":"units")+" '"+names+"'");
            // Closing this client's connection cancels the read without signalling a target service.
            var running=cmd.ExecuteAsync(CancellationToken.None);
            try{await running.WaitAsync(token);}catch(OperationCanceledException){client.Disconnect();throw;}
            if(cmd.ExitStatus!=0){
                string err=(cmd.Error??"").Replace("\r"," ").Replace("\n"," ").Trim();
                if(err.Length>180)err=err[..180];
                throw new InvalidDataException("SSH 已连接，读取失败（远端退出码 "+(cmd.ExitStatus?.ToString()??"未知")+(err.Length>0?"，错误输出："+err:"；请检查 sh 兼容性或命令权限")+"）");
            }
            var response=cmd.Result;if(response.Length>Limit)throw new InvalidDataException("返回超过读取上限");
            return ParseLinux(d.Name,response,test,names);
        }finally{CryptographicOperations.ZeroMemory(password);}
    }
    internal static string Error(Exception ex)=>ex switch{
        InvalidDataException or PinNeeded=>ex.Message,
        TimeoutException or SshOperationTimeoutException=>"连接或查询超时",
        SshAuthenticationException=>"SSH 认证失败，请核对账号和密码登录策略",
        SshException=>"SSH 会话失败，请核对服务和算法兼容性",
        System.Net.Sockets.SocketException=>"连接失败，请核对地址及网络",
        CryptographicException=>"当前用户无法解密，请重新配置",
        OperationCanceledException=>"已停止",_=>"查询失败（"+ex.GetType().Name+"）"};
}
