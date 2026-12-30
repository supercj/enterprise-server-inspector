#!/bin/bash
# Run from the source directory. Fake all service/process/socket sources and use only fixture files.
set -eu
mkdir -p qa/fixtures/8/jre/bin qa/fixtures/17/bin qa/fixtures/ng qa/fixtures/agent qa/fixtures/init qa/fixtures/proc-net
base="$PWD/qa/fixtures"
proc_net="$base/proc-net-unavailable"
printf 'JAVA_VERSION="1.8.0_402"\n' > "$base/8/release"
printf 'JAVA_VERSION="17.0.10"\n' > "$base/17/release"
printf 'mock' > "$base/8/jre/bin/java"
printf 'mock' > "$base/17/bin/java"
printf '\0binary\0nginx version: nginx/1.24.0\0...nginx/1.18.0\0' > "$base/ng/nginx"
printf 'mock' > "$base/agent/vmtoolsd"
printf 'mock' > "$base/init/vm-agent"
uname(){ echo qa; }
systemctl(){
    case "$1" in
        list-units) printf 'nginx.service loaded active running Web\nvm-agent.service loaded active running Agent\nfoo.service loaded inactive dead Foo\n';;
        show) case "${!#}" in vm-agent.service) printf 'MainPID=910\nSourcePath=%s/init/vm-agent\nFragmentPath=\n' "$base";; nginx.service)
          case "$3" in MainPID) printf 'MainPID=195\n';; ExecStart) printf 'ExecStart={ path=%s/ng/nginx ; argv[]=not-for-output }\n' "$base";; esac;; esac;;
    esac
}
ps(){
    [ "$1" = -C ] && [ "$4" = pid=,comm=,stat= ] || return 2
    printf '195 nginx S\n198 nginx S\n199 nginx S\n'
    case "$2" in *java*) printf '401 java Sl\n402 java Sl\n409 java Z\n200 node Z\n';; esac
    case "$2" in *order-worker*) printf '801 order-worker S\n';; esac
}
readlink(){ case "$1" in "$base"/*) printf '%s\n' "$1";; *) return 1;; esac; }
ss(){
    printf '%s\n' 'Netid State Recv-Q Send-Q Local Address:Port Peer Address:Port Process' \
      'tcp LISTEN 0 64 [::]:8443 [::]:* users:(("nginx",pid=195,fd=7))' \
      'tcp LISTEN 0 64 *:8443 *:* users:(("nginx",198,6))' \
      'tcp LISTEN 0 64 127.0.0.1:8080 0.0.0.0:* users:(("nginx",198,6))' \
      'tcp LISTEN 0 64 *:9001 *:* users:(("nginx-other",pid=1,fd=9))' \
      'tcp ESTAB 0 64 *:9002 *:* users:(("nginx",pid=195,fd=3))' \
      'tcp LISTEN 0 64 *:9003 *:* users:(("java",pid=401,fd=5))' \
      'tcp LISTEN 0 64 [fe80::1]%eth0:22 [::]:*' \
      'tcp LISTEN 0 64 *:9100 *:* users:(("one",pid=1,fd=3),("two",pid=2,fd=4))' \
      'udp UNCONN 0 0 *:443 *:* users:(("nginx",pid=195,fd=8))'
}
netstat(){ printf '%s\n' 'tcp6 0 0 :::8000 :::* LISTEN 195/nginx: master' 'udp 0 0 0.0.0.0:555 0.0.0.0:* 195/nginx' 'tcp 0 0 127.0.0.1:666 0.0.0.0:* LISTEN -' 'udp 0 0 127.0.0.1:667 127.0.0.1:53 195/nginx'; }
dpkg-query(){
    if [ "$1" = -S ]; then case "$3" in */vmtoolsd) printf 'open-vm-tools: %s\n' "$3";; */vm-agent) printf 'example-unit: %s\n' "$3";; esac
    elif [ "$4" = open-vm-tools ]; then printf 'open-vm-tools\t12.4.0-3\tinstall ok installed\n'
    elif [ "$4" = example-unit ]; then printf 'example-unit\t1.3.8\tinstall ok installed\n'
    else printf 'PKG\tnginx\t1.20.0\tinstall ok installed\nPKG\tnginx-full\t1.20.0\tdeinstall ok config-files\n';fi
}
rpm(){
    if [ "$1" = -qf ]; then case "$5" in */vmtoolsd) printf 'open-vm-tools\t12.4.0-4\n';; */nginx) printf 'nginx-custom\t1.24.0-2\n';; */vm-agent) printf 'example-unit\t1.3.9\n';; esac
    else printf 'PKG\tnginx\t1.20.0-1\n';fi
}
head(){ case "${3:-}" in /proc/401/cgroup) printf '0::/system.slice/example-route.service\n';; *) command head "$@";; esac; }
# Replace only the procfs path binding in the fixture copy. No production overrides.
sed -e 's|^        link=/proc/\$id/exe$|        case "$id" in 401) link="$base/8/jre/bin/java";; 402) link="$base/17/bin/java";; *) link="$base/ng/nginx";; esac|' \
    -e 's|agent_link=/proc/\$agent_pid/exe|agent_link="$base/agent/vmtoolsd"|' \
    -e 's|/proc/net/|"$proc_net"/|g' Linux.sh > "$base/script.sh"
