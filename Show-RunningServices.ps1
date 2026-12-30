# Show-RunningServices.ps1
# 仅在 PowerShell 屏幕输出，不在目标服务器写入任何文件。
# 1) $EnableExternalVersionProbe = $false（默认）：只读模式，只读文件版本 / JAR 清单 / JDK release 文件 / dotnet 运行时目录，不启动被检测程序。
# 2) $EnableExternalVersionProbe = $true：额外执行 java -version、docker version/ps、redis-server --version 等外部命令（统一超时保护）。
param([string[]]$AdditionalServiceNames = @())

$EnableExternalVersionProbe = $false
$ExternalCommandTimeoutMs = 3000
$IncludeUnmatchedJava = $false   # 改为 $true 可列出未能归类的 Java 应用

$script:AppPathCache = @{}
$script:JarCache = @{}
$script:JavaVerCache = @{}
$script:PortQueryFailed = $false

# ---------------- 基础工具 ----------------

function Get-ExePath([string]$pn) {
    if ([string]::IsNullOrWhiteSpace($pn)) { return '' }
    $p = [Environment]::ExpandEnvironmentVariables($pn)
    if ($p.StartsWith('"')) { $i = $p.IndexOf('"', 1); if ($i -gt 1) { return $p.Substring(1, $i - 1) } }
    if ($p -match '^([^"]+?\.exe)') { return $Matches[1].Trim() }
    return ($p -split '\s+')[0]
}

# 用 Get-Command -CommandType Application 解析 PATH 中的裸命令（docker/dotnet/java），返回真实 .Path
function Resolve-AppPath([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return '' }
    if ($script:AppPathCache.ContainsKey($name)) { return $script:AppPathCache[$name] }
    $full = ''
    try {
        if (Test-Path -LiteralPath $name -PathType Leaf -ErrorAction SilentlyContinue) {
            $full = (Get-Item -LiteralPath $name -ErrorAction Stop).FullName
        } else {
            $cmd = Get-Command -Name $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($cmd -and $cmd.Path -and (Test-Path -LiteralPath $cmd.Path -PathType Leaf -ErrorAction SilentlyContinue)) { $full = $cmd.Path }
        }
    } catch {}
    $script:AppPathCache[$name] = $full
    return $full
}

# 外部命令安全执行：解析真实路径、异步并行读 stdout/stderr 防管道缓冲死锁、统一超时、finally 释放进程
function Get-SafeOut([string]$exe, [string]$arg, [int]$timeoutMs = $script:ExternalCommandTimeoutMs) {
    $resolved = Resolve-AppPath $exe
    if (-not $resolved) { return '' }
    if ($timeoutMs -le 0) { $timeoutMs = 3000 }
    $pr = $null
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $resolved
        $psi.Arguments = $arg
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $pr = [System.Diagnostics.Process]::Start($psi)
        $outTask = $pr.StandardOutput.ReadToEndAsync()
        $errTask = $pr.StandardError.ReadToEndAsync()
        if (-not $pr.WaitForExit($timeoutMs)) {
            try { $pr.Kill() } catch {}
            return ''
        }
        try { [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($outTask, $errTask), 2000) | Out-Null } catch {}
        return (($outTask.Result + "`n" + $errTask.Result) -replace "`r", '').Trim()
    } catch {
        return ''
    } finally {
        if ($null -ne $pr) { $pr.Dispose() }
    }
}

# 严格判断完整路径（盘符绝对路径或 UNC），避免把别的进程 CWD 下的相对路径当本机路径去读
function Test-FullPath([string]$p) {
    if ([string]::IsNullOrWhiteSpace($p)) { return $false }
    return ($p -match '^[A-Za-z]:[\\/]' -or $p.StartsWith('\\'))
}

function Resolve-JarFullPath([string]$rawJar) {
    if ([string]::IsNullOrWhiteSpace($rawJar)) { return '' }
    $j = [Environment]::ExpandEnvironmentVariables($rawJar.Trim('"').Trim())
    if (-not (Test-FullPath $j)) { return '' }
    if (Test-Path -LiteralPath $j -PathType Leaf -ErrorAction SilentlyContinue) {
        return (Get-Item -LiteralPath $j -ErrorAction SilentlyContinue).FullName
    }
    return ''
}

# JAR 清单 + 内嵌 Tomcat 版本读取（按完整路径缓存，Zip/Stream 在 finally 中释放）
function Read-JarInfo([string]$jarFullPath) {
    $r = [PSCustomObject]@{ Title = ''; Ver = ''; SB = ''; EmbedTomcat = '' }
    if (-not $jarFullPath -or -not (Test-FullPath $jarFullPath)) { return $r }
    if ($script:JarCache.ContainsKey($jarFullPath)) { return $script:JarCache[$jarFullPath] }
    $z = $null
    $sr = $null
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop
        $z = [System.IO.Compression.ZipFile]::OpenRead($jarFullPath)
        $e = $z.GetEntry('META-INF/MANIFEST.MF')
        if ($e) {
            $sr = New-Object System.IO.StreamReader($e.Open())
            $raw = $sr.ReadToEnd()
            # 展开 MANIFEST 72 字节换行续行（续行以单个空格开头）
            $t = ($raw -replace "\r?\n ", '') -replace "`r", ''
            if ($t -match '(?m)^Implementation-Title:\s*(.+)$') { $r.Title = $Matches[1].Trim() }
            if ($t -match '(?m)^Implementation-Version:\s*(\S+)') { $r.Ver = $Matches[1] }
            if ($t -match '(?m)^Spring-Boot-Version:\s*(\S+)') { $r.SB = $Matches[1] }
        }
        $tc = $z.Entries | Where-Object { $_.FullName -match '(^|/)(BOOT-INF|WEB-INF)/lib/tomcat-embed-core-[^/]+\.jar$' } | Select-Object -First 1
        if ($tc -and $tc.Name -match 'tomcat-embed-core-(.+)\.jar$') { $r.EmbedTomcat = $Matches[1] }
    } catch {
    } finally {
        if ($null -ne $sr) { $sr.Dispose() }
        if ($null -ne $z) { $z.Dispose() }
    }
    $script:JarCache[$jarFullPath] = $r
    return $r
}

