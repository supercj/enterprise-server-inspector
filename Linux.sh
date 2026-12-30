# Fixed read-only inventory. Extract only allowlisted Java identifiers locally.
export LC_ALL=C SYSTEMD_COLORS=0 SYSTEMD_PAGER=cat
set -f
machine=$(uname -n) || exit 11
printf 'HOST\t%s\n' "$machine"
if units=$(systemctl list-units --type=service --state=running --no-pager --no-legend --full 2>/dev/null); then
    printf '%s\n' "$units" | awk '$1 ~ /[.]service$/ && $2=="loaded" && $3=="active" && $4=="running" {s=$1;sub(/[.]service$/,"",s);printf "ROW\t%s\t-\n",s}' || exit 13
else
    printf 'WARN\tsystemd\t-\n'
fi
pg_units=$(printf '%s\n' "$units" | awk '$1 ~ /^postgresql(-[0-9]+([.][0-9]+)?|@[0-9]+([.][0-9]+)?-[A-Za-z0-9_.-]+)?[.]service$/ && $2=="loaded" && $3=="active" && $4=="running" {sub(/[.]service$/,"",$1);if(++n<=32)print $1;else {print "LIMIT";exit}}')
case "$pg_units" in *LIMIT) printf 'WARN\tpostgres-unit-limit\t-\n'; pg_units=${pg_units%LIMIT};; esac
if [ "$1" = apps ]; then
    names=java,node,nodejs,python,python2,python2.7,python3,python3.6,python3.7,python3.8,python3.9,python3.10,python3.11,python3.12,python3.13,python3.14,dotnet,nginx,httpd,apache2,php-fpm,gunicorn,uwsgi,redis-server,redis-sentinel,mysqld,mariadbd,postgres,postmaster,mongod,haproxy,memcached,dockerd,containerd,beam.smp,tomcat,caddy,pm2,uvicorn,filebeat,node,nodejs
    if [ -n "$2" ]; then names="$names,$2"; fi
else
    names=$(printf '%s\n' "$units" | awk '$1=="nginx.service" || $1=="java.service" {sub(/[.]service$/,"",$1); print sep $1; sep=","}' | tr -d '\n')
fi
procs=
if [ -n "$names" ]; then
    if procs=$(ps -C "$names" -o pid=,comm=,stat= 2>/dev/null); then
        if [ "$1" = apps ]; then
            printf '%s\n' "$procs" | awk 'NF==3 && $1~/^[0-9]+$/ && $3 !~ /^[ZX]/ && !seen[$2]++ {printf "APP\t%s\t-\n",$2}' || exit 13
        fi
    elif [ "$?" -ne 1 ] || ! ps -p "$$" -o comm= >/dev/null 2>&1; then
        printf 'WARN\tprocess\t-\n'
    fi
fi

# Read only the service name from a process cgroup. Never return the cgroup path.
unit_for_pid() {
    head -c 8192 "/proc/$1/cgroup" 2>/dev/null | awk -F / '
        { for(i=NF;i>1;i--) if ($i ~ /^[A-Za-z0-9][A-Za-z0-9_.@-]*[.]service$/ && $i !~ /^user@[0-9]+[.]service$/) {
            s=$i;sub(/[.]service$/,"",s); if(length(s)<=120){print s;exit} } }'
}