if grep -q 'link=/proc/' "$base/script.sh"; then exit 1; fi
run(){ (set +eu; . "$base/script.sh" "$@") > "$base/out"; cat "$base/out"; }
require(){ grep -Fxq "$1" "$base/out" || { echo "Expected $1";exit 1; }; }
run apps order-worker
require $'APP\torder-worker\t-'
require $'VER\tjava\t1.8.0_402'
require $'VER\tjava\t17.0.10'
require $'VER\tnginx\t1.24.0'
require $'UNIT\tjava\texample-route'
require $'OWN\tvm-agent\topen-vm-tools\t12.4.0-3'
require $'SOCKSRC\tss\t-'
require $'SOCK\ttcp\t8443\t::\tnginx'
require $'SOCK\ttcp\t8080\t127.0.0.1\tnginx'
require $'SOCK\tudp\t443\t*\tnginx'
require $'SOCK\ttcp\t22\tfe80::1%eth0\t-'
require $'SOCK\ttcp\t9100\t*\tone'
require $'SOCK\ttcp\t9100\t*\ttwo'
[ "$(grep -c '^SOCK[[:space:]]' "$base/out")" = 9 ]
[ "$(grep -c '^VER' "$base/out")" = 3 ]
if grep -Eq 'node|9002|nginx-full|foo|fixtures|pid=' "$base/out"; then exit 1; fi
ss(){ return 1; }
unset -f dpkg-query
run units ''
require $'SOCKSRC\tnetstat\t-'
require $'SOCK\ttcp\t8000\t::\tnginx'
require $'SOCK\tudp\t555\t0.0.0.0\tnginx'
require $'SOCK\ttcp\t666\t127.0.0.1\t-'
require $'VER\tnginx\t1.24.0'
require $'PKG\tnginx\t1.20.0-1'
require $'OWN\tvm-agent\topen-vm-tools\t12.4.0-4'
if grep -Eq '^APP|667|java' "$base/out"; then exit 1; fi
printf '\0nginx/1.25.3\0openresty/1.25.3.2\0' > "$base/ng/nginx"
run units ''
require $'VER\tnginx\t1.25.3.2'
printf '\0Tengine version: Tengine/2.3.3\0nginx version: nginx/1.18.0\0' > "$base/ng/nginx"
run units ''
require $'VER\tnginx\t2.3.3'
printf '\0Tengine version: Tengine/2.3.3\0Tengine version: Tengine/2.3.4\0' > "$base/ng/nginx"
run units ''
if grep -Eq '^VER[[:space:]]nginx' "$base/out"; then exit 1; fi
require $'WARN\tnginx-banner\t-'
printf '%s\n' '#!/bin/sh' 'echo "nginx version: openresty/1.25.3.2"' 'echo unexpected-execution > "$base/executed"' > "$base/ng/nginx"
chmod 700 "$base/ng/nginx"
export base
(
    readlink(){ return 1; }
    run units ''
    require $'DISK\tnginx\t1.25.3.2'
    require $'WARN\tnginx-exe\t-'
    if grep -Eq '^VER[[:space:]]nginx|argv|not-for-output' "$base/out" || [ -e "$base/executed" ]; then exit 1; fi
)
printf 'binary without a structured version' > "$base/ng/nginx"
run units ''
require $'OWN\tnginx\tnginx-custom\t1.24.0-2'
netstat(){ return 1; }
readlink(){ return 1; }
run apps ''
require $'WARN\tjava-meta\t-'
require $'WARN\tnginx-meta\t-'
require $'WARN\tnginx-exe\t-'
require $'WARN\tsockets\t-'
require $'OWN\tvm-agent-unit\texample-unit\t1.3.9'
if grep -Eq '^VER|^SOCK' "$base/out"; then exit 1; fi
ss(){ printf 'Netid State Recv-Q Send-Q Local Address:Port Peer Address:Port Process\n'; }
run units ''
require $'SOCKSRC\tss\t-'
if grep -Eq '^SOCK[[:space:]]' "$base/out"; then exit 1; fi
ss(){ return 1; }
proc_net="$base/proc-net"
header='  sl  local_address rem_address   st'
printf '%s\n' "$header" '   0: 0100007F:01BB 00000000:0000 0A' '   1: 00000000:01BD 00000000:0000 01' > "$base/proc-net/tcp"
printf '%s\n' "$header" '   0: 00000000000000000000000001000000:1F90 00000000000000000000000000000000:0000 0A' > "$base/proc-net/tcp6"
printf '%s\n' "$header" '   0: 00000000:0035 00000000:0000 07' '   1: 00000000:0036 0100007F:0035 07' > "$base/proc-net/udp"
run units ''
require $'SOCKSRC\tproc\t-'
require $'SOCK\ttcp\t443\t127.0.0.1\t-'
require $'SOCK\ttcp\t8080\t::1\t-'
require $'SOCK\tudp\t53\t0.0.0.0\t-'
[ "$(grep -c '^SOCK[[:space:]]' "$base/out")" = 3 ]