# JDK 版本（按 java.exe 完整路径缓存）。默认只读：优先读 JDK release 文件，再退到 java.exe 文件版本；仅在开启外部探测时跑 java -version
function Get-JavaVer([string]$javaExe) {
    if ([string]::IsNullOrWhiteSpace($javaExe) -or $javaExe -notmatch '(?i)java(w)?\.exe$') { return '' }
    $resolved = Resolve-AppPath $javaExe
    if (-not $resolved) { return '' }
    if ($script:JavaVerCache.ContainsKey($resolved)) { return $script:JavaVerCache[$resolved] }
    $ver = ''
    if ($script:EnableExternalVersionProbe) {
        $o = Get-SafeOut $resolved '-version' $script:ExternalCommandTimeoutMs
        if ($o -match 'version "([^"]+)"') { $ver = $Matches[1] }
    }
    if (-not $ver) {
        $binDir = Split-Path $resolved -Parent
        $releaseCandidates = @((Join-Path $binDir 'release'), (Join-Path (Split-Path $binDir -Parent) 'release'))
        foreach ($rel in $releaseCandidates) {
            try {
                if (Test-Path -LiteralPath $rel -PathType Leaf -ErrorAction SilentlyContinue) {
                    $txt = [IO.File]::ReadAllText($rel)
                    if ($txt -match 'JAVA_VERSION="?([^"\r\n]+)"?') { $ver = $Matches[1].Trim(); break }
                }
            } catch {}
        }
    }
    if (-not $ver) {
        try {
            $vi = (Get-Item -LiteralPath $resolved -ErrorAction Stop).VersionInfo
            $ver = $(if ($vi.ProductVersion) { $vi.ProductVersion } else { $vi.FileVersion })
        } catch {}
    }
    $script:JavaVerCache[$resolved] = $ver
    return $ver
}

# IIS bindingInformation 解析：只取 http/https，从字符串尾部解析端口，兼容 [::1]:8443:example.test
function ConvertFrom-IisBinding([string]$protocol, [string]$bindingInfo) {
    if (@('http', 'https') -notcontains $protocol) { return $null }
    if ($bindingInfo -match ':(\d+):[^:]*$') {
        [int]$port = 0
        if ([int]::TryParse($Matches[1], [ref]$port) -and $port -ge 1 -and $port -le 65535) { return $port }
    }
    return $null
}

# ---------------- 分类与版本规则 ----------------

# 强字段：服务名、显示名、EXE 名（不含扩展名）、JAR 文件名（不含目录路径）、IIS 站点名/应用池名
function Get-JarNamesInCmd([string]$cmd) {
    $names = @()
    if ($cmd) {
        foreach ($m in [regex]::Matches($cmd, '([A-Za-z0-9_.-]+\.jar)')) { $names += $m.Groups[1].Value }
    }
    return ($names -join ' ')
}

function Get-JarArg([string]$cmd) {
    if ($cmd -match '-jar\s+(?:"([^"]+\.jar)"|([^\s"]+\.jar))') {
        return $(if ($Matches[1]) { $Matches[1] } else { $Matches[2] })
    }
    return ''
}

function Match-Category([string]$strongNames, [string]$contextText, [bool]$isJava) {
    $p = $strongNames.ToLowerInvariant()
    $c = $(if ($contextText) { $contextText.ToLowerInvariant() } else { '' })

    # ---- 第一遍：只按强字段精确/词边界匹配 ----
    if ($p -match '(^|[^a-z0-9])redis([_.-]|[^a-z0-9]|$)') { return 'Redis缓存' }
    if ($p -match 'mysqld|mysql|mariadb') { return '数据库(MySQL)' }
    if ($p -match 'sqlservr|mssqlserver') { return '数据库(SQLServer)' }
    if ($p -match 'postgres|pgsql') { return '数据库(PostgreSQL)' }
    if ($p -match 'tnslsnr|oracle') { return '数据库(Oracle)' }
    if ($p -match 'mongod|mongodb') { return '数据库(MongoDB)' }
    if ($p -match '(^|[^a-z0-9])spark([^a-z0-9]|$)') { return 'Spark大数据' }
    if ($p -match 'elasticsearch') { return 'ELK-Elasticsearch' }
    if ($p -match 'logstash') { return 'ELK-Logstash' }
    if ($p -match 'kibana') { return 'ELK-Kibana' }
    if ($p -match 'rabbitmq') { return 'MQ(RabbitMQ)' }
    if ($p -match 'kafka') { return 'MQ(Kafka)' }
    if ($p -match 'rocketmq|mqnamesrv|mqbroker') { return 'MQ(RocketMQ)' }
    if ($p -match 'activemq') { return 'MQ(ActiveMQ)' }
    if ($p -match 'nacos') { return 'Nacos注册配置中心' }
    if ($p -match 'zookeeper') { return 'ZooKeeper协调服务' }
    if ($p -match 'consul') { return 'Consul注册中心' }
    if ($p -match 'openapi') { return 'OpenApi' }
    if ($p -match '(^|[^a-z0-9])dash([^a-z0-9]|$)') { return 'Dash' }
    if ($p -match 'webapi|web-api|web_api') { return 'WebApi' }
    if ($p -match '(^|[^a-z0-9])h5([^a-z0-9]|$)') { return 'H5应用' }

    # ---- 第二遍：上下文/目录/宽泛命名仅降级为“待确认”，不当确定业务 ----
    if ($p -match 'dash' -or $c -match 'dash') { return 'Dash(待确认)' }
    if ($c -match '(^|[\\/_.\-\s])h5([\\/_.\-\s]|$)') { return 'H5应用(待确认)' }
    if ($c -match 'openapi') { return 'OpenApi(待确认)' }
    if ($c -match 'webapi') { return 'WebApi(待确认)' }
    if ($c -match 'rabbitmq|-s\s+rabbit\b') { return 'MQ(RabbitMQ)(待确认)' }
    if ($script:IncludeUnmatchedJava -and $isJava) { return 'Java应用(待确认)' }
    return ''
}