# Keep process IDs and paths local. Never start a JVM or run an inspected executable.
java_release() {
    [ -f "$1" ] && [ -r "$1" ] || return 1
    head -c 65536 "$1" 2>/dev/null | awk -F '"' '/^JAVA_VERSION="[0-9][0-9A-Za-z.+_-]*"[[:space:]]*$/ {print $2;exit}'
}
java_name() {
    head -c 32768 "/proc/$1/cmdline" 2>/dev/null | awk '
      function classpath_ver(cp, re, strip_prefix,    items,n,i,s,v,found) {
        n=split(cp,items,":");found="";
        for(i=1;i<=n;i++) {
          s=items[i];sub(/^.*\//,"",s);
          if(s=="*") return "";
          if(s !~ re) continue;
          v=s;sub(strip_prefix,"",v);sub(/[.]jar$/,"",v);
          if(length(v)>64 || (found!="" && v!=found)) return "";
          found=v;
        }
        return found;
      }
      function kafka_version(cp) {
        return classpath_ver(cp, "^kafka_[0-9]+([.][0-9]+)+-[0-9]+([.][0-9]+)+([.+_-][A-Za-z0-9]+)*[.]jar$", "^kafka_[0-9.]+-");
      }
      function zk_version(cp) {
        return classpath_ver(cp, "^zookeeper-[0-9]+([.][0-9]+)+([.+_-][A-Za-z0-9]+)*[.]jar$", "^zookeeper-");
      }
      BEGIN {RS=sprintf("%c",0)}
      NR==1 {next}
      broker {confirmed_broker=1;exit}
      zkmain {confirmed_zk=1;exit}
      NR>256 {exit}
      classpath {kv=kafka_version($0);zv=zk_version($0);classpath=0;next}
      /^--class-path=/ && !jar && !skip {kv=kafka_version(substr($0,14));zv=zk_version(substr($0,14));next}
      length($0)>4096 {exit}
      jar {
        s=$0;sub(/^.*\//,"",s);
        if(length(s)<=128 && s~/^[A-Za-z0-9][A-Za-z0-9_.+-]*[.]jar$/) {f=s;if($0~/^\// && length($0)<=1024)jp=$0}
        exit
      }
      skip {skip=0;next}
      $0=="-jar" {jar=1;next}
      $0=="-Dnacos.standalone=true" {nacos=1;next}
      $0~/^(-m|--module|--module=)/ {exit}
      $0~/^(-cp|-classpath|--class-path)$/ {classpath=1;next}
      $0~/^(-p|--module-path|--add-opens|--add-exports|--add-reads|--patch-module)$/ {skip=1;next}
      $0=="kafka.Kafka" {broker=1;next}
      $0=="org.apache.zookeeper.server.quorum.QuorumPeerMain" || $0=="org.apache.zookeeper.server.ZooKeeperServerMain" {zkmain=1;next}
      $0!~/^-/ {exit}
      END {
        if (confirmed_broker) printf "kafka.Kafka%s\t-\t\n",(kv!="" ? "@" kv : "");
        else if (confirmed_zk) printf "zookeeper.ZK%s\t-\t\n",(zv!="" ? "@" zv : "");
        else if (f!="") printf "%s\t%s\t%s\n",f,(nacos && f ~ /^nacos(-server)?(-[0-9]+([.][0-9]+)+([.+_-][A-Za-z0-9]+)*)?[.]jar$/ ? "standalone" : "-"),jp;
        else if (nacos) print "nacos-standalone\t-\t";
      }'
}

# Bounded read-only zip entry reads. Never extract to disk or launch Java.
run_bounded() {
    if command -v timeout >/dev/null 2>&1; then timeout 5 "$@" 2>/dev/null; else "$@" 2>/dev/null; fi
}
py_zip_entry='
import sys, zipfile
try:
    with zipfile.ZipFile(sys.argv[1]) as z, z.open(sys.argv[2]) as f:
        sys.stdout.buffer.write(f.read(65536))
except Exception:
    pass'
py_boot_libs='
import sys, zipfile, re
pat = re.compile(r"^BOOT-INF/lib/(tomcat-embed-core|log4j-core|log4j)-[0-9][^/]*[.]jar$")
try:
    n = 0
    with zipfile.ZipFile(sys.argv[1]) as z:
        for name in z.namelist():
            if pat.match(name):
                print(name)
                n += 1
                if n >= 64: break
except Exception:
    pass'

jar_entry_stream() {
    if command -v unzip >/dev/null 2>&1; then
        run_bounded unzip -p "$1" "$2"
    else
        pybin=$(command -v python3 2>/dev/null || command -v python 2>/dev/null)
        [ -n "$pybin" ] || return 1
        run_bounded "$pybin" -c "$py_zip_entry" "$1" "$2"
    fi
}
jar_manifest_version() {
    jar_entry_stream "$1" META-INF/MANIFEST.MF | head -c 65536 | awk '
      { sub(/\r$/,"") }
      /^Implementation-Version:/ { v=substr($0,24); sub(/^[ \t]+/,"",v); sub(/[ \t]+$/,"",v); cont=1; next }
      cont && /^ / { v=v substr($0,2); next }
      { cont=0 }
      END {
          if (v ~ /^v[0-9]/) v=substr(v,2)
          if (v ~ /^[0-9][0-9A-Za-z.+_-]*$/ && length(v)<=64) print v
      }'
}
boot_lib_entries() {
    if command -v unzip >/dev/null 2>&1; then
        run_bounded unzip -l "$1" | awk 'NF>=4 { n=$NF; if (n ~ /^BOOT-INF\/lib\/(tomcat-embed-core|log4j-core|log4j)-[0-9][^\/]*[.]jar$/) print n }' | head -n 64
    else
        pybin=$(command -v python3 2>/dev/null || command -v python 2>/dev/null)
        [ -n "$pybin" ] || return 1
        run_bounded "$pybin" -c "$py_boot_libs" "$1"
    fi
}
boot_lib_records() {
    # $1 = local JAR path, $2 = public JAR identifier; only lib artifact names and versions leave this function.
    boot_lib_entries "$1" | awk -v app="$2" -F / '
      { b=$NF; kind=""; ver="" }
      b ~ /^tomcat-embed-core-[0-9]/ { kind="tomcat-embed-core"; ver=b; sub(/^tomcat-embed-core-/,"",ver); sub(/[.]jar$/,"",ver) }
      b ~ /^log4j-core-[0-9]/ { kind="log4j-core"; ver=b; sub(/^log4j-core-/,"",ver); sub(/[.]jar$/,"",ver) }
      b ~ /^log4j-[0-9]/ && b !~ /^log4j-core-/ { kind="log4j"; ver=b; sub(/^log4j-/,"",ver); sub(/[.]jar$/,"",ver) }
      kind!="" && ver ~ /^[0-9][0-9A-Za-z.+-]*$/ && length(ver)<=64 { print "JLIB\t" app "\t" kind "\t" ver }'
}

bind_map=
if [ "$1" = apps ]; then
    java_ids=$(printf '%s\n' "$procs" | awk 'NF==3 && $1~/^[0-9]+$/ && $2=="java" && $3!~/^[ZX]/ {if(++n<=96)print $1;else {print "LIMIT";exit}}')
    jar_seen=' ';jar_count=0;lib_count=0;zip_tools=0
    if command -v unzip >/dev/null 2>&1 || [ -n "$(command -v python3 2>/dev/null || command -v python 2>/dev/null)" ]; then zip_tools=1;fi
    for jid in $java_ids; do
        if [ "$jid" = LIMIT ]; then printf 'WARN\tjava-limit\t-\n';break;fi
        app_record=$(java_name "$jid")
        if [ -n "$app_record" ]; then
            app=$(printf '%s\n' "$app_record" | cut -f 1)
            flag=$(printf '%s\n' "$app_record" | cut -f 2)
            jp=$(printf '%s\n' "$app_record" | cut -f 3)
            case "$flag" in -|standalone) ;; *) flag=-;; esac
            printf 'JAPP\t%s\t%s\n' "$app" "$flag"
            bind_map="$bind_map,$jid:JPORT:$app"
            case "$jp" in
                /*)
                    if [ -f "$jp" ] && [ -r "$jp" ]; then
                        jident=$(stat -Lc '%d:%i' "$jp" 2>/dev/null) || jident=
                        case "$jar_seen" in *" $jident "*) continue;; esac
                        if [ -z "$jident" ]; then continue;fi
                        if [ "$jar_count" -ge 32 ]; then printf 'WARN\tjar-inspect-limit\t-\n';continue;fi
                        jar_seen="$jar_seen$jident ";jar_count=$((jar_count+1))
                        if [ "$zip_tools" = 0 ]; then
                            printf 'WARN\tjar-tools\t-\n';continue
                        fi
                        jmver=$(jar_manifest_version "$jp")
                        [ -z "$jmver" ] || printf 'JMVER\t%s\t%s\n' "$app" "$jmver"
                        if [ "$lib_count" -lt 512 ]; then
                            jlibs=$(boot_lib_records "$jp" "$app")
                            if [ -n "$jlibs" ]; then
                                lc=$(printf '%s\n' "$jlibs" | wc -l | tr -d ' ')
                                if [ $((lib_count+lc)) -le 512 ]; then
                                    printf '%s\n' "$jlibs";lib_count=$((lib_count+lc))
                                else printf 'WARN\tjar-lib-limit\t-\n';fi
                            fi
                        else printf 'WARN\tjar-lib-limit\t-\n';fi
                    fi;;
            esac
        else
            printf 'WARN\tjava-app\t-\n'
        fi
    done
fi
nginx_build() {
    # Keep the full marker and prefer the distribution banner over core strings.
    head -c 33554432 "$1" 2>/dev/null | grep -aoEi '((nginx|openresty|tengine) version: )?(nginx|openresty|tengine)/[0-9]{1,4}([.][0-9]{1,4}){2,3}([^0-9A-Za-z_.]|$)' 2>/dev/null |
        awk '{m=tolower($0);s=m;sub(/^[^/]*\//,"",s);sub(/[^0-9.].*$/,"",s);
            tier=m~/ version: (openresty|tengine)\//?3:m~/^(nginx|openresty|tengine) version: /?2:m~/^(openresty|tengine)\//?1:0;
            if (v[tier]!="" && v[tier]!=s) conflict[tier]=1;v[tier]=s}
            END {for(i=3;i>=0;i--)if(v[i]!=""){if(!conflict[i])print v[i];exit}}'
}

nginx_unit() {
    printf '%s\n' "$units" | awk '$1=="nginx.service" && $2=="loaded" && $3=="active" && $4=="running" {ok=1} END{exit !ok}'
}
nginx_paths() {
    command -v nginx 2>/dev/null
    if nginx_unit; then
        # Extract only the executable path, never arguments or raw unit data.
        systemctl show -p ExecStart nginx.service 2>/dev/null |
            awk '/^ExecStart={ path=\// {sub(/^ExecStart={ path=/,"");sub(/ ;.*$/,"");print}'
    fi
    printf '%s\n' /usr/sbin/nginx /usr/local/sbin/nginx /usr/local/nginx/sbin/nginx \
        /usr/local/openresty/nginx/sbin/nginx /usr/bin/openresty /usr/local/tengine/sbin/nginx \
        /opt/nginx/sbin/nginx /opt/openresty/nginx/sbin/nginx /opt/tengine/sbin/nginx \
        /www/server/nginx/sbin/nginx /data/nginx/sbin/nginx /app/nginx/sbin/nginx
}

owner_package() {
    case "$1" in /*) ;; *) return 1;; esac
    case "$1" in *[!A-Za-z0-9_./+:-]*) return 1;; esac
    [ -f "$1" ] || return 1
    if command -v dpkg-query >/dev/null 2>&1; then
        owner=$(dpkg-query -S -- "$1" 2>/dev/null | awk -F ': ' -v path="$1" '$2==path && $1~/^[A-Za-z0-9][A-Za-z0-9.+:-]*$/ {if(v && v!=$1)conflict=1;v=$1} END {if(v && !conflict)print v}')
        [ -n "$owner" ] || return 1
        dpkg-query -W -f='${Package}\t${Version}\t${Status}\n' -- "$owner" 2>/dev/null | awk -F '\t' '$3 ~ /^(install|hold) ok installed$/ {print $1 "\t" $2}'
    elif command -v rpm >/dev/null 2>&1; then
        rpm -qf --qf '%{NAME}\t%{VERSION}-%{RELEASE}\n' -- "$1" 2>/dev/null
    fi | awk -F '\t' 'NF==2 && length($1)<=120 && length($2)<=100 && $1~/^[A-Za-z0-9][A-Za-z0-9.+_-]*$/ && $2~/^[A-Za-z0-9][A-Za-z0-9.+_~:-]*$/ {
        if(v && v!=$0)conflict=1;v=$0} END {if(v && !conflict)print v}'
}
emit_package() {
    [ -n "$2" ] && printf '%s\n' "$2" | awk -F '\t' -v tool="$1" '{printf "OWN\t%s\t%s\t%s\n",tool,$1,$2}'
}
postgres_package() {
    owner_package "$1" | awk -F '\t' '$1 ~ /^(postgresql[0-9]*-server|postgresql-[0-9]+([.][0-9]+)?)$/'
}
for pg in $pg_units; do
    pgpid=$(systemctl show -p MainPID "$pg.service" 2>/dev/null | awk -F = '$1=="MainPID" && $2~/^[1-9][0-9]*$/ {print $2;exit}')
    [ -n "$pgpid" ] || continue
    bind_map="$bind_map,$pgpid:PGPORT:$pg"
    pgexe=$(readlink "/proc/$pgpid/exe" 2>/dev/null)
    case "$pgexe" in
        /*/postgres|/*/postmaster)
            if [ "/proc/$pgpid/exe" -ef "$pgexe" ] 2>/dev/null; then
                pgpkg=$(postgres_package "$pgexe")
                if [ -n "$pgpkg" ]; then emit_package "$pg" "$pgpkg";continue;fi
            fi;;
    esac
    printf 'WARN\tpostgres-exe\t-\n'
done
if [ -z "$pg_units" ] && [ "$1" = apps ]; then
    pgids=$(printf '%s\n' "$procs" | awk '$1~/^[0-9]+$/ && $2~/^(postgres|postmaster)$/ && $3!~/^[ZX]/ {if(++n<=24)print $1;else {print "LIMIT";exit}}')
    pg_seen=' '
    for pgpid in $pgids; do
        if [ "$pgpid" = LIMIT ]; then printf 'WARN\tpostgres-process-limit\t-\n';break;fi
        pgexe=$(readlink "/proc/$pgpid/exe" 2>/dev/null)
        case "$pgexe" in
            /*/postgres|/*/postmaster)
                if [ "/proc/$pgpid/exe" -ef "$pgexe" ] 2>/dev/null; then
                    ident=$(stat -Lc '%d:%i' "/proc/$pgpid/exe" 2>/dev/null) || continue
                    case "$pg_seen" in *" $ident "*) continue;; esac
                    pg_seen="$pg_seen$ident "
                    pgpkg=$(postgres_package "$pgexe")
                    [ "$(stat -Lc '%d:%i' "/proc/$pgpid/exe" 2>/dev/null)" != "$ident" ] || emit_package postgresql "$pgpkg"
                fi;;
        esac
    done
fi
runtime_info() {
    tool=$1
    ids=$(printf '%s\n' "$procs" | awk -v tool="$tool" 'NF==3 && $2==tool && $1~/^[0-9]+$/ && $3!~/^[ZX]/ {print $1}')
    if [ "$tool" = nginx ] && nginx_unit; then
        master=$(systemctl show -p MainPID nginx.service 2>/dev/null | awk -F = '$1=="MainPID" && $2~/^[1-9][0-9]*$/ {print $2;exit}')
        [ -z "$master" ] || ids="$master $ids"
    fi
    [ -n "$ids" ] || return 0
    seen_files=' '; tries=0; images=0; partial=0; unreadable=0; no_banner=0
    for id in $ids; do
        tries=$((tries+1))
        if [ "$tries" -gt 96 ]; then partial=1;break;fi
        if [ "$tool" = java ]; then
            service=$(unit_for_pid "$id")
            [ -z "$service" ] || printf 'UNIT\tjava\t%s\n' "$service"
        fi
        link=/proc/$id/exe
        target=$(readlink "$link" 2>/dev/null) || { partial=1;unreadable=1;continue; }
        binary=${target%" (deleted)"}
        case "$tool:$binary" in java:/*/bin/java|nginx:/*/nginx|nginx:/*/openresty|nginx:/*/tengine) ;; *) partial=1;continue;; esac
        ident=$(stat -Lc '%d:%i' "$link" 2>/dev/null) || { partial=1;unreadable=1;continue; }
        case "$seen_files" in *" $ident "*) continue;; esac
        images=$((images+1)); if [ "$images" -gt 12 ]; then partial=1;break;fi
        if [ "$tool" = java ]; then
            visible="/proc/$id/root$target"
            if [ "$link" -ef "$target" ] 2>/dev/null; then visible=$target;fi
            [ "$link" -ef "$visible" ] 2>/dev/null || { partial=1;printf 'WARN\tjava-image\t-\n';continue; }
            home=${visible%/bin/java}
            version=$(java_release "$home/release")
            case "$home" in */jre) [ -n "$version" ] || version=$(java_release "${home%/jre}/release");; esac
            if [ -z "$version" ]; then
                printf 'WARN\tjava-release\t-\n'
                if [ "$visible" = "$target" ]; then
                    pkg=$(owner_package "$target" | awk -F '\t' '$1 ~ /^(java-[0-9]|openjdk-[0-9]|jdk[-0-9]|jre[-0-9]|temurin-[0-9]|zulu[0-9])/')
                    [ "$(stat -Lc '%d:%i' "$link" 2>/dev/null)" != "$ident" ] || emit_package java "$pkg"
                fi
                java_dir=${target%/bin/java};java_dir=${java_dir%/jre};java_dir=${java_dir##*/}
                [ "$(stat -Lc '%d:%i' "$link" 2>/dev/null)" != "$ident" ] ||
                    printf '%s\n' "$java_dir" | awk '/^(jdk|jre)-?1[.]8[.]0_[0-9]+(-[A-Za-z0-9_]+)?$/{sub(/^(jdk|jre)-?/,"");sub(/-.*/,"");if(length<=14)printf "DISK\tjava\t%s\n",$0}'
            fi
        else
            version=
            if [ -r "$link" ]; then
                version=$(nginx_build "$link")
                [ -n "$version" ] || no_banner=1
            elif [ -r "$target" ] && [ "$link" -ef "$target" ] 2>/dev/null; then
                version=$(nginx_build "$target")
                [ -n "$version" ] || no_banner=1
                [ "$link" -ef "$target" ] 2>/dev/null || version=
            else
                unreadable=1
            fi
            if [ -z "$version" ] && [ "$link" -ef "$target" ] 2>/dev/null; then
                pkg=$(owner_package "$target")
                [ "$(stat -Lc '%d:%i' "$link" 2>/dev/null)" != "$ident" ] || emit_package nginx "$pkg"
            fi
        fi
        seen_files="$seen_files$ident "
        if [ -z "$version" ] || [ "$(stat -Lc '%d:%i' "$link" 2>/dev/null)" != "$ident" ]; then partial=1;continue;fi
        if [ "$tool" = nginx ]; then nginx_has_version=1;fi
        printf '%s\n' "$version" | awk -v tool="$tool" 'length<=64 && /^[0-9][0-9A-Za-z.+_-]*$/ {printf "VER\t%s\t%s\n",tool,$0}'
    done
    if [ "$partial" = 1 ]; then printf 'WARN\t%s-meta\t-\n' "$tool"; fi
    if [ "$tool" = java ] && [ "$unreadable" = 1 ]; then printf 'WARN\tjava-exe\t-\n';fi
    if [ "$tool" = nginx ] && [ "${unreadable:-0}" = 1 ]; then printf 'WARN\tnginx-exe\t-\n';fi
    if [ "$tool" = nginx ] && [ "$no_banner" = 1 ]; then printf 'WARN\tnginx-banner\t-\n';fi
}
runtime_info java
nginx_has_version=0
runtime_info nginx

if [ "$nginx_has_version" = 0 ] && { printf '%s\n' "$procs" | awk '$2=="nginx" && $3!~/^[ZX]/ {found=1} END {exit !found}' || nginx_unit; }; then
    # Candidate on disk. A matching name is insufficient to identify the running image.
    nginx_paths |
      while IFS= read -r candidate; do
        case "$candidate" in /*/nginx|/*/openresty|/*/tengine) ;; *) continue;; esac
        [ -f "$candidate" ] && [ -r "$candidate" ] || continue
        disk_id=$(stat -Lc '%d:%i' "$candidate" 2>/dev/null) || continue
        case " $disk_seen " in *" $disk_id "*) continue;; esac
        disk_seen="$disk_seen $disk_id"
        disk_version=$(nginx_build "$candidate")
        [ -z "$disk_version" ] || printf 'DISK\tnginx\t%s\n' "$disk_version"
      done
fi

if [ "$1" = apps ] && [ -n "$procs" ]; then
    nat_seen=' ';nat_count=0;node_path_done=0
    for tool in redis-server mysqld mariadbd mongod memcached httpd apache2 haproxy caddy beam.smp node nodejs; do
        tids=$(printf '%s\n' "$procs" | awk -v t="$tool" '$2==t && $1~/^[0-9]+$/ && $3!~/^[ZX]/ {print $1}')
        for npid in $tids; do
            [ "$nat_count" -lt 48 ] || break
            np_exe=/proc/$npid/exe
            target=$(readlink "$np_exe" 2>/dev/null) || continue
            case "$tool" in node|nodejs) ;; *)
                case "$target" in /*/redis-server|/*/mysqld|/*/mariadbd|/*/mongod|/*/memcached|/*/httpd|/*/apache2|/*/haproxy|/*/caddy|/*/beam.smp) ;; *) continue;; esac;;
            esac
            case "$target" in *[!A-Za-z0-9_./+:-]*) continue;; esac
            nat_ident=$(stat -Lc '%d:%i' "$np_exe" 2>/dev/null) || continue
            case "$nat_seen" in *" $nat_ident "*) continue;; esac
            nat_seen="$nat_seen$nat_ident ";nat_count=$((nat_count+1))
            natpkg=$(owner_package "$target" 2>/dev/null)
            if [ -n "$natpkg" ]; then
                printf '%s\n' "$natpkg" | awk -F '\t' -v tool="$tool" '
                  NF==2 {
                    p=$1;v=$2;key="";
                    if(tool=="redis-server" && p~/^(redis|redis-server)$/)key="redis-server";
                    else if(tool=="mysqld" && p~/^(mysql-server|mysql-community-server)$/)key="mysql";
                    else if(tool=="mysqld" && p~/^(mariadb-server|MariaDB-server)$/)key="mariadb";
                    else if(tool=="mariadbd" && p~/^(mariadb-server|MariaDB-server)$/)key="mariadb";
                    else if(tool=="mongod" && p~/^(mongodb-org-server|mongodb-server|mongodb-server-core)$/)key="mongod";
                    else if(tool=="memcached" && p=="memcached")key="memcached";
                    else if((tool=="httpd"||tool=="apache2") && p~/^(httpd|apache2)$/)key="apache2";
                    else if(tool=="haproxy" && p=="haproxy")key="haproxy";
                    else if(tool=="caddy" && p=="caddy")key="caddy";
                    else if(tool=="beam.smp" && p=="rabbitmq-server")key="rabbitmq-server";
                    else if((tool=="node"||tool=="nodejs") && p~/^(nodejs|node)$/)key="node";
                    if(key!="" && v~/^[0-9A-Za-z][0-9A-Za-z.+_~:-]*$/ && length(v)<=100)printf "OWN\t%s\t%s\t%s\n",key,p,v
                  }'
            fi
            if [ "$node_path_done" = 0 ] && { [ "$tool" = node ] || [ "$tool" = nodejs ]; }; then
                # Directory clue from the running executable path (e.g. nvm). Only the numeric version is emitted.
                nv=$(printf '%s\n' "$target" | awk '
                  match($0, /\/\.?nvm\/versions\/node\/v[0-9]+\.[0-9]+\.[0-9]+(\/|$)/) { s=substr($0,RSTART,RLENGTH); sub(/^.*node\/v/,"",s); sub(/[^0-9.].*$/,"",s); print s; exit }
                  match($0, /\/node-v[0-9]+\.[0-9]+\.[0-9]+[^\/]*\/bin\//) { s=substr($0,RSTART,RLENGTH); sub(/^\/node-v/,"",s); sub(/[^0-9.].*$/,"",s); print s; exit }
                ')
                if [ -n "$nv" ] && printf '%s\n' "$nv" | awk '/^[0-9]+\.[0-9]+\.[0-9]+$/ && length($0)<=40 {ok=1} END{exit !ok}'; then
                    printf 'VER\tnode\t%s\n' "$nv";node_path_done=1
                fi
            fi
        done
    done
fi

if printf '%s\n' "$units" | awk '$1=="vm-agent.service" {found=1} END {exit !found}'; then
    meta=$(systemctl show -p MainPID -p SourcePath -p FragmentPath vm-agent.service 2>/dev/null)
    agent_pid=$(printf '%s\n' "$meta" | awk -F = '$1=="MainPID" && $2~/^[1-9][0-9]*$/ {print $2;exit}')
    agent_pkg=
    if [ -n "$agent_pid" ]; then
        agent_link=/proc/$agent_pid/exe
        agent_target=$(readlink "$agent_link" 2>/dev/null)
        agent_name=${agent_target##*/}
        case "$agent_name" in ''|sh|bash|dash|python*|perl*|ruby*|java|systemd|systemctl) ;;
            *) printf '%s\n' "$agent_name" | awk 'length<=64 && /^[A-Za-z0-9][A-Za-z0-9_.+-]*$/ {printf "AGENT\tvm-agent\t%s\n",$0}';;
        esac
        # A shell/interpreter or generic service wrapper is not the agent binary.
        case "$agent_target" in
            */vm-agent|*/vm-agentd|*/vmtoolsd|*/qemu-ga|*/waagent)
                if [ "$agent_link" -ef "$agent_target" ] 2>/dev/null; then
                    agent_ident=$(stat -Lc '%d:%i' "$agent_link" 2>/dev/null)
                    if [ -n "$agent_ident" ]; then
                        agent_pkg=$(owner_package "$agent_target")
                        [ "$(stat -Lc '%d:%i' "$agent_link" 2>/dev/null)" = "$agent_ident" ] || agent_pkg=
                    fi
                fi;;
        esac
    fi
    if [ -n "$agent_pkg" ]; then emit_package vm-agent "$agent_pkg"
    else
        agent_path=$(printf '%s\n' "$meta" | awk '/^SourcePath=/ {sub(/^SourcePath=/,"");if(length)print;exit}')
        [ -n "$agent_path" ] || agent_path=$(printf '%s\n' "$meta" | awk '/^FragmentPath=/ {sub(/^FragmentPath=/,"");if(length)print;exit}')
        unit_pkg=
        case "$agent_path" in
            /*/vm-agent|/*/vm-agent.service) unit_pkg=$(owner_package "$agent_path");;
        esac
        if [ -n "$unit_pkg" ]; then emit_package vm-agent-unit "$unit_pkg"
        else printf 'WARN\tvm-agent-meta\t-\n';fi
    fi