# Exercise the structured app identifiers and exact process-to-port mapping.
mkdir -p "$base/jdk1.8.0_181-amd64/bin" "$base/pg" "$base/jars/one" "$base/jars/two" "$base/bin" "$base/nvm/versions/node/v20.11.1/bin"
printf 'jar-a' > "$base/jars/one/apollo-portal.jar"
printf 'jar-b' > "$base/jars/two/apollo-portal.jar"
printf 'bin' > "$base/bin/redis-server"
printf 'bin' > "$base/bin/beam.smp"
printf 'bin' > "$base/nvm/versions/node/v20.11.1/bin/node"
printf 'mock' > "$base/jdk1.8.0_181-amd64/bin/java"
printf 'mock' > "$base/pg/postgres"
systemctl(){
    case "$1:$3" in
        list-units:*) printf 'postgresql-10.service loaded active running PostgreSQL\npostgresql@14-main.service loaded active running Debian PostgreSQL\n';;
        show:MainPID)
            case "$4" in postgresql-10.service) echo 'MainPID=501';; postgresql@14-main.service) echo 'MainPID=502';; esac;;
    esac
}
ps(){
    printf '401 java S\n402 java S\n403 java S\n404 java S\n405 java S\n406 java S\n407 java S\n408 java S\n410 java S\n411 java S\n412 java S\n413 java S\n414 java S\n501 postgres S\n502 postgres S\n601 filebeat S\n901 redis-server S\n902 node S\n904 beam.smp S\n'
}
readlink(){
    case "$1" in
        "$base"/*) printf '%s\n' "$1";;
        /proc/501/exe) printf '%s/pg/postgres\n' "$base";;
        /proc/901/exe) printf '%s/bin/redis-server\n' "$base";;
        /proc/902/exe) printf '%s/nvm/versions/node/v20.11.1/bin/node\n' "$base";;
        /proc/904/exe) printf '%s/bin/beam.smp\n' "$base";;
        *) return 1;;
    esac
}
head(){
    case "$3" in
        /proc/401/cmdline) printf '%s\0' java '-Dsample=private-value' -jar '/my install/sample-notifier-0.1.0.jar' '--secret=private-value';;
        /proc/402/cmdline) printf '%s\0' java '-Dnacos.standalone=true' -cp '/private/location' com.example.Main;;
        /proc/403/cmdline) printf '%s\0' java -jar ./sample-console-0.2.3.jar;;
        /proc/404/cmdline) printf '%s\0' java -jar ./sample-resources-2.0.0.jar;;
        /proc/405/cmdline) printf '%s\0' java -cp '/private/location/kafka_2.12-2.8.2.jar' com.example.Main kafka.Kafka -jar fake.jar;;
        /proc/406/cmdline) printf '%s\0' java '-Dnacos.standalone=true' -jar /private/location/nacos-server-2.4.3.jar;;
        /proc/407/cmdline)
            long_classpath=$(awk 'BEGIN{for(i=0;i<200;i++)printf "/private/location/dependency-%d.jar:",i}')
            printf '%s\0' java -Xmx1G -cp "${long_classpath}/private/location/kafka_2.12-2.8.2.jar:/private/location/kafka-clients-2.8.2.jar" kafka.Kafka /private/location/server.properties;;
        /proc/408/cmdline) printf '%s\0' java -classpath '/private/location/kafka_2.12-2.8.2.jar:/private/location/kafka_2.12-2.7.0.jar' kafka.Kafka /private/location/server.properties;;
        /proc/410/cmdline) printf '%s\0' java --class-path=/private/location/kafka_2.13-3.9.0.jar kafka.Kafka /private/location/server.properties;;
        /proc/411/cmdline) printf '%s\0' java -cp '/private/location/*:/private/location/kafka_2.12-9.8.7.jar' kafka.Kafka /private/location/server.properties;;
        /proc/412/cmdline) printf '%s\0' java -Xmx512m -cp '/private/location/zookeeper-3.8.1.jar:/private/location/zookeeper-jute-3.8.1.jar' org.apache.zookeeper.server.quorum.QuorumPeerMain /private/location/zoo.cfg;;
        /proc/413/cmdline) printf '%s\0' java -jar "$base/jars/one/apollo-portal.jar" --spring.config=private-value;;
        /proc/414/cmdline) printf '%s\0' java -jar "$base/jars/two/apollo-portal.jar";;
        *) command head "$@";;
    esac
}
ss(){
    printf '%s\n' \
        'tcp LISTEN 0 64 *:8088 *:* users:(("java",pid=401,fd=3))' \
        'tcp LISTEN 0 64 *:8848 *:* users:(("java",402,3))' \
        'tcp LISTEN 0 64 *:9848 *:* users:(("java",pid=406,fd=3))' \
        'tcp LISTEN 0 50 192.0.2.235:9092 *:* users:(("java",pid=407,fd=127))' \
        'tcp LISTEN 0 50 192.0.2.235:9192 *:* users:(("java",pid=408,fd=127))' \
        'tcp LISTEN 0 50 192.0.2.235:9292 *:* users:(("java",pid=410,fd=127))' \
        'tcp LISTEN 0 50 192.0.2.235:9392 *:* users:(("java",pid=411,fd=127))' \
        'tcp LISTEN 0 64 *:9200 *:* users:(("java",pid=405,fd=3))' \
        'tcp LISTEN 0 64 *:5432 *:* users:(("postgres",pid=501,fd=3))' \
        'tcp LISTEN 0 64 *:5433 *:* users:(("postgres",pid=502,fd=3))' \
        'tcp LISTEN 0 64 *:9000 *:*' \
        'tcp LISTEN 0 64 *:2181 *:* users:(("java",pid=412,fd=3))' \
        'tcp LISTEN 0 64 0.0.0.0:8070 *:* users:(("java",pid=413,fd=3))' \
        'tcp LISTEN 0 64 *:5672 *:* users:(("beam.smp",pid=904,fd=3))'
}
timeout(){ shift; "$@"; }
unzip(){
    if [ "$1" = -p ]; then
        case "${2##*/}" in
            apollo-portal.jar)
                case "$2" in
                    *jars/one/*) printf 'Manifest-Version: 1.0\r\nImplementation-Version: 1.9.2\r\nSpring-Boot-Version: 2.7.18\r\n' ;;
                    *) printf 'Implementation-Version: v9.9.9\r\n' ;;
                esac;;
        esac
    elif [ "$1" = -l ]; then
        printf '%s\n' 'Archive:  mock' '  Length      Date    Time    Name' '---------  ---------- -----   ----' \
          '     1234  2024-01-01 00:00   BOOT-INF/lib/tomcat-embed-core-9.0.83.jar' \
          '      800  2024-01-01 00:00   BOOT-INF/lib/log4j-core-2.17.2.jar' \
          '    90000  2024-01-01 00:00   BOOT-INF/lib/log4j-1.2.17.jar' \
          '      700  2024-01-01 00:00   BOOT-INF/lib/log4j-api-2.17.2.jar' \
          '      700  2024-01-01 00:00   BOOT-INF/lib/log4j-over-slf4j-1.7.36.jar' \
          '      500  2024-01-01 00:00   BOOT-INF/classes/secret-password.txt' \
          '---------                     -------' '    99999                     7 files'
    fi
}
rpm(){
    case "$1" in
        -qf) case "$5" in
            */postgres) printf 'postgresql10-server\t10.22-1\n';;
            */bin/redis-server) printf 'redis\t6.2.7-1.el7\n';;
            */bin/beam.smp) printf 'rabbitmq-server\t3.12.4-1\n';;
        esac;;
        -q)
            case " $* " in *' postgresql10-server '*) printf 'PKG\tpostgresql10-server\t10.23-1\n';; esac
            case " $* " in *' postgresql-14 '*) printf 'PKG\tpostgresql-14\t14.13-1\n';; esac
            case " $* " in *' filebeat '*) printf 'PKG\tfilebeat\t7.17.9\n';; esac;;
    esac
}
sed -e 's|^        link=/proc/\$id/exe$|        case "$id" in 401) link="$base/8/jre/bin/java";; 402) link="$base/17/bin/java";; 403\|404\|405\|406\|412\|413\|414) link="$base/jdk1.8.0_181-amd64/bin/java";; esac|' \
    -e 's|np_exe=/proc/$npid/exe|case "$npid" in 901) np_exe="$base/bin/redis-server";; 902) np_exe="$base/nvm/versions/node/v20.11.1/bin/node";; 904) np_exe="$base/bin/beam.smp";; *) np_exe=none;; esac|' \
    -e 's|"/proc/\$pgpid/exe" -ef|"$base/pg/postgres" -ef|g' Linux.sh > "$base/script.sh"