function Get-Versions([string]$cat, [string]$exe, [string]$cmd, [string]$text) {
    $v = ''; $sub = ''; $label = ''
    $rawJar = Get-JarArg $cmd
    if ($rawJar) {
        $label = Split-Path ($rawJar -replace '/', '\') -Leaf
        $jarFull = Resolve-JarFullPath $rawJar
        if (-not $jarFull) {
            # 相对路径（或无法确认文件存在）：绝不拿当前 PowerShell 工作目录去猜，版本留为未知
            return @('未知(相对JAR路径或未找到文件)', '', $label)
        }
        $m = Read-JarInfo $jarFull
        if ($m.SB) { $v = 'SpringBoot ' + $m.SB }
        if ($m.Ver -and $m.Ver -notmatch 'SNAPSHOT') { $sub = $m.Ver } elseif ($m.Title) { $sub = $m.Title }
        $jv = Get-JavaVer $exe
        if ($jv) { $v = ($v + ' JDK ' + $jv).Trim() }
        if (-not $v -and -not $sub) { $v = '未知' }
        return @($v, $sub, $label)
    }

    $pats = @(
        'elasticsearch-([0-9]+\.[0-9]+(?:\.[0-9]+)?)',
        'spark-core_[^/\\\s-]+-([0-9]+\.[0-9]+(?:\.[0-9]+)?)\.jar',
        'kafka_[^/\\\s-]+-([0-9]+\.[0-9]+(?:\.[0-9]+)?)\.jar',
        'logstash-core-([0-9]+\.[0-9]+(?:\.[0-9]+)?)\.jar',
        'kibana-([0-9]+\.[0-9]+(?:\.[0-9]+)?)',
        'zookeeper-([0-9]+\.[0-9]+\.[0-9]+)\.jar',
        'nacos-server-([0-9]+\.[0-9]+\.[0-9]+)\.jar'
    )
    foreach ($pt in $pats) { if ($text -match $pt) { $v = $Matches[1]; break } }

    if (-not $v -and $exe -and $exe -notmatch '(?i)java(w)?\.exe$') {
        $fullExe = Resolve-AppPath $exe
        if ($fullExe) {
            try {
                $vi = (Get-Item -LiteralPath $fullExe -ErrorAction Stop).VersionInfo
                $v = $vi.FileVersion; if (-not $v) { $v = $vi.ProductVersion }
            } catch {}
        }
    }
    # 外部命令探测仅在显式开启后执行，且全部走带超时/并行读取的 Get-SafeOut
    if (-not $v -and $script:EnableExternalVersionProbe) {
        if ($cat -eq 'Redis缓存') { if ((Get-SafeOut $exe '--version' $script:ExternalCommandTimeoutMs) -match 'v=([0-9.]+)') { $v = $Matches[1] } }
        elseif ($cat -like '数据库(MySQL)') { if ((Get-SafeOut $exe '--version' $script:ExternalCommandTimeoutMs) -match 'Ver\s+([0-9.]+)') { $v = $Matches[1] } }
        elseif ($cat -eq 'Consul注册中心') { if ((Get-SafeOut $exe 'version' $script:ExternalCommandTimeoutMs) -match 'v([0-9.]+)') { $v = $Matches[1] } }
    }
    if (-not $v) { $v = '未知' }
    return @($v, $sub, $label)
}

function Get-TomcatInfo([string]$cmd, [string]$svcExe) {
    $ch = ''
    if ($cmd -match '-Dcatalina\.home=(?:"([^"]+)"|(\S+))') { $ch = $(if ($Matches[1]) { $Matches[1] } else { $Matches[2] }) }
    if (-not $ch -and $svcExe -and $svcExe -match '(?i)tomcat\d*\.exe$') {
        $parent = Split-Path $svcExe -Parent
        if ((Split-Path $parent -Leaf) -ieq 'bin') { $ch = Split-Path $parent -Parent }
    }
    if ($ch) {
        $cy = Get-ChildItem -LiteralPath (Join-Path $ch 'lib') -Filter 'tomcat-coyote-*.jar' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cy -and $cy.Name -match 'tomcat-coyote-(.+)\.jar$') { return @($Matches[1], $ch) }
    }
    return @('', $ch)
}

# ---------------- 主流程（try/catch/finally 保证右键运行不闪退） ----------------

