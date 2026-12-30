# Enterprise Server Inspector · 服务盘点助手

[English guide](README.en.md) · [下载页面（Releases）](https://github.com/supercj/enterprise-server-inspector/releases)

在 Windows x64 桌面上批量通过 SSH 盘点 Linux 服务器的运行服务、用途概述、版本与本机监听端口，并直接生成可贴入安全排查台账的三列结果。Windows 服务器使用独立的 [PowerShell 脚本](Show-RunningServices.ps1)，在目标机的远程桌面（RDP）会话内运行。

当前版本：**v1.3.12**。界面、表格列名与导出标签为中文。

## 目录

- [下载与快速上手](#下载与快速上手)
- [v1.3.12 新增与修复](#v1312-新增与修复)
- [v1.3.11 新增与增强](#v1311-新增与增强)
- [版本依据与「无」的含义](#版本依据与无的含义)
- [复制、导出与贴入台账](#复制导出与贴入台账)
- [本机端口与绑定范围](#本机端口与绑定范围)
- [安全边界与隐私](#安全边界与隐私)
- [本机凭据与配置](#本机凭据与配置)
- [Windows 服务器脚本](#windows-服务器脚本)
- [从源码构建与测试](#从源码构建与测试)
- [常见问题与排查](#常见问题与排查)

## 下载与快速上手

1. **下载与校验**
   从 [v1.3.12 Release](https://github.com/supercj/enterprise-server-inspector/releases/tag/v1.3.12) 下载以下三个文件（也可在 [Releases](https://github.com/supercj/enterprise-server-inspector/releases) 选择最新版本）：
   - `LinuxInventory.exe`：Windows x64 自包含单文件成品，约 52 MB，无需解压或另装 .NET。
   - `SHA256.txt`：成品哈希。
   - `THIRD-PARTY-NOTICES.txt`：第三方组件许可证声明。

   在 PowerShell 中核对哈希（结果应与 `SHA256.txt` 中第一列一致）：

   ```powershell
   Get-FileHash .\LinuxInventory.exe -Algorithm SHA256
   ```

   双击 `LinuxInventory.exe` 启动。若 SmartScreen 提示未识别发布者，请确认哈希与 Release 页面一致后再运行。

2. **配置服务器清单**
   首次启动清单为空（内置配置为空数组）。点击「添加服务器」逐台录入，或用 [CSV 模板](hosts.example.csv) 通过「导入清单」批量导入：
   - 模板列：`Group,Name,OS,Address,UserName,Port,Fingerprint`，示例地址使用 RFC 5737 文档保留网段 `192.0.2.x`，导入前请替换为真实地址。
   - `Group` 支持 `生产`、`测试`、`其他`（也可用界面顶部按钮按分组筛选）。
   - **CSV 不接受密码列**。导入或录入后，选中主机在下方输入 SSH 密码并点「保存配置」。
   - `Fingerprint` 可留空，后续在界面补充；建议填写 `SHA256:` 开头的 43 位字符指纹。

3. **核对 SSH 主机指纹**
   从可信的运维台账、云控制台/VNC 控制台或服务器管理员处取得 SSH **SHA256 主机指纹**。保存配置后点「测试连接」（只验证身份，不查询服务）：
   - 首次弹出的指纹必须与独立来源一致。
   - 指纹与已保存值不一致时程序会拒绝连接；指纹变更时先向管理员核实，再更新配置与密码。

4. **批量查询与筛选**
   勾选左侧主机（表头复选框可全选当前列表）并点「批量查询」：
   - 默认分类视图只显示「业务服务、中间件」。点「业务服务、中间件 ▾」可勾选运维、系统和待确认项。
   - 点击左侧某台主机可切换为只看该主机；点「当前服务器 / 全部结果」切回全部结果。
   - 上方搜索框可按服务器名称、服务、用途、版本或监听端口过滤。

5. **应用与 Java 识别（重要）**
   点「设置」勾选 **「识别独立应用进程、Java 应用及其端口」**（用于识别未注册为 systemd 服务的 Java JAR、Kafka 服务端、ZooKeeper、Nacos、自研进程等）：
   - 「自研应用的进程短名（选填）」可填写额外的进程短名：逗号分隔、区分大小写、每项至多 15 个字符；只填进程名，不要填命令、路径、密码或 JAR 名称。
   - 同时可设置并发台数（1–3，默认保守）与单台超时秒数（15–120）。
   - 不勾选该项时仅盘点 systemd 单元与基础服务，Java 应用拆分和精确应用端口映射不会启用；批量查询始终读取本机监听端口。

6. **查看与校对**
   - 「双击」任意服务行可在本机打开「校对服务信息」，查看完整版本依据、内嵌组件版本，并人工修改分类、用途概述或版本（仅保存在本机，不回写服务器）。
   - 人工校对可点「校对用途」或双击行完成；「恢复自动识别」可清除人工覆盖。自动版本变化时会提示复核。

## v1.3.12 新增与修复

- **原生运行服务版本反查加固**：
  - 反查不再受「识别独立应用进程、Java 应用及其端口」开关限制，`units` 与 `apps` 查询模式都会执行。
  - 优先取 systemd 服务 `MainPID`（兼容 CentOS 7 等 systemd 219，不依赖 `--value`），再结合进程短名候选；`/proc/<pid>/exe` 因权限或包装脚本不可读/不匹配时，在目标机本地回退解析 `argv[0]` 绝对路径核对可执行文件（**路径不回传**）。
  - 扩展包名白名单以覆盖常见发行版/SCL 包名（如 `redis`、`redis5`、`rh-redis5-redis`、`percona-server-server`、`httpd24-httpd` 等，仍经严格包名正则与桌面端白名单双重校验）。
  - 源码编译或离线解压安装（无 rpm/dpkg 所属包）时，若运行二进制父目录带版本号（如 `/opt/redis-6.2.14/bin/redis-server`），提取版本并标注 `（运行路径线索）`（`beam.smp` 目录属 Erlang，不做版本推断）。优先级：运行文件所属包 > 运行路径线索 > 已安装包。
  - 若源码安装到无版本号目录（例如 `/usr/local/bin/redis-server`），脚本**绝不瞎猜版本**，会在「运行日志」写明原因。可在服务器用只读客户端命令（如 `redis-cli -p 6379 info server | grep '^redis_version:'`）确认版本后，双击服务在「人工版本」填入纯版本号保存校对。
- **修复 Kafka 版本被 `-sources.jar` 误判冲突**：类路径同时存在 `kafka_2.12-2.5.0.jar` 和 `kafka_2.12-2.5.0-sources.jar` 时，之前会把 `sources` 后缀当成版本一部分而误报冲突。现忽略 `-sources`、`-javadoc`、`-tests` 分类器 JAR（ZooKeeper 类路径同样适用）。
- **Kibana 内嵌 Node 归为 Kibana**：识别到 `kibana-X.Y.Z/node/bin/node` 且同级 `bin/kibana` 存在时，直接归为中间件 `kibana` 服务（版本优先取所属包，否则取目录版本并标注 `（运行路径线索）`），监听端口（如 5601）归属到 Kibana；不再单列一行误导性的通用 `node`，也不会把 Kibana 版本冒充 Node 运行时版本。
- **旧系统兼容与错误诊断**：消除旧版 `bash 4.2`（CentOS 7 `sh` 模式）不兼容的紧凑 `case` 语法；远端脚本非零退出时，运行日志直接给出远端退出码和简短错误摘要。

## v1.3.11 新增与增强

| 能力 | 说明 |
| --- | --- |
| ZooKeeper 识别 | 通过 Java 主类 `QuorumPeerMain` / `ZooKeeperServerMain` 及类路径 `zookeeper-x.y.z.jar` 提取版本（标识 `zookeeper.ZK`），按精确 PID 归属监听端口（如 2181），归入「中间件」，服务名显示为 `zookeeper`。 |
| JAR 清单版本兜底 | JAR 文件名不含版本时（如 `apollo-portal.jar`），只读解析 `META-INF/MANIFEST.MF` 的 `Implementation-Version`（支持续行与 CRLF、去掉前导 `v`）。版本显示为 `<版本>（JAR 清单）`。若同一文件名对应多个互相冲突的版本，则不猜测，保留「未取得应用版本」。 |
| Spring Boot 内嵌组件 | 只读扫描 `BOOT-INF/lib/` 下的 `tomcat-embed-core`、`log4j-core` 及 `log4j` 1.x（排除 `log4j-api`、`log4j-over-slf4j` 等）。鼠标悬停服务名/版本单元格可查看，双击行在「内嵌组件」栏查看，详细五列导出含「内嵌组件」列。**不混入用途或台账服务版本列。** |
| 原生二进制运行包反查 | 对 `redis-server`、`mysqld`、`mariadbd`、`mongod`、`memcached`、`httpd`/`apache2`、`haproxy`、`caddy` 等，按运行二进制路径反查 rpm/dpkg 所属包并核对包名白名单，版本标注 `（运行文件所属包）`（优先于单纯安装包版本）。 |
| RabbitMQ 运行进程归属 | 仅当 `beam.smp` 可执行文件确属 `rabbitmq-server` 包时，把 `beam.smp` 监听的端口归属到 RabbitMQ（避免把其他 Erlang 应用误判为 RabbitMQ）。 |
| Node.js 运行时识别 | 识别 `node`/`nodejs`，归入「中间件」默认视图。版本优先取运行路径线索（如 `.nvm/versions/node/v20.11.1` 或 `node-v20.11.1-linux-x64`），其次运行二进制所属包或已安装包，标注对应依据。 |
| 台账三列导出 | 「导出服务清单」支持直接导出 `运行服务` / `服务用途概述` / `服务版本` 三列，也可选详细五列。 |
| 打包脚本兼容 PS 5.1 | `Package.ps1` 与 `qa/ReleaseSmoke.ps1` 均兼容 Windows PowerShell 5.1 和 PowerShell 7。 |

### 目标机只读 JAR 检查的工具与限额

- 目标机有 `unzip` 时优先使用 `unzip -p` / `unzip -l`；没有 `unzip` 时回退 `python3` / `python` 标准库 `zipfile`。
- 两者都没有时，不中断整体盘点，在「运行日志」提示：`目标机缺少 unzip 或 Python，未读取 JAR 清单与内嵌组件版本`。
- 若系统提供 `timeout` 命令，单次 zip 读取受 5 秒上限保护；绝不向目标磁盘解压文件。
- 按文件 inode 去重后，单次主机查询最多检查 **32 个**唯一 JAR 的清单、累计最多 **512 条**内嵌组件记录。超限时日志会明确提示结果不完整。

## 版本依据与「无」的含义

界面「服务版本」列保留证据后缀（如 `（运行文件所属包）`、`（运行路径线索）`、`（JAR 清单）`、`（类路径 JAR 文件名）`、`（JAR 文件名）`、`（运行时）`、`（安装包）`），便于判断可信度。

复制与「台账三列导出」的「服务版本」列会自动剥离常规来源标签，并精简包 release 后缀（如 `6.2.7-1.el7` 精简为 `6.2.7`）：

- 典型输出：`kafka版本：3.9.0 端口：9092`、`apollo-portal版本：1.9.2 端口：8070`、`redis版本：6.2.7 端口：6379`。
- **「无」**：表示该字段未取得可靠值或该行没有独立汇总。例如 `kafka版本：无 端口：9192` 表示识别到 broker 主类但未拿到版本；`zookeeper版本：3.8.1 端口：无` 表示有版本但未匹配到该进程独立端口。端口列遇到「见各应用或本机端口」也写作「无」。
- **保留提示的证据**：像 `（磁盘候选，非运行证据）` 这类容易误导安全判断的标签不会被隐藏，会保留在复制文本中提醒复核（例如磁盘上残留的新版 Nginx 二进制不等于正在运行的版本）。
- **「未取得应用版本」与冲突**：界面显示「未取得应用版本」时，台账列写作 `无`。同名 JAR 出现两个不同 MANIFEST 版本时宁可留空也不瞎猜。

## 复制、导出与贴入台账

### 方式一：「复制服务」按钮（两列，直接复制粘贴）

1. 先确认左侧主机范围与上方分类/搜索筛选（复制的始终是当前筛选结果）。
2. 点击「复制服务」，得到每台主机一行的两列表格：
   - 左列：该主机的服务名（多个服务在单元格内换行）。
   - 右列：对应的 `<服务>版本：<版本或无> 端口：<端口或无>`，同一主机多条服务同样换行，与左列一一对应。
3. 在 Excel 中选中目标单元格直接 `Ctrl+V`：左列贴入「运行服务」列，右列贴入「服务版本」列；「服务用途概述」列可单独补充。
   - 若希望三列各自独立成列，可使用方式二的台账三列导出。
   - 若 J 列（用途列对应位置）出现多行文本错位，先确认左右两列服务行数一致；本工具生成的同主机左、右两列换行数严格相等。
   - 剪贴板同时写入 HTML 表格（Excel/WPS 优先读取，单元格内用 `<br>` 换行）与纯文本 Markdown 表格（粘到记事本/文本框时看到 `| ... | ... |` 格式）。请务必在 Excel 工作表单元格内粘贴，不要粘进编辑栏。

### 方式二：「导出服务清单」按钮（CSV 或 XLSX）

点击「导出服务清单」，程序弹出格式选择框（导出范围为当前筛选的全部服务，不受页签限制）：

| 选项 | 列结构 | 适用场景 |
| --- | --- | --- |
| **台账三列**（默认） | `运行服务`、`服务用途概述`、`服务版本` | 直接复制 A/B/C 三列贴入台账对应列（例如 Excel 的 J/K/L 或指定三列）。`服务用途概述` 只含用途描述，不混入监听端口。 |
| **详细五列** | `服务器名称`、`运行服务`、`服务用途概述`、`服务版本`、`内嵌组件` | 留存审计证据。注意此处的「服务版本」为界面原始版本（含 `（安装包）` 等依据后缀），「服务用途概述」附带了 `（监听端口 …）` 说明。 |

格式可选 `.xlsx`（纯文本格式单元格，冻结首行，避免 Excel 把版本号当数字改写）或 `.csv`（UTF-8 BOM，Excel 直接双击不乱码；对以 `+ - = @` 开头的单元格自动加单引号防公式注入）。「本机端口」页签下的导出按钮则导出端口明细表。

## 本机端口与绑定范围

「本机端口」页签列出所有读取到的 TCP 监听（`LISTEN`）与未连接的 UDP 绑定，可独立导出，不受上方服务分类筛选影响。列含义：

- **本地绑定地址 / 绑定范围**：
  - `通配绑定`：绑定在 `*`、`0.0.0.0` 或 `::`，监听本机所有网卡地址。
  - `回环地址`：仅绑定 `127.0.0.1` 或 `::1`，外部主机无法直接访问。
  - `指定地址或接口`：绑定具体网卡 IP 或链路本地地址（如 `fe80::1%eth0`）。
- **所属进程**：来自 `ss`/`netstat` 或 `/proc/net` 的进程短名。SSH 低权限账号读取其他用户进程时，内核可能隐藏归属（显示 `-` 或空），**端口仍会列出**。
- 本机绑定不等于外部网络可达：防火墙（iptables/firewalld）、云安全组、容器网络（NAT/bridge）都会影响外部能否连入。本工具**不做远程端口扫描**，只读取目标机自身套接字表。

## 安全边界与隐私

- **固定只读**：不使用 `sudo`、不启停服务、不修改系统配置、不在目标机写临时文件、不扫描其他网络地址。
- **绝不启动被检测程序**：Java 版本来自 JDK/JRE 的 `release` 文件或运行文件所属包；JAR 版本来自文件名或 zip 内清单；内嵌库只列 zip 目录名；Nginx 版本只读运行二进制中的版本字符串，绝不执行二进制或 `java -jar`。
- **命令行与密码不出目标机**：应用识别只在目标机内存中解析 `/proc/<pid>/cmdline` 的 NUL 分隔参数，回传给 Windows 端的只有白名单结构化字段（服务标识、版本号、内嵌组件名与版本、包名与版本、本地监听地址与端口、进程短名）。**不回传完整启动参数、JAR 目录路径或环境变量，不读取数据库/应用配置文件内容。** 你的 SSH 密码只用于本机 SSH.NET 认证，不会发送给采集脚本作为参数。
- **审计日志**：SSH 登录及读取 `/proc`、软件包数据库属于正常系统活动，可能在目标机留下登录/审计日志。

## 本机凭据与配置

- 主机配置与 SSH 密码使用 Windows **DPAPI（CurrentUser 作用域）** 加密，绑定机器名、地址、端口、用户名等上下文。默认存储文件：
  `%LOCALAPPDATA%\EnterpriseServerInspector\hosts.dpapi`
  该文件只能在**同一台 Windows 机器、同一个 Windows 用户**下解密，拷走无法直接还原密码。
- **清除凭据**：选中某台主机点「清除凭据」只删除该主机的本地密码，不影响其他主机。
- **完全重置**：先退出程序（互斥锁 `Local\LinuxInventory.Desktop.1` 保证单实例），再删除上述 `hosts.dpapi` 文件，下次启动即恢复空白清单。此操作不会更改服务器上的真实密码。
- **导入旧版**：点击「导入旧版」选择旧 `.dpapi` 文件，程序仅合并 Linux 主机配置，跳过已维护主机和重复地址。
- **命令行隔离配置（测试用）**：`LinuxInventory.exe --profile "D:\test\profile.dpapi"` 可指定独立配置文件路径，不影响正式台账配置。
- **仓库卫生**：请勿把 `.dpapi` 文件、导出的真实服务器清单、运行截图或 `qa/` 临时产物提交到公开仓库（`.gitignore` 已默认忽略）。

## Windows 服务器脚本

在允许的 RDP 会话内打开 Windows PowerShell 5.1 或 PowerShell 7，将 [Show-RunningServices.ps1](Show-RunningServices.ps1) 放到组织批准的位置，然后运行：

```powershell
.\Show-RunningServices.ps1
.\Show-RunningServices.ps1 -AdditionalServiceNames 'ExampleWorker','ExampleApi*'
```

- `-AdditionalServiceNames`：按 Windows 服务名补充查询，支持通配符。
- 不需要 WinRM，也不需要桌面端连接 Windows 服务器。脚本只在 PowerShell 窗口输出结果，不在目标服务器写文件。
- 默认只读本地服务、进程、TCP 监听与版本元数据（文件版本、JAR 清单、JDK release、dotnet 运行时目录），外部版本探测 `$EnableExternalVersionProbe = $false` 默认关闭（关闭时不会启动 `java -version`、`docker` 等外部命令）。
- 版本或端口缺失时，优先检查当前 RDP 账号是否有读取该服务可执行文件的权限。执行策略受组织管理时，请按公司批准的方式运行。

## 从源码构建与测试

环境要求：
- Windows x64 + **.NET 10 SDK**（锁定文件 `packages.lock.json` 与 NuGet 包版本已在仓库固定）。
- **Windows PowerShell 5.1 或 PowerShell 7** 均可运行 `Package.ps1` 与 `qa/ReleaseSmoke.ps1`。
- Git Bash（用于运行 `RuntimeTests.sh` 采集脚本测试）。

标准流程（PowerShell）：

```powershell
dotnet restore --locked-mode --packages .packages
dotnet build -c Debug --no-restore --packages .packages -p:DefineConstants=QA
# WinExe 自测程序：运行后直接检查 qa/tests.log 中全部为 PASS
& './bin/Debug/net10.0-windows/win-x64/LinuxInventory.exe' '--self-test'
Get-Content ./qa/tests.log | Where-Object { -not $_.StartsWith('PASS ') }
dotnet publish -c Release --no-restore --packages .packages -o ./artifacts/v1.3.12
./Package.ps1 -PackagesDirectory '.packages'
./qa/ReleaseSmoke.ps1 -Version 1.3.12 -Isolated
./qa/WindowsScriptTests.ps1
```

模拟 Linux 采集脚本测试（不连接任何真实服务器）在 Git Bash 中执行：

```bash
bash RuntimeTests.sh
```

测试覆盖结构化协议校验、版本证据优先级、JAR 清单冲突抑制、内嵌组件解析、端口精确归属、路径/密码隐私负向断言，以及单文件成品窗口启动与正常退出。成品发布目录 `artifacts/v1.3.12` 会生成 `THIRD-PARTY-NOTICES.txt` 和 `SHA256.txt`。

## 常见问题与排查

| 现象 | 原因与处理 |
| --- | --- |
| 服务版本显示「无」或「未取得应用版本」 | 常见原因：JAR 文件名本身无版本且 MANIFEST 未写 `Implementation-Version`；同名 JAR 在不同路径版本冲突；低权限账号读不到其他用户的 JAR/二进制文件。点「运行日志」页签查看具体 `WARN` 提示。 |
| 日志提示缺少 `unzip` 或 Python | 不影响 systemd 服务与端口盘点，只是跳过 JAR MANIFEST 和内嵌 Tomcat/log4j 读取。如需补齐，可在目标机安装 `unzip` 后重查（需按变更流程审批）。 |
| 内嵌组件列为空 | 该服务不是可识别的 Spring Boot fat JAR（如普通 jar、war 外置 Tomcat 部署、非 Java 进程），或 zip 工具不可用/超过单次 32 个 JAR 的检查上限。 |
| 端口「所属进程」显示 `-` | SSH 账号权限不足以查看其他用户套接字的 inode 归属；端口本身仍准确。低权限只读盘点属于预期现象，不建议为此改用 root 密码。 |
| 「测试连接」报指纹不匹配 | 先核实服务器是否重装/更换过主机密钥，切勿直接覆盖忽略。确认无误后更新指纹配置与密码。 |
| 导出的 Excel 打不开或提示被占用 | 关闭已在 Excel 中打开的同名导出文件后重试；导出采用临时文件原子替换，失败不会留下半写文件。 |

项目沿用仓库的 [MIT 许可证](LICENSE)。