run apps ''
require $'JAPP\tsample-notifier-0.1.0.jar\t-'
require $'JAPP\tnacos-standalone\t-'
require $'JAPP\tnacos-server-2.4.3.jar\tstandalone'
require $'JAPP\tsample-console-0.2.3.jar\t-'
require $'JAPP\tsample-resources-2.0.0.jar\t-'
require $'APP\tfilebeat\t-'

require $'DISK\tjava\t1.8.0_181'
require $'WARN\tjava-release\t-'
require $'JPORT\tsample-notifier-0.1.0.jar\ttcp\t8088'
require $'JPORT\tnacos-standalone\ttcp\t8848'
require $'JPORT\tnacos-server-2.4.3.jar\ttcp\t9848'
require $'JAPP\tkafka.Kafka@2.8.2\t-'
require $'JAPP\tkafka.Kafka@3.9.0\t-'
require $'JAPP\tkafka.Kafka\t-'
require $'JPORT\tkafka.Kafka@2.8.2\ttcp\t9092'
require $'JPORT\tkafka.Kafka\ttcp\t9192'
require $'JPORT\tkafka.Kafka@3.9.0\ttcp\t9292'
require $'JPORT\tkafka.Kafka\ttcp\t9392'
require $'SOCK\ttcp\t9200\t*\tjava'
if grep -Eq '^JPORT.*9200|^J(APP|PORT).*kafka\.Kafka@(2\.7\.0|9\.8\.7)' "$base/out"; then exit 1; fi
require $'PGPORT\tpostgresql-10\ttcp\t5432'
require $'PGPORT\tpostgresql@14-main\ttcp\t5433'
require $'OWN\tpostgresql-10\tpostgresql10-server\t10.22-1'
require $'PKG\tpostgresql10-server\t10.23-1'
require $'PKG\tpostgresql-14\t14.13-1'
require $'PKG\tfilebeat\t7.17.9'
require $'JAPP\tzookeeper.ZK@3.8.1\t-'
require $'JPORT\tzookeeper.ZK@3.8.1\ttcp\t2181'
require $'JMVER\tapollo-portal.jar\t1.9.2'
require $'JMVER\tapollo-portal.jar\t9.9.9'
require $'JLIB\tapollo-portal.jar\ttomcat-embed-core\t9.0.83'
require $'JLIB\tapollo-portal.jar\tlog4j-core\t2.17.2'
require $'JLIB\tapollo-portal.jar\tlog4j\t1.2.17'
[ "$(grep -c $'^JLIB\tapollo-portal.jar' "$base/out")" = 6 ]
require $'OWN\tredis-server\tredis\t6.2.7-1.el7'
require $'VER\tnode\t20.11.1'
require $'OWN\trabbitmq-server\trabbitmq-server\t3.12.4-1'
if grep -Eq 'private-value|private/location|my install|fake[.]jar|pid=|^JPORT.*9000|log4j-api|log4j-over-slf4j|secret-password|jars/one|jars/two|bin/redis-server|nvm/versions' "$base/out"; then exit 1; fi
echo 'PASS ZooKeeper, JAR manifest, embedded libs, native packages, Node path, and path privacy'

echo 'PASS Kafka, Java privacy and PID ownership, PostgreSQL, and Filebeat'
systemctl(){ if [ "$1" = list-units ]; then awk 'BEGIN{for(i=1;i<=33;i++)print "postgresql@14-"i".service loaded active running db"}';fi; }
run units '' > /dev/null
require $'WARN\tpostgres-unit-limit\t-'
systemctl(){ :; }
ps(){ awk 'BEGIN{for(i=1;i<=97;i++) print "401 java Sl";for(i=1;i<=25;i++) print "500 postgres S"}'; }
run apps '' > /dev/null
require $'WARN\tjava-limit\t-'
require $'WARN\tpostgres-process-limit\t-'
echo 'PASS explicit truncation warnings'
printf 'PASS runtime, package evidence, Java unit, all local listeners, unowned sockets, and collection failures\n'
