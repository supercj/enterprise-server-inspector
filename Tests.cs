#if QA
using System.IO.Compression;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Text;
namespace Inventory;
internal static class Tests
{
    internal static Report Sample(string host="example-route-01"){
        var names="auditd chronyd crond dbus getty@tty1 gssproxy irqbalance lvm2-lvmetad polkit postfix rpcbind rsyslog snmpd sshd systemd-journald systemd-logind systemd-udevd tuned vm-agent".Split(' ');
        return Collector.ParseLinux(host,"HOST\tqa\n"+string.Concat(names.Select(n=>"ROW\t"+n+"\t-\n"))+"END\n",false);
    }
    internal static Report RabbitSample(string host)=>Collector.ParseLinux(host,
        "HOST\tqa\nROW\tpostfix\t-\nROW\trabbitmq-server\t-\nAPP\tjava\t-\nJAPP\tapollo-portal.jar\t-\nJAPP\tapollo-service.jar\t-\n"+
        "OWN\tjava\tjava-1.8.0-openjdk-headless\t1.8.0.262.b10-0.el7_8\nSOCKSRC\tss\t-\n"+
        "SOCK\ttcp\t8070\t*\tjava\nSOCK\ttcp\t8080\t*\tjava\nSOCK\ttcp\t8090\t*\tjava\n"+
        "JPORT\tapollo-portal.jar\ttcp\t8070\nJPORT\tapollo-service.jar\ttcp\t8080\nJPORT\tapollo-service.jar\ttcp\t8090\n"+
        "PKG\tpostfix\t2.10.1-9.el7\nPKG\trabbitmq-server\t3.8.7-1.el7\nEND\n",false);
    internal static int Run(){
        var dir=Path.GetFullPath("qa");Directory.CreateDirectory(dir);var record=Path.Combine(dir,"tests.log");File.WriteAllText(record,"");
        void Check(bool ok,string msg){File.AppendAllText(record,(ok?"PASS ":"FAIL ")+msg+"\n");if(!ok)throw new InvalidOperationException(msg);}
        try{
            var path=Path.Combine(dir,Guid.NewGuid()+".dpapi");var s=new Store(path);s.Load();
            Check(s.Hosts.Count==0,"public default opens with no hosts");
            s.Save(Enumerable.Range(1,25).Select(i=>new Device {
                Name=i==11?"example-11":i==12?"example-rabbit-01":i>15?$"example-test-{i}":$"example-{i:00}",
                Group=i>15?"测试":"生产"
            }).ToList());
            string demo=Guid.NewGuid()+"中文!";var d=s.Hosts[0];d.Update("192.0.2.8",22,"demo",demo,"SHA256:"+new string('A',43));s.Save();s.Load();d=s.Hosts[0];
            Check(Encoding.UTF8.GetString(d.Unlock())==demo&&!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(d.Address),"DPAPI roundtrip current user, encrypted configuration");
            var changed=d.Copy();changed.Address="192.0.2.10";bool failed=false;try{changed.Unlock();}catch(CryptographicException){failed=true;}Check(failed,"password binding");
            changed=d.Copy();changed.Update("192.0.2.33",22,"admin","","");Check(!changed.Ready,"changed target clears password");
            string csv=Path.Combine(dir,"import.csv");File.WriteAllText(csv,"Group,Name,OS,Address,UserName,Port,Fingerprint\n生产,example-11,Linux,192.0.2.9,reader,22,\n");
            var list=s.Import(csv);Check(list.Count==25&&list[10].Address=="192.0.2.9","CSV merge");
            foreach(string bad in new[]{"Group,Name,OS,Address,Password\n","Group,Name,OS,Address\n生产,demo,Linux,192.0.2.99;command","Group,Name,OS,Address\n生产,demo,Windows,192.0.2.8"}){
                File.WriteAllText(csv,bad);bool refused=false;try{s.Import(csv);}catch(InvalidDataException){refused=true;}Check(refused,"CSV invalid or duplicate rejected");
            }
            s.Save(list);
            var pin1="SHA256:"+new string('A',43);var pin2="SHA256:"+new string('B',43);
            Check(!Collector.Trusted("",pin1)&&!Collector.Trusted(pin2,pin1)&&Collector.Trusted(pin1,pin1),"SSH first connection and changed identity fail closed");
            var linux=list[10].Copy();linux.Update(linux.Address,22,linux.User,demo,pin1);linux.Update(linux.Address,22,linux.User,"",pin2);
            Check(!linux.Ready,"changed SSH identity clears old credential");
            Check(Collector.Error(new Exception(demo)).Contains(demo)==false,"untrusted exception message omitted");
            var oldFile=Path.Combine(dir,"legacy.dpapi");
            var mixed=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Hosts=new[]{d,new Device{OS="Windows",Name="Skip",Address="192.0.2.12"}}});
            var blob=ProtectedData.Protect(mixed,null,DataProtectionScope.CurrentUser);File.WriteAllBytes(oldFile,blob);
            var temp=new Store(Path.Combine(dir,"unused"));temp.Load();var imported=temp.MergeV1(oldFile);
            Check(imported.Count==1&&imported.All(x=>x.OS=="Linux")&&Encoding.UTF8.GetString(imported[0].Unlock())==demo,"v1 imports only Linux and preserves binding");
            Check(File.ReadAllBytes(oldFile).SequenceEqual(blob)&&s.MergeV1(oldFile)[0]==d,"old file and configured hosts left intact");File.Delete(oldFile);
            s.AppNames=Store.NormalizeApps("order-worker，custom_app,order-worker");s.Save();s.Load();
            Check(s.AppNames=="order-worker,custom_app","encrypted settings normalize names and persist");
            foreach(var badName in new[]{"/path/exe","'quoted'","*","--all","app;other","longname12345678",string.Join(',',Enumerable.Range(1,33))}){
                bool rejected=false;try{Store.NormalizeApps(badName);}catch(InvalidDataException){rejected=true;}
                Check(rejected,"invalid application name refused");
            }
            var custom=Collector.ParseLinux("qa","HOST\tqa\nAPP\torder-worker\t-\nAPP\tjava\t-\nEND\n",false,s.AppNames+",java");
            Check(custom.Rows.Single(r=>r.Service=="order-worker").Kind==Catalog.Business&&custom.Rows.Single(r=>r.Service=="java").Kind==Catalog.Unknown,"registered business process recognized, runtime remains unknown");
            var report=Sample();
            Check(report.Rows.Count==19&&report.Rows.Count(r=>r.Kind==Catalog.SystemKind)==17,"system fixture: 19 rows including 17 system services");
            Check(report.Rows.All(r=>r.Purpose.Any(c=>c>0x4e00)&&r.Version=="待确认"),"all 19 purposes localized, no invented versions");
            Check(report.Rows.Single(x=>x.Service=="vm-agent").Kind==Catalog.Unknown&&report.Rows.All(x=>x.Kind!=Catalog.Business),"no business inferred from route hostname");
            Export.Write(Path.Combine(dir,"example-route-01.xlsx"),report.Rows);
            var rabbit=RabbitSample("example-rabbit-01");
            Check(rabbit.Rows.Single(r=>r.Service=="postfix") is {Kind:Catalog.SystemKind,Version:"2.10.1-9.el7（安装包）"}&&
                rabbit.Rows.Single(r=>r.Service=="rabbitmq-server") is {Kind:Catalog.Middleware,Version:"3.8.7-1.el7（安装包）"}&&
                rabbit.Rows.Single(r=>r.Service=="java").Version.Contains("1.8.0.262"),"RabbitMQ fixture retains Postfix as system and preserves RabbitMQ and Java versions");
            Check(rabbit.Rows.Single(r=>r.Service=="apollo-portal") is {Kind:Catalog.Middleware,Version:"未取得应用版本",Ports:"TCP 8070",Purpose:"Apollo 配置中心的管理控制台"}&&
                rabbit.Rows.Single(r=>r.Service=="apollo-service") is {Kind:Catalog.Middleware,Version:"未取得应用版本",Ports:"TCP 8080, 8090"}&&
                Catalog.Identify("apollo-configservice").Kind==Catalog.Middleware&&
                Catalog.JavaApp("apollo-adminservice-2.1.0.jar") is {Kind:Catalog.Middleware,Version:"2.1.0"},
                "Apollo is configuration middleware with observed ports and version evidence");
            var apps=Collector.ParseLinux("sample","HOST\tlocal\nROW\tredis\t-\nAPP\tredis-server\t-\nAPP\tjava\t-\nAPP\tjava\t-\nAPP\texample-route\t-\nPKG\tredis-server\t7.2\nEND\n",false,"example-route");
            var redis=apps.Rows.Single(r=>r.Service=="redis");
            Check(apps.Rows.Count==3&&redis.Version=="7.2（安装包）"&&apps.Rows.Single(r=>r.Service=="java").Kind==Catalog.Unknown&&apps.Rows.Single(r=>r.Service=="example-route").Kind==Catalog.Business,"process dedup, package logic and business candidate");
            var partial=Collector.ParseLinux("sample","HOST\tlocal\nWARN\tsystemd\t-\nAPP\tpython3.10\t-\nEND\n",false);
            Check(partial.Warning.Contains("systemd")&&partial.Rows.Single().Source=="进程"&&partial.Rows[0].Purpose.Contains("Python"),"partial results with systemd unavailable");
            var ambiguous=Collector.ParseLinux("x","HOST\tx\nROW\tnginx\t-\nPKG\tnginx\t1\nPKG\tnginx-core\t2\nEND\n",false);
            Check(ambiguous.Rows[0].Version=="待确认","ambiguous package version");
            var runtime=Collector.ParseLinux("qa","HOST\tlocal\nROW\tnginx\t-\nAPP\tnginx\t-\nAPP\tjava\t-\nVER\tjava\t1.8.0_402\nVER\tjava\t17.0.10\nVER\tjava\t17.0.10\nVER\tnginx\t1.24.0\nPKG\tnginx\t1.20.0\nPORT\ttcp\t8443\nPORT\ttcp\t80\nPORT\ttcp\t80\nPORT\tudp\t443\nEND\n",false);
            Check(runtime.Rows.Count==2&&runtime.Rows[0].Version=="1.24.0（程序）"&&runtime.Warning=="","nginx executable version takes priority over installed package");
            Check(runtime.Rows[0].Ports=="TCP 80, 8443 / UDP 443"&&runtime.Rows[1].Ports=="","deduped sorted ports only on nginx");
            Check(runtime.Rows[1].Version=="1.8.0_402 / 17.0.10（运行时）","multiple runtime versions preserved with no duplicates");
            var openresty=Collector.ParseLinux("qa","HOST\tlocal\nAPP\tnginx\t-\nVER\tnginx\t1.25.3.2\nSOCKSRC\tss\t-\nSOCK\ttcp\t8443\t*\tnginx\nEND\n",false);
            Check(openresty.Rows.Single() is {Service:"nginx",Version:"1.25.3.2（程序）",Ports:"TCP 8443"},"four-part Nginx distribution version and port ownership");
            var unreadable=Collector.ParseLinux("qa","HOST\tlocal\nAPP\tnginx\t-\nWARN\tnginx-exe\t-\nDISK\tnginx\t1.25.3.2\nEND\n",false);
            Check(unreadable.Warning.Contains("无法读取部分 Nginx 进程的运行文件")&&unreadable.Rows.Single().Version=="1.25.3.2（磁盘候选，非运行证据）","unreadable running executable and distinct disk evidence");
            Check(runtime.Rows[0].CopyLine=="nginx版本：1.24.0 端口：80, 443, 8443"&&runtime.Rows[1].CopyLine=="java版本：1.8.0_402, 17.0.10 端口：无","copy retains versions and sorts numeric ports across protocols");
            Check(redis.CopyLine=="redis版本：7.2 端口：无","copy omits package qualifier");
            Check(new ServiceRow("host","service","purpose"," ",Ports:"TCP 80\r\n / UDP 53").CopyLine=="service版本：无 端口：53, 80","copy produces one line even with multiline fields");
            var packageVersion=new ServiceRow("host","java","","1.8.0.262.b10-0.el7_8, 17.0.10-2.el9, 17.0.10-3.el9（运行文件所属包）",
                Ports:"见各应用或本机端口（部分结果）");
            Check(packageVersion.CopyLine=="java版本：1.8.0.262.b10, 17.0.10 端口：无（部分结果）","copy trims package releases, merges duplicate versions and preserves partial data warning");
            Check((packageVersion with {Version="2.1.0-rc.1（JAR 文件名）"}).CopyLine.StartsWith("java版本：2.1.0-rc.1 端口：")&&
                (packageVersion with {Version="2.1.0-1.el7（程序）"}).CopyLine.StartsWith("java版本：2.1.0-1.el7 端口："),
                "copy preserves non-package version suffixes");
            Check((packageVersion with {Version="3.8.7-1.el7（安装包）（原人工：3.8.6，待复核）（上次结果 07-01 10:00:00）"}).CopyLine
                .StartsWith("java版本：3.8.7（原人工：3.8.6，待复核）（上次结果 07-01 10:00:00） 端口："),
                "copy preserves review and age annotations alongside a simplified package version");
            var sampleTable=ServiceTable.Create([
                new("qa-1",".NET Framework 4.8","","4.8.03761"),
                new("qa-1","JDK","","1.8.0_491 / 8.0.4910.10（运行时）",Ports:"TCP 5701, 9180, 9181, 9182, 9185 / UDP 9181")]);
            const string sampleDetails=".NET Framework 4.8版本：4.8.03761 端口：无<br>JDK版本：1.8.0_491, 8.0.4910.10 端口：5701, 9180, 9181, 9182, 9185";
            Check(sampleTable.Markdown=="| .NET Framework 4.8<br>JDK | "+sampleDetails+" |"+Environment.NewLine+"| --- | --- |","matches the requested two cell example");
            var data=sampleTable.ToClipboardData();
            Check(data.TryGetData<string>(DataFormats.UnicodeText,out var clipboardText)&&clipboardText==sampleTable.Markdown&&
                data.TryGetData<string>(DataFormats.Html,out var clipboardHtml)&&clipboardHtml==sampleTable.Html,"clipboard carries HTML and Unicode Markdown");
            var htmlBytes=Encoding.UTF8.GetBytes(sampleTable.Html);
            int Offset(string key)=>int.Parse(sampleTable.Html.Split(key+":")[1][..10]);
            string Extract(string key)=>Encoding.UTF8.GetString(htmlBytes,Offset("Start"+key),Offset("End"+key)-Offset("Start"+key));
            var cells=XElement.Parse(Extract("Fragment")).Elements("tr").Single().Elements("td").ToArray();
            Check(Extract("HTML").StartsWith("<html>")&&Offset("EndHTML")==htmlBytes.Length&&cells.Length==2&&cells.All(x=>x.Elements("br").Single().Attribute("style")!.Value=="mso-data-placement:same-cell"),"UTF8 offsets and exactly two multiline HTML cells per host");
            Check(cells[1].Value==sampleDetails.Replace("<br>",""),"HTML contains the requested Chinese version and port labels");
            var specialTable=ServiceTable.Create([new("alpha","x|y<&","","1\tfoo"),new("beta","z","","2"),new("alpha","w","","3")]);
            Check(specialTable.HostCount==2&&specialTable.Markdown.StartsWith("| x\\|y&lt;&amp;<br>w |")&&specialTable.Html.Contains("x|y&lt;&amp;")&&!specialTable.Html.Contains("alpha")&&!specialTable.Markdown.Contains('\t'),"escape table markup and group interleaved host rows");
            var instances=Collector.ParseLinux("qa","HOST\tlocal\nROW\tnginx@blue\t-\nROW\tnginx@green\t-\nAPP\tnginx\t-\nVER\tnginx\t1.26.0\nPORT\ttcp\t9090\nEND\n",false);
            Check(instances.Rows.Count==3&&instances.Rows.Take(2).All(x=>x.Ports==""&&x.Version=="待确认")&&instances.Rows[2].Ports=="TCP 9090","host aggregate kept separate from named instances");
            var blind=Collector.ParseLinux("qa","HOST\tlocal\nAPP\tjava\t-\nAPP\tnginx\t-\nWARN\tjava-meta\t-\nEND\n",false);
            Check(blind.Rows.All(r=>r.Version=="待确认")&&blind.Rows[1].Ports=="未取得监听数据"&&blind.Warning.Contains("监听端口")&&blind.Warning.Contains("Java"),"permissions limited: no default port or invented versions");
            var fallback=Collector.ParseLinux("qa","HOST\tlocal\nAPP\tnginx\t-\nPKG\tnginx-full\t1.20.2-7\nEND\n",false);
            Check(fallback.Rows[0].Version=="1.20.2-7（安装包）","alternative nginx package fallback");
            var combined=Collector.ParseLinux("qa","HOST\tlocal\nROW\tvm-agent\t-\nROW\tsshd\t-\nAPP\tnginx\t-\nAPP\tjava\t-\nOWN\tvm-agent\topen-vm-tools\t12.4.0-2.el7\nOWN\tnginx\tnginx-custom\t1.24.0-2\nDISK\tnginx\t1.26.0\nUNIT\tjava\texample-route\nVER\tjava\t1.8.0_181\nSOCKSRC\tss\t-\nSOCK\ttcp\t443\t*\tnginx\nSOCK\ttcp\t443\t::\tnginx\nSOCK\ttcp\t443\t*\tnginx\nSOCK\ttcp\t22\t127.0.0.1\tsshd\nSOCK\ttcp\t9000\t*\t-\nSOCK\tudp\t53\tfe80::1%eth0\t-\nEND\n",false);
            Check(combined.Listeners?.Count==5&&combined.ListenerSource=="ss"&&combined.Warning.Contains("所属进程不可见"),"binds deduplicate without losing addresses or unknown owners");
            var bindings=combined.Listeners!;
            Check(bindings.Single(x=>x.Port==22).Scope=="回环地址"&&bindings.Single(x=>x.Port==53).Scope=="指定地址或接口","address scope distinguishes loopback and interface");
            Check(combined.Rows.Single(x=>x.Service=="nginx") is {Version:"1.24.0-2（运行文件所属包）",Ports:"TCP 443"}&&combined.Rows.Single(x=>x.Service=="sshd").Ports=="TCP 22","running executable package and service listener match");
            Check(combined.Rows.Single(x=>x.Service=="vm-agent") is {Kind:Catalog.Ops,Version:"12.4.0-2.el7（运行文件所属包）"}&&combined.Rows.Single(x=>x.Service=="java").Purpose.Contains("example-route"),"agent product from exact package and Java application unit from cgroup");
            var disk=Collector.ParseLinux("x","HOST\tlocal\nAPP\tnginx\t-\nROW\tvm-agent\t-\nOWN\tvm-agent-unit\tqemu-guest-agent\t8.1\nDISK\tnginx\t1.26.0\nWARN\tnginx-meta\t-\nSOCKSRC\tss\t-\nSOCK\ttcp\t443\t*\t-\nEND\n",false);
            var detailed=Collector.ParseLinux("example-route-01","HOST\tqa\nROW\tpostgresql-10\t-\nROW\tpostgresql@14-main\t-\nAPP\tpostgres\t-\nAPP\tjava\t-\nAPP\tfilebeat\t-\nAPP\tedr-agent\t-\nJAPP\tnacos-standalone\t-\nJAPP\tsample-notifier-0.1.0.jar\t-\nJAPP\tsample-console-0.2.3.jar\t-\nJAPP\tsample-resources-2.0.0.jar\t-\nPKG\tfilebeat\t7.17.9\nPKG\tpostgresql10-server\t10.23-1\nPKG\tpostgresql-14\t14.13-1\nOWN\tpostgresql-10\tpostgresql10-server\t10.22-1\nDISK\tjava\t1.8.0_181\nWARN\tjava-release\t-\nSOCKSRC\tss\t-\nSOCK\ttcp\t8088\t*\tjava\nSOCK\ttcp\t8848\t*\tjava\nSOCK\ttcp\t5432\t*\tpostgres\nJPORT\tsample-notifier-0.1.0.jar\ttcp\t8088\nJPORT\tnacos-standalone\ttcp\t8848\nPGPORT\tpostgresql-10\ttcp\t5432\nEND\n",false);
            ServiceRow Detail(string name)=>detailed.Rows.Single(r=>r.Service==name);
            Check(Detail("postgresql-10") is {Kind:Catalog.Middleware,Version:"10.22-1（运行文件所属包）",Ports:"TCP 5432"}&&
                Detail("postgresql@14-main") is {Version:"14.13-1（安装包）",Ports:"未匹配该实例端口"}&&detailed.Rows.All(r=>r.Service!="postgres"),"PostgreSQL tracks instances and maps server packages, not client packages or other ports");
            Check(Detail("Nacos") is {Kind:Catalog.Middleware,Version:"未取得应用版本",Ports:"TCP 8848"}&&Detail("Nacos").Purpose.Contains("单机"),"Nacos standalone has its own port without a guessed version");
            var nacos=Collector.ParseLinux("x","HOST\tqa\nJAPP\tnacos-server-2.4.3.jar\tstandalone\nSOCKSRC\tss\t-\nJPORT\tnacos-server-2.4.3.jar\ttcp\t8848\nEND\n",false).Rows.Single();
            Check(nacos is {Service:"Nacos",Kind:Catalog.Middleware,Version:"2.4.3（JAR 文件名）",Ports:"TCP 8848"}&&nacos.Purpose.Contains("单机"),"Nacos standalone keeps an explicit JAR version and port");
            var kafka=Collector.ParseLinux("example-broker-01",
                "HOST\texample-broker\nAPP\tjava\t-\nVER\tjava\t1.8.0_231\nJAPP\tkafka.Kafka@2.8.2\t-\nJAPP\tkafka.Kafka\t-\n"+
                "SOCKSRC\tss\t-\nSOCK\ttcp\t9092\t192.0.2.235\tjava\nSOCK\ttcp\t9192\t192.0.2.235\tjava\n"+
                "SOCK\ttcp\t9200\t*\tjava\nJPORT\tkafka.Kafka@2.8.2\ttcp\t9092\nJPORT\tkafka.Kafka\ttcp\t9192\nEND\n",false);
            var brokers=kafka.Rows.Where(r=>r.Service=="kafka").ToArray();
            Check(brokers.Length==2&&brokers.Single(r=>r.Instance=="2.8.2") is {Kind:Catalog.Middleware,Version:"2.8.2（类路径 JAR 文件名）",Ports:"TCP 9092"}&&
                brokers.Single(r=>r.Instance=="") is {Kind:Catalog.Middleware,Version:"未取得应用版本",Ports:"TCP 9192"}&&
                kafka.Rows.Single(r=>r.Service=="java") is {Version:"1.8.0_231（运行时）",Ports:"见各应用或本机端口"}&&
                kafka.Listeners!.Any(l=>l.Port==9200&&l.Owner=="java"),"Kafka middleware separates confirmed broker ports and preserves unrelated Java listeners");
            Check(brokers.Single(r=>r.Instance=="2.8.2").CopyLine=="kafka版本：2.8.2 端口：9092"&&
                brokers.Single(r=>r.Instance=="").CopyLine=="kafka版本：无 端口：9192","Kafka clipboard keeps concise version and port fields");
            var kafkaBlind=Collector.ParseLinux("x","HOST\tx\nJAPP\tkafka.Kafka\t-\nSOCKSRC\tss\t-\nSOCK\ttcp\t9092\t*\t-\nEND\n",false);
            Check(kafkaBlind.Rows.Single() is {Service:"kafka",Version:"未取得应用版本",Ports:"未匹配该进程端口"}&&kafkaBlind.Listeners!.Count==1,
                "Kafka defaults do not establish owned ports or a running broker version");
            Check(Detail("sample-notifier") is {Kind:Catalog.Business,Version:"0.1.0（JAR 文件名）",Ports:"TCP 8088"}&&
                Detail("sample-console").Kind==Catalog.Business&&Detail("sample-resources").Purpose.Contains("具体用途未核实"),"Java JAR applications separated and classified");
            Check(Detail("java") is {Version:"1.8.0_181（目录名线索）",Ports:"见各应用或本机端口"}&&detailed.Warning.Contains("release 文件"),"Java fallback and diagnostic preserve evidence");
            Check(Detail("filebeat") is {Kind:Catalog.Ops,Version:"7.17.9（安装包）"}&&Detail("edr-agent").Purpose.Contains("终端检测"),"Filebeat and EDR reported as operations services");
            var native=Collector.ParseLinux("native","HOST\tlocal\nROW\tredis\t-\nROW\trabbitmq-server\t-\nAPP\tbeam.smp\t-\nOWN\tredis-server\tredis\t6.2.7-1.el7\nOWN\trabbitmq-server\trabbitmq-server\t3.12.4-1\nAPP\tnode\t-\nVER\tnode\t20.11.1\nSOCKSRC\tss\t-\nSOCK\ttcp\t6379\t0.0.0.0\tredis-server\nSOCK\ttcp\t5672\t*\tbeam.smp\nSOCK\ttcp\t3000\t*\tnode\nEND\n",false);
            Check(native.Rows.Single(r=>r.Service=="redis") is {Version:"6.2.7-1.el7（运行文件所属包）",Ports:"TCP 6379"}&&
                native.Rows.Single(r=>r.Service=="rabbitmq-server") is {Version:"3.12.4-1（运行文件所属包）",Ports:"TCP 5672"}&&
                native.Rows.Single(r=>r.Service=="node") is {Kind:Catalog.Middleware,Version:"20.11.1（运行路径线索）",Ports:"TCP 3000"}&&
                native.Rows.Single(r=>r.Service=="redis").CopyLine=="redis版本：6.2.7 端口：6379",
                "running executable package versions, RabbitMQ beam.smp ownership, Node runtime path clue and middleware category");
            var dirClue=Collector.ParseLinux("nat-dir","HOST\tlocal\nROW\tredis\t-\nVER\tredis-server\t6.2.14\nSOCKSRC\tss\t-\nSOCK\ttcp\t6379\t*\tredis-server\nWARN\tnative-pkg\t-\nEND\n",false);
            Check(dirClue.Rows.Single(r=>r.Service=="redis") is {Version:"6.2.14（运行路径线索）"}&&dirClue.Rows.Single(r=>r.Service=="redis").CopyLine=="redis版本：6.2.14 端口：6379"&&dirClue.Warning.Contains("源码安装"),
                "source-installed native binary without rpm owner uses running directory version clue and emits diagnostic warning");
            var ownWins=Collector.ParseLinux("nat-own","HOST\tlocal\nROW\tredis\t-\nOWN\tredis-server\trh-redis5-redis\t5.0.14-1.el7\nVER\tredis-server\t6.2.14\nEND\n",false);
            Check(ownWins.Rows.Single(r=>r.Service=="redis") is {Version:"5.0.14-1.el7（运行文件所属包）"}&&ownWins.Rows.Single(r=>r.Service=="redis").CopyLine=="redis版本：5.0.14 端口：无",
                "running package version wins over directory clue and SCL package name is accepted");
            var kib=Collector.ParseLinux("kib","HOST\tlocal\nAPP\tkibana\t-\nVER\tkibana\t6.8.10\nSOCKSRC\tss\t-\nSOCK\ttcp\t5601\t192.0.2.234\tnode\nEND\n",false);
            Check(kib.Rows.Count==1&&kib.Rows[0] is {Service:"kibana",Kind:Catalog.Middleware,Version:"6.8.10（运行路径线索）",Ports:"TCP 5601"}&&
                kib.Rows[0].Purpose.Contains("Kibana")&&kib.Rows[0].CopyLine=="kibana版本：6.8.10 端口：5601",
                "Kibana bundled node runtime maps to Kibana service with directory version clue and exact port without masquerading as Node version");
            var modern=Collector.ParseLinux("mw","HOST\tlocal\nAPP\tjava\t-\nJAPP\tzookeeper.ZK@3.8.1\t-\nJAPP\tapollo-portal.jar\t-\nJAPP\tconflict.jar\t-\nJMVER\tapollo-portal.jar\t1.9.2\nJMVER\tconflict.jar\t1.0.0\nJMVER\tconflict.jar\t2.0.0\nJAPP\tcustom-app-2.3.4.jar\t-\nJLIB\tcustom-app-2.3.4.jar\ttomcat-embed-core\t9.0.83\nJLIB\tcustom-app-2.3.4.jar\tlog4j\t1.2.17\nJLIB\tcustom-app-2.3.4.jar\tlog4j-core\t2.17.2\nSOCKSRC\tss\t-\nSOCK\ttcp\t2181\t*\tjava\nSOCK\ttcp\t8070\t0.0.0.0\tjava\nJPORT\tzookeeper.ZK@3.8.1\ttcp\t2181\nJPORT\tapollo-portal.jar\ttcp\t8070\nEND\n",false);
            var zk=modern.Rows.Single(r=>r.Service=="zookeeper");
            var ap=modern.Rows.Single(r=>r.Service=="apollo-portal");
            var customRow=modern.Rows.Single(r=>r.Service=="custom-app");
            Check(zk is {Kind:Catalog.Middleware,Version:"3.8.1（类路径 JAR 文件名）",Ports:"TCP 2181"}&&zk.CopyLine=="zookeeper版本：3.8.1 端口：2181",
                "ZooKeeper main class identifier maps version and exact PID ports to middleware");
            Check(ap is {Version:"1.9.2（JAR 清单）",Ports:"TCP 8070"}&&ap.CopyLine=="apollo-portal版本：1.9.2 端口：8070"&&
                modern.Rows.Single(r=>r.Service=="conflict").Version=="未取得应用版本"&&
                Catalog.Identify("zookeeper").Kind==Catalog.Middleware,
                "unversioned JAR uses MANIFEST Implementation-Version with evidence tag, conflicting manifests are not guessed");
            Check(customRow.Components=="tomcat-embed-core 9.0.83; log4j-core 2.17.2; log4j 1.2.17"&&customRow.Version=="2.3.4（JAR 文件名）"&&
                !customRow.CopyLine.Contains("tomcat")&&!customRow.Purpose.Contains("tomcat"),
                "embedded Tomcat and log4j versions grouped cleanly without polluting version or purpose fields");
            string ledgerCsvPath=Path.Combine(dir,"Ledger.csv");
            Export.WriteLedger(ledgerCsvPath,[ap]);
            var ledgerLines=File.ReadAllLines(ledgerCsvPath);
            Check(ledgerLines.Length==2&&ledgerLines[0]=="\"运行服务\",\"服务用途概述\",\"服务版本\""&&
                ledgerLines[1]=="\"apollo-portal\",\"Apollo 配置中心的管理控制台\",\"apollo-portal版本：1.9.2 端口：8070\"",
                "ledger CSV has exact three ledger columns, clean purpose and version-port summary");
            var ledgerXlsx=Path.Combine(dir,"Ledger.xlsx");
            Export.WriteLedger(ledgerXlsx,[ap]);
            using(var z=ZipFile.OpenRead(ledgerXlsx))using(var stream=z.GetEntry("xl/worksheets/sheet1.xml")!.Open()){
                var xml=XDocument.Load(stream);
                Check(xml.Descendants().Count(x=>x.Name.LocalName=="c")==6&&xml.Root!.Value.Contains("apollo-portal版本：1.9.2 端口：8070")&&!xml.Root.Value.Contains("监听端口"),"ledger XLSX has three columns and no port text in purpose");
            }
            Export.Write(Path.Combine(dir,"WithComponents.csv"),[customRow]);
            Check(File.ReadAllText(Path.Combine(dir,"WithComponents.csv")).Contains("tomcat-embed-core 9.0.83"),"detailed CSV includes embedded component versions");
            Check(disk.Rows.Single(x=>x.Service=="nginx") is {Version:"1.26.0（磁盘候选，非运行证据）",Ports:"未见 Nginx 归属"}&&disk.Rows.Single(x=>x.Service=="vm-agent") is {Kind:Catalog.Unknown,Version:"8.1（服务文件所属包）"},"disk candidates and service wrappers cannot prove runtime versions or products");
            Check(disk.Rows.Single(x=>x.Service=="nginx").CopyLine=="nginx版本：1.26.0（磁盘候选，非运行证据） 端口：未见 Nginx 归属","copy preserves disk and missing ownership evidence");
            var empty=Collector.ParseLinux("x","HOST\tlocal\nROW\tsshd\t-\nSOCKSRC\tss\t-\nEND\n",false);
            var unable=Collector.ParseLinux("x","HOST\tlocal\nROW\tsshd\t-\nWARN\tsockets\t-\nEND\n",false);
            Check(empty.Listeners?.Count==0&&empty.ListenerSource=="ss"&&empty.Warning==""&&unable.ListenerSource==""&&unable.Warning.Contains("不能判断"),"zero observed sockets differs from failed socket collection");
            var clipped=Collector.ParseLinux("x","HOST\tlocal\nROW\tsshd\t-\nSOCKSRC\tss\t-\nSOCK\ttcp\t22\t*\tsshd\nWARN\tsockets-limit\t-\nEND\n",false);
            Check(clipped.ListenerSource=="ss（部分结果）"&&clipped.Warning.Contains("结果不完整"),"socket truncation remains visible");
            Check(unable.Rows.Single().CopyLine.EndsWith("采集失败")&&unable.Rows.Single().ExportPurpose.Contains("采集失败")&&empty.Rows.Single().CopyLine.EndsWith("无")&&clipped.Rows.Single().CopyLine.Contains("部分结果"),"port evidence survives copy and export");
            var splitApps=Collector.ParseLinux("qa","HOST\tqa\nJAPP\tdemo-1.0.jar\t-\nJAPP\tdemo-2.0.jar\t-\nSOCKSRC\tss\t-\nJPORT\tdemo-1.0.jar\ttcp\t8080\nJPORT\tdemo-2.0.jar\ttcp\t8081\nWARN\tjava-limit\t-\nEND\n",false);
            Check(splitApps.Rows.Count==2&&splitApps.Rows.Single(r=>r.Instance=="1.0").Ports=="TCP 8080"&&splitApps.Rows.Single(r=>r.Instance=="2.0").Ports=="TCP 8081"&&splitApps.Warning.Contains("96"),"Java version-port pairs and truncation warning");
            var reviewedHost=new Device();var original=splitApps.Rows[0];
            reviewedHost.Reviews[original.BaseKey]=new(Catalog.Business,"旧校对","0.9");
            Check(original.Display(reviewedHost).Version.Contains("待复核"),"legacy manual value cannot mask automatic version");
            reviewedHost.Reviews.Clear();reviewedHost.Reviews[original.Key]=new(Catalog.Business,"本版本","1.0a",original.Version);
            Check(original.Display(reviewedHost).Version=="1.0a（人工）"&&splitApps.Rows[1].Display(reviewedHost).Version.StartsWith("2.0"),"manual versions isolated per Java version");
            foreach(var recordLine in new[]{"PORT\ttcp\t0","PORT\tudp\t65536","PORT\tother\t80","VER\tjava\t=1+1","VER\tnginx\t1.2.3x","SOCK\ttcp\t22\t*\tsshd","SOCKSRC\tother\t-","SOCKSRC\tss\t-\nSOCK\ttcp\t22\t*\towner with spaces","OWN\tvm-agent\t/path\t1","UNIT\tjava\tbad/unit","JAPP\t/path/app.jar\t-","JAPP\tkafka.Kafka@/private/2.8.2\t-","JAPP\tkafka.Kafka\tstandalone","SOCKSRC\tss\t-\nJPORT\tmissing.jar\ttcp\t1234","OWN\tpostgresql-10\tpostgresql10\t10.23","JMVER\tdemo.jar\tbad ver","JLIB\tdemo.jar\tlog4j-api\t2.17.2","OWN\tredis-server\tunknown-pkg\t1.0","VER\tnode\tbadver","VER\trabbitmq-server\t3.12.4","VER\tredis-server\tbadver","OWN\tredis-server\trh-redis-bad\t5.0","VER\tkibana\tbad","OWN\tkibana\totherpkg\t1.0"}){
                bool refused=false;try{Collector.ParseLinux("x","HOST\tlocal\n"+recordLine+"\nEND\n",false);}catch(InvalidDataException){refused=true;}
                Check(refused,"invalid version/port rejected");
            }
            bool invalidNginxVersion=false;
            try{Collector.ParseLinux("qa","HOST\tlocal\nVER\tnginx\t1.2.3.4.5\nEND\n",false);}catch(InvalidDataException){invalidNginxVersion=true;}
            Check(invalidNginxVersion,"malformed Nginx version rejected");
            Export.Write(csv,runtime.Rows);
            Check(File.ReadAllText(csv).Contains("监听端口 TCP 80, 8443 / UDP 443"),"CSV retains ports");
            var runtimeXlsx=Path.Combine(dir,"RuntimeSample.xlsx");Export.Write(runtimeXlsx,runtime.Rows);
            using(var z=ZipFile.OpenRead(runtimeXlsx))using(var stream=z.GetEntry("xl/worksheets/sheet1.xml")!.Open()){
                var xml=XDocument.Load(stream);Check(xml.Descendants().Count(x=>x.Name.LocalName=="c")==15&&xml.Root!.Value.Contains("监听端口 TCP 80, 8443 / UDP 443")&&xml.Root.Value.Contains("内嵌组件"),"Excel retains ports and component column in five columns");
            }
            var portXlsx=Path.Combine(dir,"PortSample.xlsx");
            Export.WritePorts(portXlsx,[["qa","TCP","443","::","通配绑定","归属不可见","ss"]]);
            using(var z=ZipFile.OpenRead(portXlsx))using(var stream=z.GetEntry("xl/worksheets/sheet1.xml")!.Open()){
                var xml=XDocument.Load(stream);Check(xml.Descendants().Count(x=>x.Name.LocalName=="c")==14&&xml.Root!.Value.Contains("归属不可见"),"port Excel export keeps seven dedicated columns and unidentified owners");
            }
            bool broken=false;try{Collector.ParseLinux("x","HOST\tlocal\n",false);}catch(InvalidDataException){broken=true;}
            Check(broken,"truncated response rejected");
            var example=report.Rows.Append(new ServiceRow("@foo","=1+2","quoted, text","版本")).ToList();
            string excel=Path.Combine(dir,"services.xlsx");Export.Write(excel,example);Export.Write(csv,example);
            using(var archive=ZipFile.OpenRead(excel))foreach(var part in archive.Entries){using var src=part.Open();var xml=XDocument.Load(src);if(part.Name=="sheet1.xml")Check(xml.Descendants().Count(x=>x.Name.LocalName=="c")==5*(example.Count+1)&&!xml.Descendants().Any(x=>x.Name.LocalName=="f"),"XLSX 5 columns, strings only");}
            Check(File.ReadAllText(csv).Contains("'=1+2")&&!File.ReadAllText(csv).Contains(demo),"CSV escaping");
            using var form=new MainForm(s,true){
                ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-9000,-9000)
            };
            Exception? previewError=null;
            form.Shown+=async (_,_)=>{
                try{await form.MakePreview(dir,Check);}
                catch(Exception e){previewError=e;}
                finally{form.Close();}
            };
            Application.Run(form);
            if(previewError!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(previewError);
            using(var ico=UI.AppIcon())using(var fs=File.Create(Path.Combine(dir,"app.ico")))ico.Save(fs);
            File.Delete(path);return 0;
        }catch(Exception e){File.AppendAllText(record,e.ToString());return 1;}
    }
}
internal sealed partial class MainForm
{
    int calls;
    bool stall;
    bool simulateFailure;
    string copiedText="";
    bool clipboardBusy;
    internal MainForm(Store source,bool simulated):this(source){
        confirmRun=_=>true;
        writeClipboard=text=>{
            if(clipboardBusy)throw new System.Runtime.InteropServices.ExternalException();
            copiedText=text.Markdown;
        };
        read=async(h,test,full,seconds,token,apps)=>{
            Interlocked.Increment(ref calls);
            await Task.Delay(stall?10000:5,token);
            if(simulateFailure)throw new TimeoutException();
            return new Report("qa",[new(h.Name,"test","demo","待确认",Catalog.Business)]);
        };
    }
    internal async Task MakePreview(string dir,Action<bool,string> check){
        check(grid.Rows.Count==25&&selected==store.Hosts[0],"startup selection");
        check(copyServices.Visible&&!copyServices.Enabled,"copy disabled before results");
        pass.Text="temporary";check(undo.Visible&&!grid.Enabled,"edits locked to current host");undo.PerformClick();check(pass.Text==""&&grid.Enabled&&!dirty,"discard edits restores selection");
        search.Text="example-test";check(grid.Rows.Count==10,"host search filter");search.Clear();Toggle(grid.Rows[10]);Toggle(grid.Rows[1]);check(picked.Count==2,"multi select");
        grid.CurrentCell=grid.Rows[10].Cells[1];check(selected==store.Hosts[10]&&user.Text=="reader","selection and editor");
        pass.Text="temporary-test";check(SaveDevice()&&selected!.Ready&&picked.Contains(selected),"save and preserve selection");
        search.Text="192.0.2.9";address.Text="192.0.2.19";pass.Text="mock-new";
        check(SaveDevice()&&selected==store.Hosts[10]&&search.Text==""&&selected!.Address=="192.0.2.19","IP edit while filtered retains correct target");
        var a=store.Hosts[0];var b=store.Hosts[1];var c=store.Hosts[10];
        await Batch([a,b,c],false);
        check(calls==1&&a.Rows.Count==1&&b.Status=="缺少配置"&&c.Status=="待核验","batch skips incomplete and unverified hosts");
        b.Update("192.0.2.10",22,"reader","mock",a.Pin);stall=true;
        var task=Batch([a,b],false);SpinWait.SpinUntil(()=>Volatile.Read(ref calls)>1,500);Cancel();await task;
        check(calls==2&&a.Status=="已停止"&&b.Status=="未执行"&&job==null&&grid.Enabled,"cancel prevents queue and restores UI");
        stall=false;store.Parallelism=2;await Batch([a,b],false);
        check(calls==4&&a.Status=="成功"&&b.Status=="成功"&&VisibleResults().Count==2,$"parallel batch collects both results (calls {calls}, status {a.Status}/{b.Status}, rows {VisibleResults().Count})");
        check(!log.Text.Contains("mock-new")&&!log.Text.Contains(c.Secret),"mock log excludes credentials");
        await Batch([a],false);
        check(!a.Previous&&b.Previous&&b.Rows.Single().Display(b).CopyLine.Contains("上次结果"),"incremental batch preserves unselected rows with timestamp");
        simulateFailure=true;await Batch([a],false);simulateFailure=false;
        check(a.Status=="失败"&&a.Previous&&a.Rows.Count==1&&VisibleResults().Count==2,"failed refresh retains last result");
        foreach(var h in store.Hosts)h.ClearResult();
        picked.Clear();
        var rabbit=store.Hosts.Single(h=>h.Name=="example-rabbit-01");
        rabbit.Rows=Tests.RabbitSample(rabbit.Name).Rows;
        Reload();RenderResults();copyServices.PerformClick();
        check(VisibleResults().Select(r=>r.Service).ToHashSet().SetEquals(["rabbitmq-server","java","apollo-portal","apollo-service"])&&
            copiedText.Contains("apollo-portal")&&!copiedText.Contains("postfix"),"RabbitMQ view and copy hide Postfix and retain middleware");
        const string rabbitDetails="rabbitmq-server版本：3.8.7 端口：无<br>java版本：1.8.0.262.b10 端口：无<br>"+
            "apollo-portal版本：无 端口：8070<br>apollo-service版本：无 端口：8080, 8090";
        check(copiedText=="| rabbitmq-server<br>java<br>apollo-portal<br>apollo-service | "+rabbitDetails+" |"+Environment.NewLine+"| --- | --- |",
            "copy button matches all four requested RabbitMQ service lines");
        var rabbitExport=Path.Combine(dir,"RabbitSample.csv");
        Export.Write(rabbitExport,VisibleResults());
        var rabbitCsv=File.ReadAllText(rabbitExport);
        check(rabbitCsv.Contains("rabbitmq-server")&&rabbitCsv.Contains("apollo-service")&&!rabbitCsv.Contains("postfix"),"RabbitMQ service export omits filtered Postfix");
        check(rabbitCsv.Contains("3.8.7-1.el7（安装包）")&&rabbitCsv.Contains("1.8.0.262.b10-0.el7_8（运行文件所属包）")&&
            rabbitCsv.Contains("未取得应用版本")&&rabbitCsv.Contains("见各应用或本机端口"),
            "full version and port evidence stays in the CSV export");
        filter.Text="postfix";check(VisibleResults().Count==0,"search respects default system service filter");
        SetCategories(Catalog.SystemKind);check(VisibleResults().Single().Service=="postfix","Postfix is available in the system services view");
        SaveReview(rabbit,rabbit.Rows.Single(r=>r.Service=="postfix"),new(Catalog.Middleware,"业务邮件中继",""));
        SetCategories(Catalog.Business,Catalog.Middleware);
        check(VisibleResults().Single(r=>r.Service=="postfix").Purpose=="业务邮件中继","an intentional local Postfix classification is preserved");
        SaveReview(rabbit,rabbit.Rows.Single(r=>r.Service=="postfix"),null);
        filter.Clear();rabbit.ClearResult();
        var host=store.Hosts[15];host.Rows=Tests.Sample(host.Name).Rows;
        Reload();RenderResults();
        check(VisibleResults().Count==0,"default excludes ops, unknown and system");
        host.Rows.Add(new(host.Name,"demo-api","测试","1.0",Catalog.Business));RenderResults();copyServices.PerformClick();
        check(copiedText.Contains("demo-api")&&!copiedText.Contains("postfix")&&!copiedText.Contains("snmpd")&&!copiedText.Contains("vm-agent"),"copy defaults to business and middleware only");
        categoryMenu.Items[1].PerformClick();copyServices.PerformClick();
        check(VisibleResults().Single().Service=="demo-api"&&!copiedText.Contains("postfix"),"unchecking middleware updates clipboard");
        categoryMenu.Items[0].PerformClick();check(results.RowCount==0&&!copyServices.Enabled,"empty selection disables copy");
        host.Rows.RemoveAt(host.Rows.Count-1);
        SetCategories(Catalog.Kinds);check(VisibleResults().Count==19,"all rows available without reconnect");
        SetCategories(Catalog.SystemKind);check(VisibleResults().Count==17,"system only category");
        SetCategories(Catalog.Business,Catalog.Middleware,Catalog.Ops,Catalog.Unknown);var agent=host.Rows.Single(x=>x.Service=="vm-agent");
        SaveReview(host,agent,new(Catalog.Ops,"测试代理","1.2"));
        check(VisibleResults().Any(x=>x.Kind==Catalog.Ops&&x.Version=="1.2（人工）"),"local review applied");
        check((agent with {Version="2.0"}).Display(host).Version.StartsWith("2.0（原人工：1.2，待复核"),"upgrade surfaces new version for review");
        filter.Text="vm-agent";copyServices.PerformClick();
        check(copiedText.StartsWith("| vm-agent | vm-agent版本：1.2（人工） 端口：无 |"),"copy uses reviewed version and keeps manual qualifier");
        filter.Clear();
        var edited=host.Copy();edited.Update("192.0.2.200",22,"reader","","");check(edited.Reviews.Count==0&&host.Reviews.Count==1,"changed endpoint drops reviews");
        SaveReview(host,agent,null);check(VisibleResults().Any(x=>x.Kind==Catalog.Unknown&&x.Version=="待确认"),"reset restores automatic classification");
        host.Rows.AddRange(Collector.ParseLinux(host.Name,"HOST\tqa\nAPP\tjava\t-\nAPP\tnginx\t-\nVER\tjava\t1.8.0_402\nVER\tnginx\t1.24.0\nPORT\ttcp\t8080\nPORT\ttcp\t8443\nEND\n",false).Rows);
        store.Hosts[16].Rows=Collector.ParseLinux(store.Hosts[16].Name,"HOST\tqa\nAPP\texample-worker\t-\nEND\n",false,"example-worker").Rows;
        foreach(var h in store.Hosts.Skip(15).Take(2)){
            h.Address="192.0.2."+(store.Hosts.IndexOf(h)+1);h.User="svc_reader";h.Pin="SHA256:"+new string('A',43);h.Secret="simulated";picked.Add(h);h.Status="成功";
        }
        Text+="    ·    模拟数据";stage="完成 2/2    成功 2    失败 0    待核查 0    跳过 0";
        selected=host;group="测试";Reload();RenderResults();filter.Text="nginx";check(VisibleResults().Count==1,"service search");filter.Clear();
        filter.Text="8443";check(results.RowCount==1&&Equals(results.Rows[0].Cells[5].Value,"TCP 8080, 8443"),"port column and search");
        copyServices.PerformClick();
        check(copiedText=="| nginx | nginx版本：1.24.0 端口：8080, 8443 |"+Environment.NewLine+"| --- | --- |"&&summary.Text=="已复制 1 台服务器的 1 条服务（两列）","copy uses current filter and reports row count");
        clipboardBusy=true;copyServices.PerformClick();clipboardBusy=false;
        check(summary.Text=="剪贴板暂不可用，请重试复制"&&copiedText=="| nginx | nginx版本：1.24.0 端口：8080, 8443 |"+Environment.NewLine+"| --- | --- |","clipboard failure reports retry");
        filter.Text="no-service-should-match";check(!copyServices.Enabled,"copy disabled when search has no matches");filter.Clear();
        filter.Text=host.Name;copyServices.PerformClick();
        var pasted=copiedText.Split(Environment.NewLine);
        check(pasted.Length==2&&pasted[0].Split("<br>").Length==7&&pasted[0].Contains("java版本：1.8.0_402 端口：无")&&pasted[0].Contains("nginx版本：1.24.0 端口：8080, 8443")&&!copiedText.Contains(host.Name)&&!copiedText.Contains("auditd")&&!copiedText.Contains("postfix"),"copies four filtered services into two cells without host names");filter.Clear();
        copyServices.PerformClick();
        check(copiedText.Split(Environment.NewLine).Length==3&&summary.Text=="已复制 2 台服务器的 5 条服务（两列）","multiple hosts copied in separate table rows");
        grid.CurrentCell=grid.Rows[1].Cells[1];
        check(hostOnly&&scope.Text=="当前服务器"&&results.RowCount==1&&VisibleResults().All(r=>r.Host==store.Hosts[16].Name),"server selection immediately scopes service results");
        copyServices.PerformClick();
        check(copiedText.Contains("example-worker")&&!copiedText.Contains("nginx"),"clipboard follows the selected server");
        filter.Text="nginx";check(results.RowCount==0&&!copyServices.Enabled,"text filter intersects selected server scope");filter.Clear();
        grid.CurrentCell=grid.Rows[0].Cells[1];
        check(results.RowCount==4&&VisibleResults().All(r=>r.Host==host.Name),"switching server replaces displayed results");
        scope.PerformClick();check(!hostOnly&&results.RowCount==5,"all results scope restores both hosts");
        using(var activeJob=new CancellationTokenSource()){
            job=activeJob;BusyState();check(!copyServices.Enabled,"copy disabled during active task");
            job=null;BusyState();check(copyServices.Enabled,"copy restored after active task");
        }
        host.Listeners=[new("tcp",8443,"::","nginx"),new("tcp",22,"0.0.0.0","sshd"),new("udp",53,"127.0.0.1","-")];host.ListenerSource="ss";
        store.Hosts[16].Listeners=[new("tcp",9180,"::","java")];store.Hosts[16].ListenerSource="ss";
        Switch(false,true);check(portsGrid.RowCount==4&&VisiblePorts().Any(x=>x[5]=="归属不可见")&&export.Text=="导出端口清单","ports view retains system and unknown listener, independent of service filter");
        scope.PerformClick();check(portsGrid.RowCount==3&&VisiblePorts().All(p=>p[0]==host.Name),"selected host scopes port view and export data");
        grid.CurrentCell=grid.Rows[1].Cells[1];check(portsGrid.RowCount==1&&VisiblePorts()[0][2]=="9180","port view follows server change");
        scope.PerformClick();check(portsGrid.RowCount==4,"all ports restored by scope switch");
        check(!copyServices.Visible&&!copyServices.Enabled,"copy hidden in ports view");
        filter.Text="归属不可见";check(VisiblePorts().Count==1&&portsGrid.RowCount==1,"port owner filter");filter.Clear();
        ClientSize=new Size(Px(1440),Px(920));Application.DoEvents();using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(0,0,Width,Height));image.Save(Path.Combine(dir,"previewPorts.png"));}
        Switch(true);check(!copyServices.Visible&&!copyServices.Enabled,"copy hidden in log view");
        Switch(false);check(copyServices.Visible&&copyServices.Enabled,"copy restored on query results");
        foreach(int w in new[]{1440,1110,1060}){
            ClientSize=new Size(Px(w),Px(w==1440?920:688));Application.DoEvents();Arrange();Application.DoEvents();using var image=new Bitmap(Width,Height);DrawToBitmap(image,new Rectangle(0,0,Width,Height));image.Save(Path.Combine(dir,"preview"+w+".png"));
            check(safe.Bottom<=right.Height && results.Height>120,"layout "+w);
            check(copyServices.Left>=review.Right&&copyServices.Right<=filter.Left&&(!resultSearch.Visible||copyServices.Right<=resultSearch.Left),"copy button fits result controls "+w);
        }
    }
}
#endif
