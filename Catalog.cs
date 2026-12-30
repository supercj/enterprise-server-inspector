namespace Inventory;

internal static class Catalog
{
    internal const string SystemKind="系统服务", Ops="运维服务", Middleware="中间件", Business="业务服务", Unknown="待确认";
    internal static readonly string[] Kinds=[Business,Middleware,Ops,Unknown,SystemKind];
    internal record Entry(string Id,string Kind,string Purpose,string[] Packages);
    static readonly Dictionary<string,Entry> Items=Build();
    static Dictionary<string,Entry> Build(){
        var map=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        void Add(string names,string kind,string purpose,params string[] packages){
            var aliases=names.Split(' ');
            var entry=new Entry(aliases[0],kind,purpose,packages);
            foreach(string name in aliases)map.Add(name,entry);
        }
        Add("auditd",SystemKind,"记录系统安全事件与操作审计信息","auditd","audit");
        Add("chronyd chrony",SystemKind,"同步服务器时间","chrony");
        Add("crond cron",SystemKind,"按计划执行定时任务","cronie","cron");
        Add("dbus dbus-broker",SystemKind,"为系统进程提供消息通信","dbus");
        Add("getty serial-getty",SystemKind,"提供本地或串口终端登录");
        Add("gssproxy",SystemKind,"代理 GSSAPI 身份认证请求","gssproxy");
        Add("irqbalance",SystemKind,"在多个 CPU 核心间分配硬件中断","irqbalance");
        Add("lvm2-lvmetad",SystemKind,"缓存逻辑卷管理元数据","lvm2");
        Add("polkit",SystemKind,"管理系统操作授权","polkit");
        Add("postfix",SystemKind,"主机邮件传输服务，可投递系统通知和转发邮件","postfix");
        Add("rpcbind",SystemKind,"为 RPC 服务提供端口映射","rpcbind");
        Add("rsyslog",SystemKind,"收集、存储和转发系统日志","rsyslog");
        Add("snmpd",Ops,"通过 SNMP 提供主机监控信息","snmpd","net-snmp");
        Add("sshd ssh",SystemKind,"提供 SSH 远程登录服务","openssh-server");
        Add("systemd-journald",SystemKind,"收集内核和服务日志","systemd");
        Add("systemd-logind",SystemKind,"管理登录用户与会话","systemd");
        Add("systemd-udevd",SystemKind,"处理设备变更与设备节点管理","systemd");
        Add("tuned",SystemKind,"按预设策略调整系统性能","tuned");
        Add("vm-agent",Unknown,"可能为虚拟化或主机运维代理，厂商及用途未核实");
        Add("NetworkManager network",SystemKind,"管理主机网络连接");
        Add("firewalld nftables",SystemKind,"管理主机防火墙策略");
        Add("atd",SystemKind,"执行一次性计划任务");
        Add("accounts-daemon",SystemKind,"维护本地用户信息");
        Add("snapd",SystemKind,"管理 Snap 软件包");
        Add("udisks2 multipathd",SystemKind,"管理磁盘或存储设备");
        Add("rngd",SystemKind,"维护系统随机数熵池");
        Add("ModemManager",SystemKind,"管理移动通信设备");
        Add("zabbix-agent zabbix-agent2",Ops,"采集主机监控指标");
        Add("node_exporter node-exporter prometheus-node-exporter",Ops,"提供 Prometheus 主机指标");
        Add("filebeat",Ops,"采集应用或系统日志并转发到配置的目标","filebeat");
        Add("fluent-bit",Ops,"采集并转发应用或系统日志","fluent-bit");
        Add("edr-agent",Ops,"终端检测与响应代理");
        Add("vmtoolsd open-vm-tools",Ops,"提供虚拟机与宿主机集成服务");
        Add("redis-server redis",Middleware,"内存数据存储与缓存","redis-server","redis");
        Add("redis-sentinel",Middleware,"Redis 高可用监控与故障转移","redis-sentinel","redis");
        Add("mysql mysqld",Middleware,"MySQL 关系型数据库","mysql-community-server","mysql-server");
        Add("mariadb mariadbd",Middleware,"MariaDB 关系型数据库","mariadb-server","MariaDB-server");
        Add("postgresql postgres postmaster",Middleware,"PostgreSQL 关系型数据库","postgresql-server");
        Add("mongod",Middleware,"MongoDB 文档数据库","mongodb-org-server","mongodb-server");
        Add("nginx",Middleware,"Web 服务或反向代理","nginx-core","nginx","nginx-full","nginx-light","nginx-extras","openresty","tengine");
        Add("apache2 httpd",Middleware,"Apache Web 服务","apache2","httpd");
        Add("caddy",Middleware,"Web 服务或反向代理","caddy");
        Add("kafka kafka-server confluent-kafka",Middleware,"消息与事件流处理","kafka","confluent-kafka");
        Add("zookeeper zookeeper-server",Middleware,"分布式协调服务（ZooKeeper）","zookeeper");
        Add("rabbitmq-server rabbitmq",Middleware,"RabbitMQ 消息队列","rabbitmq-server");
        Add("apollo-portal",Middleware,"Apollo 配置中心的管理控制台");
        Add("apollo-service",Middleware,"Apollo 配置中心服务端，具体组件以部署为准");
        Add("apollo-configservice apollo-config-service",Middleware,"Apollo 配置中心的配置读取与变更通知服务");
        Add("apollo-adminservice apollo-admin-service",Middleware,"Apollo 配置中心的配置管理与发布服务");
        Add("docker dockerd",Middleware,"管理容器运行环境","docker-ce","docker.io");
        Add("containerd",Middleware,"管理容器运行与生命周期","containerd.io","containerd");
        Add("haproxy",Middleware,"负载均衡与请求转发","haproxy");
        Add("memcached",Middleware,"内存缓存服务","memcached");
        Add("tomcat",Middleware,"Java Web 应用容器");
        Add("php-fpm",Middleware,"PHP 应用进程管理");
        foreach(var server in new[]{"gunicorn","uwsgi","uvicorn"})Add(server,Middleware,"Web 应用运行服务");
        Add("pm2",Ops,"管理应用进程");
        Add("java",Unknown,"Java 运行进程，具体应用待确认");
        Add("kibana",Middleware,"Kibana 数据分析与可视化控制台（内嵌 Node 运行进程）","kibana");
        Add("node nodejs",Middleware,"Node.js 运行环境，具体应用以脚本与端口为准","nodejs","node");
        Add("python",Unknown,"Python 运行进程，具体用途待确认");
        Add("dotnet",Unknown,".NET 运行进程，具体应用待确认");
        Add("beam.smp",Unknown,"Erlang 运行进程，具体应用待确认");
        return map;
    }
    internal static Entry Identify(string name){
        var key=name.Split('@')[0].ToLowerInvariant();
        if(PostgresUnit(name)){
            var major=System.Text.RegularExpressions.Regex.Match(name,@"^(?:postgresql-|postgresql@)([0-9]+(?:\.[0-9]+)?)").Groups[1].Value;
            var packages=major.Length==0?Items["postgresql"].Packages:new[]{"postgresql"+major.Replace(".","",StringComparison.Ordinal)+"-server","postgresql-"+major};
            return Items["postgresql"] with {Packages=packages};
        }
        if(Items.TryGetValue(key,out var entry))return entry;
        if(key.StartsWith("python")&&key[6..].All(c=>char.IsAsciiDigit(c)||c=='.'))return Items["python"];
        if(key.StartsWith("systemd-")||key.StartsWith("lvm2-")||key=="user")return new(key,SystemKind,"系统基础服务，具体职责待确认",[]);
        return new(key,Unknown,"服务用途待确认",[]);
    }
    internal static bool PostgresUnit(string name)=>System.Text.RegularExpressions.Regex.IsMatch(name,@"\Apostgresql(?:-[0-9]+(?:\.[0-9]+)?|@[0-9]+(?:\.[0-9]+)?-[A-Za-z0-9_.-]+)?\z");
    internal static (string Name,string Purpose,string Kind,string Version) JavaApp(string id){
        if(id=="nacos-standalone")return ("Nacos","注册与配置中心，进程启动标记显示为单机模式",Middleware,"");
        if(id=="kafka.Kafka"||id.StartsWith("kafka.Kafka@",StringComparison.Ordinal))
            return ("kafka",Items["kafka"].Purpose,Middleware,id.Length==11?"":id[12..]);
        if(id=="zookeeper.ZK"||id.StartsWith("zookeeper.ZK@",StringComparison.Ordinal))
            return ("zookeeper",Items["zookeeper"].Purpose,Middleware,id.StartsWith("zookeeper.ZK@",StringComparison.Ordinal)?id["zookeeper.ZK@".Length..]:"");
        var name=id[..^4];
        var match=System.Text.RegularExpressions.Regex.Match(name,@"\A(.+?)-([0-9]+(?:\.[0-9]+)+(?:[.+_-][A-Za-z0-9]+)*)\z");
        var product=match.Success?match.Groups[1].Value:name;
        var version=match.Success?match.Groups[2].Value:"";
        if(Items.TryGetValue(product,out var apollo)&&apollo.Id.StartsWith("apollo-",StringComparison.Ordinal))
            return (product,apollo.Purpose,apollo.Kind,version);
        return product.ToLowerInvariant() switch{
            "nacos-server" or "nacos" => ("Nacos","服务注册与配置中心",Middleware,version),
            "zookeeper" => ("zookeeper",Items["zookeeper"].Purpose,Middleware,version),
            _ => (product,"独立运行的 Java 应用，具体用途未核实",Business,version)
        };
    }
    internal static string? AgentPurpose(string package)=>package switch{
        "open-vm-tools" or "VMwareTools"=>"VMware 虚拟机客户机集成代理",
        "qemu-guest-agent"=>"QEMU 虚拟机客户机代理",
        "WALinuxAgent" or "walinuxagent"=>"Microsoft Azure Linux 虚拟机代理",
        _=>null};
    internal static bool SameService(string service,string process)=>service==process||
        Items.TryGetValue(service,out var known)&&Items.TryGetValue(process,out var owner)&&known.Id==owner.Id;
}