fi

# Only local bind information. One row per socket and visible owner, or a '-' owner.
# Require a numeric port and limit output even on unusually busy hosts.
socket_format() {
    awk -v mode="$1" -v bindings="$bind_map" '
    BEGIN {count_map=split(bindings,m,",");for(i=1;i<=count_map;i++)if(split(m[i],v,":")==3){kind[v[1]]=v[2];label[v[1]]=v[3]}}
    function emit(t,a,n,pid, p,k,s) {
        p=a;sub(/^.*:/,"",p);sub(/:[^:]*$/,"",a);sub(/^\[/,"",a);sub(/\]/,"",a);
        if (length(a)==0 || length(a)>100 || a !~ /^[A-Za-z0-9.*:%_@-]+$/ || p !~ /^[0-9]+$/ || p+0<1 || p+0>65535) {invalid=1;return};
        if(n !~ /^[A-Za-z0-9_.@+-]+$/ || length(n)>64)n="-";
        if (!seen[t,a,p,n]++) {if(++count>8192) {print "WARN\tsockets-limit\t-";exit}; printf "SOCK\t%s\t%d\t%s\t%s\n",t,p+0,a,n}
        k=kind[pid];s=label[pid];
        if ((k=="JPORT" && n=="java" || k=="PGPORT" && n~/^(postgres|postmaster)$/) && !appseen[k,s,t,p]++) {
            if(++appcount>8192){print "WARN\tsockets-limit\t-";exit};printf "%s\t%s\t%s\t%d\n",k,s,t,p+0
        }
    }
    mode=="ss" && (($1=="tcp" && $2=="LISTEN") || ($1=="udp" && $2=="UNCONN")) {
        s=$0;found=0; if (sub(/^.*users:\(/,"",s)) while(match(s,/\("[^"()]+",(pid=)?[0-9]+,/)) {
            name=substr(s,RSTART+2,RLENGTH-2);s=substr(s,RSTART+RLENGTH);pid=name;sub(/^[^"]+",(pid=)?/,"",pid);sub(/,.*$/,"",pid);sub(/".*/,"",name);emit($1,$5,name,pid);found=1;
        }
        if(!found) emit($1,$5,"-"); next
    }
    mode=="netstat" && (($1 ~ /^tcp6?$/ && $6=="LISTEN") || ($1 ~ /^udp6?$/ && $5 ~ /:\*$/ && $6!="ESTABLISHED" && $6!="ESTAB")) {
        n=$($1~/^tcp/?7:6);pid=""; if(n !~ /^[0-9]+\//)n="-"; else {pid=n;sub(/\/.*/,"",pid);sub(/^[0-9]+\//,"",n);sub(/:$/,"",n)};
        if ($4 ~ /:[0-9]+$/) {a=$4;if($1 ~ /6$/ && a ~ /^:::[0-9]+$/)sub(/^:::/,"[::]:",a);emit(substr($1,1,3),a,n,pid)}
    }
    END {if(invalid)print "WARN\tsockets-format\t-"}'
}
if sockets=$(ss -lntup 2>/dev/null) && printf '%s\n' "$sockets" | awk '$1=="Netid" && $2=="State" || $1=="tcp" || $1=="udp" {ok=1} END{exit !ok}'; then
    printf 'SOCKSRC\tss\t-\n'
    printf '%s\n' "$sockets" | socket_format ss
elif sockets=$(netstat -lntup 2>/dev/null) && printf '%s\n' "$sockets" | awk '$1=="Proto" || $1~/^(tcp|udp)6?$/ {ok=1} END{exit !ok}'; then
    printf 'SOCKSRC\tnetstat\t-\n'
    printf '%s\n' "$sockets" | socket_format netstat
else
    # Fallback to the kernel local tables when both tools are missing. No ownership inferred.
    order=$(printf '\001\000' | od -An -tu2 2>/dev/null | tr -d '[:space:]')
    if [ -r /proc/net/tcp ] && [ -r /proc/net/udp ] && { [ "$order" = 1 ] || [ "$order" = 256 ]; }; then
        printf 'SOCKSRC\tproc\t-\n'
        for table in tcp udp tcp6 udp6; do
            file=/proc/net/$table
            if [ ! -r "$file" ]; then
                if [ "$table" = tcp ] || [ "$table" = udp ] || [ -e "$file" ]; then printf 'WARN\tsockets-format\t-\n';fi
                continue
            fi
            awk -v t="$table" -v reverse="$order" '
              function d(h, i,n) {n=0;h=toupper(h);for(i=1;i<=length(h);i++)n=n*16+index("0123456789ABCDEF",substr(h,i,1))-1;return n}
              function swap(h){return substr(h,7,2) substr(h,5,2) substr(h,3,2) substr(h,1,2)}
              NR==1 {if($2!="local_address")bad=1;next}
              ($4=="0A" && t~/^tcp/) || ($4=="07" && t~/^udp/ && $3~/^0+:0000$/) {
                split($2,v,":"); h=v[1]; p=d(v[2]); a="";
                if(h!~/^[[:xdigit:]]+$/ || (length(h)!=8 && length(h)!=32) || length(v[2])!=4 || v[2]!~/^[[:xdigit:]]+$/ || p<1 || p>65535){bad=1;next}
                if(reverse==1){r="";for(k=1;k<=length(h);k+=8)r=r swap(substr(h,k,8));h=r}
                if(length(h)==8){for(k=1;k<=8;k+=2)a=a (k==1?"":".") d(substr(h,k,2))}
                else if(h~/^0+$/)a="::";
                else if(h~/^0+1$/)a="::1";
                else {for(k=1;k<=32;k+=4)a=a (k==1?"":":") tolower(substr(h,k,4))}
                if(!seen[p,a]++){if(++count>2048){print "WARN\tsockets-limit\t-";exit};printf "SOCK\t%s\t%d\t%s\t-\n",substr(t,1,3),p,a}
              } END {if(NR==0 || bad)print "WARN\tsockets-format\t-"}' "$file" 2>/dev/null || printf 'WARN\tsockets-format\t-\n'
        done
    else printf 'WARN\tsockets\t-\n';fi
fi
set -- redis redis-server redis-sentinel rabbitmq-server kafka confluent-kafka mysql-server mysql-community-server mariadb-server MariaDB-server nginx nginx-core nginx-full nginx-light nginx-extras openresty tengine httpd apache2 memcached haproxy mongodb-org-server docker-ce docker.io containerd.io containerd postfix net-snmp snmpd chrony openssh-server audit auditd cronie cron rsyslog tuned irqbalance rpcbind gssproxy polkit dbus lvm2 systemd caddy
set -- "$@" filebeat fluent-bit postgresql-server zookeeper nodejs
pgargs=$(printf '%s\n' "$pg_units" | awk 'sub(/^postgresql[-@]/,""){sub(/-.*/,"");if(length<=10 && !seen[$0]++){print "postgresql-"$0;gsub(/[.]/,"");print "postgresql"$0"-server"}}')
set -- "$@" $pgargs
if command -v dpkg-query >/dev/null 2>&1; then
    dpkg-query -W -f='PKG\t${Package}\t${Version}\t${Status}\n' "$@" 2>/dev/null | awk -F '\t' '$4 ~ /^(install|hold) ok installed$/ {printf "PKG\t%s\t%s\n",$2,$3}'
elif command -v rpm >/dev/null 2>&1; then
    rpm -q --qf 'PKG\t%{NAME}\t%{VERSION}-%{RELEASE}\n' "$@" 2>/dev/null | awk -F '\t' '$1=="PKG"'
else
    printf 'WARN\tpackages\t-\n'
fi
printf 'END\n'