# 判断是否为独立窗口启动（右键「使用 PowerShell 运行」走 -Command "& '脚本'"，不是 -File）
# 只有从文件启动且进程命令行是 -File 或 -Command 调用本脚本时才暂停等回车；手动粘贴或窗口内 & 调用不暂停
$isStandaloneFileRun = $false
try {
    $cmdArgs = [Environment]::GetCommandLineArgs()
    $scriptPath = $MyInvocation.MyCommand.Path
    if ($scriptPath -and $cmdArgs) {
        $cmdText = ($cmdArgs -join ' ')
        $leaf = Split-Path $scriptPath -Leaf
        for ($i = 0; $i -lt $cmdArgs.Count - 1; $i++) {
            if (@('-File', '-f') -contains $cmdArgs[$i]) {
                $argTarget = $cmdArgs[$i + 1].Trim('"')
                if ($argTarget -ieq $scriptPath -or $argTarget -ieq $leaf -or $argTarget.EndsWith('\' + $leaf, [StringComparison]::OrdinalIgnoreCase)) {
                    $isStandaloneFileRun = $true; break
                }
            }
        }
        if (-not $isStandaloneFileRun -and $cmdText.IndexOf('-Command', [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            # 右键「使用 PowerShell 运行」一定是 explorer.exe 拉起新的 powershell.exe；排除外层工具脚本里仅含路径字符串的误命中
            $me = Get-CimInstance Win32_Process -Filter "ProcessId=$PID" -ErrorAction SilentlyContinue
            $parent = if ($me) { Get-CimInstance Win32_Process -Filter "ProcessId=$($me.ParentProcessId)" -ErrorAction SilentlyContinue } else { $null }
            if ($parent -and $parent.Name -ieq 'explorer.exe') {
                if ($cmdText.IndexOf($scriptPath, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $cmdText.IndexOf($leaf, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $isStandaloneFileRun = $true
                }
            }
        }
    }
} catch {}

try {
    $procs = @{}
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | ForEach-Object { $procs[[int]$_.ProcessId] = $_ }

    # 端口只按 PID 严格归属；整数存储、数值排序；区分「无TCP监听」和「采集失败」
    $portsMap = @{}
    $script:PortQueryFailed = $false
    try {
        $listenConns = @(Get-NetTCPConnection -State Listen -ErrorAction Stop)
        foreach ($c in $listenConns) {
            $k = [int]$c.OwningProcess
            if (-not $portsMap.ContainsKey($k)) { $portsMap[$k] = New-Object 'System.Collections.Generic.List[int]' }
            $portsMap[$k].Add([int]$c.LocalPort)
        }
    } catch {
        $script:PortQueryFailed = $true
    }

    function Merge-Ports([int]$pidNum) {
        if ($script:PortQueryFailed) { return '采集失败' }
        if ($pidNum -le 0) { return '无TCP监听' }
        if ($portsMap.ContainsKey($pidNum) -and $portsMap[$pidNum].Count -gt 0) {
            return (($portsMap[$pidNum] | Sort-Object -Unique) -join ', ')
        }
        return '无TCP监听'
    }
    function Ports-FromPids($pidList) {
        if ($script:PortQueryFailed) { return '采集失败' }
        $all = New-Object 'System.Collections.Generic.List[int]'
        foreach ($x in $pidList) {
            $px = [int]$x
            if ($portsMap.ContainsKey($px)) { foreach ($pt in $portsMap[$px]) { $all.Add([int]$pt) } }
        }
        if ($all.Count -gt 0) { return (($all | Sort-Object -Unique) -join ', ') }
        return '无TCP监听'
    }
    function Format-Ver($sv) {
        $s = ($sv[0] + $(if ($sv[1] -and $sv[1] -ne $sv[0]) { ' / ' + $sv[1] } else { '' })).Trim(' ', '/')
        if (-not $s) { $s = '未知' }
        return $s
    }

    $runningServices = @(Get-CimInstance Win32_Service -Filter "State='Running'" -ErrorAction SilentlyContinue)
    $ndpObj = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue
    $ndp = $ndpObj.Version
    $rel = 0; if ($ndpObj.Release) { $rel = [int]$ndpObj.Release }
    $ndpLabel = if ($rel -ge 533320) { '.NET Framework 4.8.1' } elseif ($rel -ge 528040) { '.NET Framework 4.8' } elseif ($rel -ge 461808) { '.NET Framework 4.7.2' } elseif ($rel -gt 0) { '.NET Framework 4.x' } else { '.NET Framework' }

    $biz = New-Object System.Collections.Generic.List[object]
    $envRows = New-Object System.Collections.Generic.List[object]
    $usedPids = @{}

    # A. 运行中的 Windows 服务（只查询一次 $runningServices）
    $matchedSvc = @{}
    foreach ($s in $runningServices) {
        $svcPid = [int]$s.ProcessId
        $pr = $procs[$svcPid]
        $exe = Get-ExePath $s.PathName
        $cmd = if ($pr -and $pr.CommandLine) { $pr.CommandLine } else { $s.PathName }
        $exeName = [IO.Path]::GetFileNameWithoutExtension($exe)
        $isJava = ($exe -match '(?i)java(w)?\.exe$') -or ($pr -and $pr.Name -match '(?i)^java')
        $strong = "$($s.Name) $($s.DisplayName) $exeName " + (Get-JarNamesInCmd $cmd)
        $cat = Match-Category $strong ($s.PathName + ' ' + $cmd) ([bool]$isJava)
        if ($cat) {
            $sv = Get-Versions $cat $exe $cmd ($s.PathName + ' ' + $cmd)
            $label = $sv[2]; if (-not $label) { $label = $s.Name }
            $biz.Add([PSCustomObject]@{ 服务名称 = $cat; 版本号 = (Format-Ver $sv); 端口号 = (Merge-Ports $svcPid) })
            $usedPids[$svcPid] = $true
            $matchedSvc[$s.Name] = $true
        }
        # 独立 Tomcat 服务也复用同一批 $runningServices
        if ("$($s.Name) $($s.DisplayName) $($s.PathName)" -match '(?i)tomcat|catalina') {
            $tv = Get-TomcatInfo $cmd $exe
            $tag = if ($tv[1]) { Split-Path $tv[1] -Leaf } else { $s.Name }
            $envRows.Add([PSCustomObject]@{ 服务名称 = 'Tomcat(独立)'; 版本号 = $(if ($tv[0]) { $tv[0] } else { '未知' }); 端口号 = (Merge-Ports $svcPid) })
            $usedPids[$svcPid] = $true
            $matchedSvc[$s.Name] = $true
        }
    }

    # A2. 用户指定的 Windows 服务名，支持 PowerShell 通配符。
    $thirdParty = New-Object System.Collections.Generic.List[object]
    foreach ($s in $runningServices) {
        if ($matchedSvc.ContainsKey($s.Name)) { continue }
        if (-not ($AdditionalServiceNames | Where-Object { $_ -and $s.Name -like $_ })) { continue }
        $svcPid = [int]$s.ProcessId
        if ($svcPid -le 0) { continue }
        $exe = Get-ExePath $s.PathName
        if (-not $exe) { continue }
        if ($exe -match '(?i)svchost\.exe$') { continue }
        $winDir = $env:windir.ToLowerInvariant() + '\'
        if ($exe.ToLowerInvariant().StartsWith($winDir)) {
            $comp = ''; try { if (Test-Path -LiteralPath $exe) { $comp = (Get-Item -LiteralPath $exe).VersionInfo.CompanyName } } catch {}
            if (-not $comp -or $comp -match '(?i)microsoft') { continue }
        }
        # 追踪 NSSM / WinSW / cmd 等包装链，找到真正干活的子进程（最多往下找 4 层）
        $targetPid = $svcPid
        $tExe = $exe
        $pr0 = $procs[$svcPid]
        $tCmd = if ($pr0 -and $pr0.CommandLine) { $pr0.CommandLine } else { $s.PathName }
        $curPid = $svcPid
        $seenPid = @{}
        for ($d = 0; $d -lt 4; $d++) {
            if ($seenPid.ContainsKey($curPid)) { break }
            $seenPid[$curPid] = $true
            $curProc = $procs[$curPid]
            if (-not $curProc) { break }
            $isWrap = ($curPid -eq $svcPid -and ($s.PathName -match '(?i)nssm|winsw|srvany' -or $curProc.CommandLine -match '(?i)nssm|winsw')) -or ($curProc.Name -match '(?i)^(cmd|powershell)\.exe$')
            if (-not $isWrap -and $d -eq 0) { break }
            $kids = @($procs.Values | Where-Object { [int]$_.ParentProcessId -eq $curPid -and $_.Name -notmatch '(?i)^(conhost|csrss|svchost)\.exe$' })
            if ($kids.Count -eq 0) { break }
            $nxt = $kids | Where-Object { $_.Name -match '(?i)^(java|javaw|node|dotnet)\.exe$' } | Select-Object -First 1
            if (-not $nxt) { $nxt = $kids[0] }
            $curPid = [int]$nxt.ProcessId
            $tExe = $nxt.ExecutablePath; if (-not $tExe) { $tExe = (Get-ExePath $nxt.CommandLine) }
            $tCmd = $nxt.CommandLine
            $targetPid = $curPid
        }
        $tIsJava = ($tExe -match '(?i)java(w)?\.exe$') -or ($tCmd -match '(?i)\.jar')
        $sv = Get-Versions '' $tExe $tCmd ($tExe + ' ' + $tCmd)
        $verStr = Format-Ver $sv
        $ports = Merge-Ports $targetPid
        if ($ports -eq '无TCP监听' -and $targetPid -ne $svcPid) {
            $sp = Merge-Ports $svcPid
            if ($sp -ne '无TCP监听') { $ports = $sp }
        }
        $nameLabel = $s.Name
        $thirdParty.Add([PSCustomObject]@{ 服务名称 = $nameLabel; 版本号 = $(if ($verStr) { $verStr } else { '未知' }); 端口号 = $ports })
        $usedPids[$targetPid] = $true
    }

    # B. 独立非服务进程：只按 PID 去重（$usedPids），绝不因 exe 路径相同而跳过其他实例
    foreach ($p in $procs.Values) {
        $pidN = [int]$p.ProcessId
        if ($usedPids.ContainsKey($pidN)) { continue }
        if ($p.Name -notmatch '(?i)^(java|javaw|node|dotnet|python|pythonw|erl|beam\.smp|consul)\.exe$' -and $p.Name -notmatch '(?i)redis|mysqld|postgres|mongod|sqlservr') { continue }
        if ($p.ExecutablePath -match '(?i)^[a-z]:\\windows\\' -and $p.Name -notmatch '(?i)java|node|dotnet') { continue }
        $cmd = $p.CommandLine
        $isJava = $p.Name -match '(?i)^java'
        $exeName = [IO.Path]::GetFileNameWithoutExtension($p.Name)
        $strong = "$exeName " + (Get-JarNamesInCmd $cmd)
        $cat = Match-Category $strong ($p.ExecutablePath + ' ' + $cmd) ([bool]$isJava)
        if ($cat) {
            $sv = Get-Versions $cat $p.ExecutablePath $cmd ($p.ExecutablePath + ' ' + $cmd)
            $label = $sv[2]
            if (-not $label -and $p.Name -match '(?i)^node' -and $cmd -match '([^"\\/\s]+\.js)') { $label = $Matches[1] }
            if (-not $label) { $label = $p.Name }
            $biz.Add([PSCustomObject]@{ 服务名称 = $cat; 版本号 = (Format-Ver $sv); 端口号 = (Merge-Ports $pidN) })
        }
        $usedPids[$pidN] = $true
    }

    # C. Docker：先 Resolve-AppPath 拿真实路径；默认只读读 docker.exe 文件版本，开启外部探测才查 Server 版本和容器端口
    $dockerExe = Resolve-AppPath 'docker'
    $dockerSvc = Get-Service 'com.docker.service' -ErrorAction SilentlyContinue
    if ($dockerExe -or $dockerSvc) {
        $dv = ''
        $dports = '未探测(只读模式)'
        if ($script:EnableExternalVersionProbe -and $dockerExe) {
            $out = Get-SafeOut $dockerExe 'version --format {{.Server.Version}}' $script:ExternalCommandTimeoutMs
            if ($out) { $dv = $out.Split("`n")[0].Trim() }
            $rawPorts = Get-SafeOut $dockerExe 'ps --format {{.Ports}}' $script:ExternalCommandTimeoutMs
            $cPorts = @([regex]::Matches($rawPorts, ':(\d+)->') | ForEach-Object { [int]$_.Groups[1].Value } | Sort-Object -Unique)
            $dports = if ($cPorts.Count -gt 0) { ($cPorts -join ', ') } else { '无映射端口' }
        }
        if (-not $dv) {
            $cand = if ($dockerExe) { $dockerExe } else { Get-ExePath $dockerSvc.PathName }
            $vi = $null
            try { if ($cand -and (Test-Path -LiteralPath $cand)) { $vi = (Get-Item -LiteralPath $cand).VersionInfo } } catch {}
            if ($vi -and $vi.FileVersion) { $dv = $vi.FileVersion + ' (客户端文件版本)' } else { $dv = '已安装/运行(版本未取到)' }
        }
        $biz.Add([PSCustomObject]@{ 服务名称 = 'Docker引擎'; 版本号 = $dv; 端口号 = $dports })
    }

    # D. IIS 站点：配置与监听分开；HTTP/HTTPS + 尾部端口解析；标为“配置端口”，版本写应用池配置而非本机 .NET 补丁版本
    $iisConfigPorts = New-Object 'System.Collections.Generic.List[int]'
    $w3 = Get-Service W3SVC -ErrorAction SilentlyContinue
    if ($w3 -and $w3.Status -eq 'Running') {
        Import-Module WebAdministration -ErrorAction SilentlyContinue
        foreach ($site in (Get-Website -ErrorAction SilentlyContinue)) {
            if ($site.State -ne 'Started') { continue }
            $ports = New-Object 'System.Collections.Generic.List[int]'
            foreach ($b in $site.Bindings.Collection) {
                $pt = ConvertFrom-IisBinding ([string]$b.protocol) ([string]$b.bindingInformation)
                if ($null -ne $pt) { $ports.Add([int]$pt); $iisConfigPorts.Add([int]$pt) }
            }
            $portStr = if ($ports.Count -gt 0) { (($ports | Sort-Object -Unique) -join ', ') + ' (配置端口)' } else { '无HTTP/HTTPS绑定' }
            $strong = "$($site.Name) $($site.applicationPool)"
            $cat = Match-Category $strong ([string]$site.physicalPath) $false
            $apVer = ''
            try {
                $rv = (Get-Item "IIS:\AppPools\$($site.applicationPool)" -ErrorAction Stop).managedRuntimeVersion
                $apVer = $(if ($rv) { "应用池配置: $rv" } else { '应用池配置: 无托管代码' })
            } catch { $apVer = '应用池运行时未读取到' }
            if ($cat) {
                $biz.Add([PSCustomObject]@{ 服务名称 = $cat; 版本号 = $apVer; 端口号 = $portStr })
            }
        }
    }

    # E. 运行环境表
    # JDK（按 java.exe 完整路径分组，组内端口只合并该组 PID 的监听端口）
    $jdkGroups = @{}
    foreach ($p in $procs.Values) {
        if ($p.Name -match '(?i)^java(w)?\.exe$' -and $p.ExecutablePath) {
            $k = $p.ExecutablePath
            if (-not $jdkGroups.ContainsKey($k)) { $jdkGroups[$k] = @() }
            $jdkGroups[$k] += [int]$p.ProcessId
        }
    }
    foreach ($k in $jdkGroups.Keys) {
        $pids = $jdkGroups[$k] | Sort-Object
        $jv = Get-JavaVer $k
        $plist = ($pids -join ', ')
        if ($plist.Length -gt 35) { $plist = $plist.Substring(0, 32) + '...' }
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'JDK'; 版本号 = $(if ($jv) { $jv } else { '未知' }); 端口号 = (Ports-FromPids $pids) })
    }
    if ($jdkGroups.Count -eq 0 -and $env:JAVA_HOME -and (Test-Path -LiteralPath "$env:JAVA_HOME\bin\java.exe")) {
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'JDK'; 版本号 = (Get-JavaVer "$env:JAVA_HOME\bin\java.exe"); 端口号 = '无TCP监听' })
    }

    # .NET Framework：单独列出本机安装版本，端口号不适用，避免误读为站点运行时
    $envRows.Add([PSCustomObject]@{ 服务名称 = $ndpLabel; 版本号 = $ndp; 端口号 = '-' })

    # .NET Core/.NET 运行时：优先读 dotnet 安装目录 shared\Microsoft.NETCore.App 子目录（纯只读）；已开启外部探测或目录无结果时才跑 dotnet --list-runtimes
    $dotnetExe = Resolve-AppPath 'dotnet'
    $dotnetRoots = New-Object System.Collections.Generic.List[string]
    if ($dotnetExe) { $dotnetRoots.Add((Split-Path $dotnetExe -Parent)) }
    if ($env:ProgramFiles) { $dotnetRoots.Add((Join-Path $env:ProgramFiles 'dotnet')) }
    if (${env:ProgramFiles(x86)}) { $dotnetRoots.Add((Join-Path ${env:ProgramFiles(x86)} 'dotnet')) }
    $coreVers = New-Object 'System.Collections.Generic.List[string]'
    foreach ($r in $dotnetRoots) {
        $sharedDir = Join-Path $r 'shared\Microsoft.NETCore.App'
        if (Test-Path -LiteralPath $sharedDir -PathType Container -ErrorAction SilentlyContinue) {
            foreach ($d in (Get-ChildItem -LiteralPath $sharedDir -Directory -ErrorAction SilentlyContinue)) { $coreVers.Add($d.Name) }
        }
    }
    if ($coreVers.Count -eq 0 -and $script:EnableExternalVersionProbe -and $dotnetExe) {
        $rtOut = Get-SafeOut $dotnetExe '--list-runtimes' $script:ExternalCommandTimeoutMs
        foreach ($m in [regex]::Matches($rtOut, 'Microsoft\.NETCore\.App\s+([0-9]+\.[0-9]+\.[0-9]+)')) { $coreVers.Add($m.Groups[1].Value) }
    }
    $coreUnique = @($coreVers | Sort-Object -Unique)
    if ($coreUnique.Count -gt 0 -or $dotnetExe) {
        $dnPids = @($procs.Values | Where-Object { $_.Name -eq 'dotnet.exe' } | ForEach-Object { [int]$_.ProcessId })
        $envRows.Add([PSCustomObject]@{ 服务名称 = '.NET 运行时'; 版本号 = $(if ($coreUnique.Count -gt 0) { $coreUnique -join ', ' } else { '未知' }); 端口号 = $(if ($dnPids.Count -gt 0) { Ports-FromPids $dnPids } else { '无运行中的dotnet进程' }) })
    }

    # Node.js
    $nodeGroups = @{}
    foreach ($p in $procs.Values) {
        if ($p.Name -match '(?i)^node\.exe$' -and $p.ExecutablePath) {
            $k = $p.ExecutablePath
            if (-not $nodeGroups.ContainsKey($k)) { $nodeGroups[$k] = @() }
            $nodeGroups[$k] += [int]$p.ProcessId
        }
    }
    foreach ($k in $nodeGroups.Keys) {
        $pids = $nodeGroups[$k] | Sort-Object
        $nv = ''; try { if (Test-Path -LiteralPath $k) { $nv = (Get-Item -LiteralPath $k).VersionInfo.ProductVersion } } catch {}
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'Node.js'; 版本号 = $(if ($nv) { $nv } else { '未知' }); 端口号 = (Ports-FromPids $pids) })
    }

    # Nginx / Apache / IIS 本体（IIS 端口号列同时给出实际 w3wp 监听与配置端口）
    $ngxProcs = @($procs.Values | Where-Object { $_.Name -match '(?i)^nginx\.exe$' })
    if ($ngxProcs.Count -gt 0) {
        $nexe = $ngxProcs[0].ExecutablePath
        $nv = ''
        if ($script:EnableExternalVersionProbe) { $nv = Get-SafeOut $nexe '-v' $script:ExternalCommandTimeoutMs }
        if (-not $nv -and $nexe -and (Test-Path -LiteralPath $nexe)) { $nv = (Get-Item -LiteralPath $nexe).VersionInfo.FileVersion }
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'Nginx'; 版本号 = $(if ($nv) { ($nv -replace '.*nginx/', '' -replace ' .*', '').Trim() } else { '未知' }); 端口号 = (Ports-FromPids @($ngxProcs | ForEach-Object { [int]$_.ProcessId })) })
    }
    $httpProcs = @($procs.Values | Where-Object { $_.Name -match '(?i)^httpd\.exe$' })
    if ($httpProcs.Count -gt 0) {
        $hver = ''; try { if ($httpProcs[0].ExecutablePath -and (Test-Path -LiteralPath $httpProcs[0].ExecutablePath)) { $hver = (Get-Item -LiteralPath $httpProcs[0].ExecutablePath).VersionInfo.ProductVersion } } catch {}
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'Apache(httpd) Web服务'; 版本号 = $(if ($hver) { $hver } else { '未知' }); 端口号 = (Ports-FromPids @($httpProcs | ForEach-Object { [int]$_.ProcessId })) })
    }
    if ($w3 -and $w3.Status -eq 'Running') {
        $w3exe = Join-Path $env:windir 'system32\inetsrv\w3wp.exe'
        $iwv = ''; try { if (Test-Path -LiteralPath $w3exe) { $iwv = (Get-Item -LiteralPath $w3exe).VersionInfo.FileVersion } } catch {}
        $w3Listen = @(Ports-FromPids @($procs.Values | Where-Object { $_.Name -eq 'w3wp.exe' } | ForEach-Object { [int]$_.ProcessId }))
        $cfgStr = if ($iisConfigPorts.Count -gt 0) { ($iisConfigPorts | Sort-Object -Unique) -join ', ' } else { '无' }
        $envRows.Add([PSCustomObject]@{ 服务名称 = 'IIS'; 版本号 = $(if ($iwv) { $iwv } else { '未知' }); 端口号 = $(if ($iisConfigPorts.Count -gt 0) { ($iisConfigPorts | Sort-Object -Unique) -join ', ' } else { '' }) })
    }

    # Tomcat：内嵌 Spring Boot（复用 Read-JarInfo 缓存 + 相对路径保护）与独立 catalina 进程
    $checkedPids = @{}
    foreach ($s in $runningServices) { if ("$($s.Name) $($s.DisplayName) $($s.PathName)" -match '(?i)tomcat|catalina') { $checkedPids[[int]$s.ProcessId] = $true } }
    foreach ($p in $procs.Values) {
        $pidN = [int]$p.ProcessId
        if ($checkedPids.ContainsKey($pidN)) { continue }
        $cmd = $p.CommandLine
        if (-not $cmd) { continue }
        if ($p.Name -match '(?i)^java') {
            $rawJar = Get-JarArg $cmd
            if ($rawJar) {
                $jarFull = Resolve-JarFullPath $rawJar
                if ($jarFull) {
                    $info = Read-JarInfo $jarFull   # 命中缓存，不重复开 ZIP
                    if ($info.EmbedTomcat) {
                        $envRows.Add([PSCustomObject]@{ 服务名称 = 'Tomcat(内嵌)'; 版本号 = $info.EmbedTomcat; 端口号 = (Merge-Ports $pidN) })
                    }
                }
            }
            if ($cmd -match 'catalina') {
                $tv = Get-TomcatInfo $cmd ''
                $tag = if ($tv[1]) { Split-Path $tv[1] -Leaf } else { "PID $pidN" }
                $envRows.Add([PSCustomObject]@{ 服务名称 = 'Tomcat(独立)'; 版本号 = $(if ($tv[0]) { $tv[0] } else { '未知' }); 端口号 = (Merge-Ports $pidN) })
                $checkedPids[$pidN] = $true
            }
        }
        if ($p.Name -match '(?i)^tomcat\d*\.exe$' -and -not $checkedPids.ContainsKey($pidN)) {
            $tv = Get-TomcatInfo $cmd $p.ExecutablePath
            $tag = if ($tv[1]) { Split-Path $tv[1] -Leaf } else { $p.Name }
            $envRows.Add([PSCustomObject]@{ 服务名称 = 'Tomcat(独立)'; 版本号 = $(if ($tv[0]) { $tv[0] } else { '未知' }); 端口号 = (Merge-Ports $pidN) })
            $checkedPids[$pidN] = $true
        }
    }

    $os = (Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue).Caption
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("服务器: $($env:COMPUTERNAME)   系统: $os   采集时间: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    [void]$sb.AppendLine("")
    $bizShow = $biz.ToArray() | Sort-Object 服务名称
    $envShow = $envRows.ToArray()
    [void]$sb.AppendLine("========== 业务与中间件服务 ==========")
    if ($bizShow.Count -eq 0) { [void]$sb.AppendLine("未检测到白名单内的业务/中间件服务。") } else { [void]$sb.AppendLine(($bizShow | Format-Table 服务名称, 版本号, 端口号 -AutoSize -Wrap | Out-String -Width 300).TrimEnd()) }
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("========== 常用运行环境与 Web 容器 ==========")
    if ($envShow.Count -gt 0) { [void]$sb.AppendLine(($envShow | Format-Table 服务名称, 版本号, 端口号 -AutoSize -Wrap | Out-String -Width 300).TrimEnd()) }
    $tpShow = $thirdParty.ToArray() | Sort-Object 服务名称
    if ($tpShow.Count -gt 0) {
        [void]$sb.AppendLine("")
        [void]$sb.AppendLine("========== 其他第三方 Windows 服务（非系统服务） ==========")
        [void]$sb.AppendLine(($tpShow | Format-Table 服务名称, 版本号, 端口号 -AutoSize -Wrap | Out-String -Width 300).TrimEnd())
    }

    # 末尾追加：同名合并的两列清单（用空格补齐左列显示宽度，保证右列上下对齐）
    $allRows = New-Object System.Collections.Generic.List[object]
    foreach ($r in $biz) { $allRows.Add($r) }
    foreach ($r in $envRows) { $allRows.Add($r) }
    foreach ($r in $thirdParty) { $allRows.Add($r) }
    $grouped = $allRows | Group-Object -Property 服务名称 | Sort-Object Name
    $pairs = New-Object System.Collections.Generic.List[object]
    $maxLeftWidth = 0
    foreach ($g in $grouped) {
        $name = ($g.Name -replace '\s*\(本机安装版本\)$', '').Trim()
        $vers = @($g.Group | ForEach-Object { "$($_.版本号)".Trim() } | Where-Object { $_ -and $_ -ne '-' } | Select-Object -Unique)
        $verStr = if ($vers.Count -gt 0) { $vers -join ', ' } else { '未知' }
        $portNums = New-Object 'System.Collections.Generic.List[int]'
        $summaryPortQueryFailed = $false
        foreach ($r in $g.Group) {
            $pText = "$($r.端口号)"
            if ($pText -eq '采集失败') { $summaryPortQueryFailed = $true; continue }
            foreach ($m in [regex]::Matches($pText, '\d+')) { $n = 0; if ([int]::TryParse($m.Value, [ref]$n) -and $n -gt 0 -and $n -le 65535) { $portNums.Add($n) } }
        }
        $portStr = if ($portNums.Count -gt 0) { (($portNums | Sort-Object -Unique) -join ', ') } elseif ($summaryPortQueryFailed) { '采集失败' } else { '无' }
        $w = 0; foreach ($ch in $name.ToCharArray()) { if ([int]$ch -gt 127) { $w += 2 } else { $w += 1 } }
        if ($w -gt $maxLeftWidth) { $maxLeftWidth = $w }
        $pairs.Add([PSCustomObject]@{ Left = $name; Width = $w; Right = "$($name)版本：$verStr 端口：$portStr" })
    }
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("========== 汇总清单 ==========")
    foreach ($p in ($pairs.ToArray() | Sort-Object Left)) {
        $spaces = ' ' * (($maxLeftWidth - $p.Width) + 4)
        [void]$sb.AppendLine($p.Left + $spaces + $p.Right)
    }
    [void]$sb.AppendLine("")
    Write-Output $sb.ToString()
} catch {
    Write-Host ""
    Write-Host ("脚本执行遇到错误: " + $_.Exception.Message) -ForegroundColor Red
    Write-Host $_.InvocationInfo.PositionMessage -ForegroundColor Yellow
} finally {
    if ($isStandaloneFileRun) {
        Write-Host ""
        try { [void](Read-Host "执行结束，按回车键关闭窗口") } catch { Start-Sleep -Seconds 60 }
    }
}
