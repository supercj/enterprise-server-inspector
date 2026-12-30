# Enterprise Server Inspector

[简体中文](README.md) · [Downloads (Releases)](https://github.com/supercj/enterprise-server-inspector/releases)

A Windows x64 desktop tool that inventories running services, purpose summaries, versions and local listeners on Linux hosts in bulk over SSH, and exports a three-column layout ready to paste into a security-audit ledger. For Windows servers, run the separate [PowerShell script](Show-RunningServices.ps1) inside the target server's Remote Desktop (RDP) session.

Current release: **v1.3.12**. The application UI, table headers and report labels are in Chinese; this guide maps each Chinese label to its meaning.

## Contents

- [Download and quick start](#download-and-quick-start)
- [What's new in v1.3.12](#whats-new-in-v1312)
- [What's new in v1.3.11](#whats-new-in-v1311)
- [Version evidence and 无 ("none")](#version-evidence-and-无-none)
- [Copy, export and pasting into a ledger](#copy-export-and-pasting-into-a-ledger)
- [Local ports and bind scope](#local-ports-and-bind-scope)
- [Security and privacy boundaries](#security-and-privacy-boundaries)
- [Local credentials and settings](#local-credentials-and-settings)
- [Windows Server script](#windows-server-script)
- [Build and test from source](#build-and-test-from-source)
- [Troubleshooting](#troubleshooting)

## Download and quick start

1. **Download and verify**
   Get all three assets from the [v1.3.12 release](https://github.com/supercj/enterprise-server-inspector/releases/tag/v1.3.12) (or pick the latest on the [Releases page](https://github.com/supercj/enterprise-server-inspector/releases)):
   - `LinuxInventory.exe`: self-contained single-file Windows x64 binary (~52 MB). No unzip or separate .NET runtime required.
   - `SHA256.txt`: checksum file.
   - `THIRD-PARTY-NOTICES.txt`: third-party license notices.

   Verify the checksum in PowerShell (compare the hash with line 1, column 1 of `SHA256.txt`):

   ```powershell
   Get-FileHash .\LinuxInventory.exe -Algorithm SHA256
   ```

   Run `LinuxInventory.exe` by double-clicking it. If Windows SmartScreen warns about an unrecognized publisher, confirm the SHA256 hash first.

2. **Add hosts**
   The host list starts empty (the embedded `hosts.json` is an empty array). Click **添加服务器** (Add host) or **导入清单** (Import list) with the [CSV template](hosts.example.csv):
   - Template columns: `Group,Name,OS,Address,UserName,Port,Fingerprint`. Sample addresses use RFC 5737 documentation-only `192.0.2.x`; replace them before importing.
   - `Group` values: `生产` (production), `测试` (test), `其他` (other). Top buttons filter by group.
   - **The CSV importer rejects password columns.** After importing or adding a host, select it, type its SSH password in the detail pane and click **保存配置** (Save settings).
   - `Fingerprint` may be left blank initially, but filling in the `SHA256:` 43-character fingerprint up front is recommended.

3. **Verify SSH host key fingerprints**
   Obtain each server's SSH **SHA256 fingerprint** from a trusted source (inventory CMDB, cloud console/VNC, or the system administrator). Save settings, then click **测试连接** (Test connection — authenticates only, collects nothing):
   - The first fingerprint prompt must match your independent record.
   - A changed fingerprint is rejected. Investigate key changes with the server owner before updating settings and password.

4. **Batch query and filters**
   Tick hosts on the left (header checkbox selects the visible list) and click **批量查询** (Batch query):
   - Default category filter shows only **业务服务、中间件** (Business services, Middleware). Use the **业务服务、中间件 ▾** dropdown to include **运维** (Ops), **系统** (System) and **待确认** (Unclassified).
   - Clicking a host on the left scopes both services and ports to that host. Click **当前服务器 / 全部结果** (Current host / All results) to return to all results.
   - The search box filters by server name, service, purpose, version or listening port.

5. **Enable application / Java process detection (recommended)**
   Open **设置** (Settings) and enable **「识别独立应用进程、Java 应用及其端口」** (Identify standalone application processes, Java apps and their ports). This discovers Java JARs, Kafka brokers, ZooKeeper, Nacos and custom daemons that are not registered as systemd units:
   - **自研应用的进程短名（选填）**: optional extra process short names — comma-separated, case-sensitive, max 15 characters each. Enter process names only, never commands, paths, passwords or JAR names.
   - Concurrency (同时查询台数): 1–3 hosts at a time. Per-host timeout (单台超时秒数): 15–120 seconds.
   - If disabled, only systemd units and base services are listed; Java app splitting and exact Java port ownership are skipped. Local listening sockets are always collected during batch queries.

6. **Inspect and review locally**
   - **Double-click** a service row to open **校对服务信息** (Review service info). It shows the full evidence-tagged version, embedded component versions, and lets you override category, purpose or version **locally only** (nothing is written back to the server).
   - Use **恢复自动识别** (Restore auto-detection) to clear a manual override. If automatic evidence changes later, the row prompts for re-review.

## What's new in v1.3.12

- **Stronger native service version lookup**:
  - Runs in both `units` and `apps` modes (no longer gated by the application-process toggle).
  - Prefers systemd `MainPID` (compatible with systemd 219 on CentOS 7, no `--value` flag) alongside process short names. If `/proc/<pid>/exe` cannot be read or belongs to a wrapper script, it falls back locally to `argv[0]`'s absolute executable path (**paths are never sent back**).
  - Broadened package-name allowlists for common distribution/SCL variants (e.g. `redis5`, `rh-redis5-redis`, `percona-server-server`, `httpd24-httpd`), still double-checked by strict regexes on both ends.
  - For source or tarball installs with no rpm/dpkg owner, a versioned parent directory (e.g. `/opt/redis-6.2.14/...`) yields a version tagged `（运行路径线索）` (path clue). Precedence: running file's package > path clue > installed package. `beam.smp` directories never supply a RabbitMQ version.
  - For versionless source paths like `/usr/local/bin/redis-server`, the script **never guesses a version**: it logs a clear reason in **运行日志** so you can check once via a read-only client command (e.g. `redis-cli -p 6379 info server | grep '^redis_version:'`) and enter the version under **人工版本** (double-click row, plain version number only).
- **Kafka/ZooKeeper `-sources.jar` false conflict fixed**: `-sources`, `-javadoc` and `-tests` classifier JARs in classpath are now ignored instead of being parsed as extra version strings and suppressing a valid Kafka version.
- **Kibana bundled Node maps to Kibana**: `<dir>/node/bin/node` under a `kibana-X.Y.Z` directory with `bin/kibana` present is reported as middleware service `kibana` (package version if rpm-owned, otherwise directory version tagged `（运行路径线索）`) with its listener port (e.g. 5601) attributed to Kibana — instead of a misleading generic `node` row, and without reporting Kibana's version as a Node runtime version.
- **Legacy shell compatibility and error detail**: removed compact nested `case` syntax rejected by CentOS 7's `bash 4.2` in `sh` mode; non-zero remote script exits now include the exit code and a short stderr excerpt in **运行日志**.

## What's new in v1.3.11

| Feature | Behavior |
| --- | --- |
| ZooKeeper detection | Matches Java main classes `QuorumPeerMain` / `ZooKeeperServerMain` and reads `zookeeper-x.y.z.jar` from `-cp`/`-classpath`/`--class-path`. Reported as service `zookeeper` under Middleware with exact PID-owned ports (e.g. 2181). |
| MANIFEST version fallback | When a JAR filename has no version (such as `apollo-portal.jar`), reads `META-INF/MANIFEST.MF` `Implementation-Version` read-only (handles CRLF and space-prefixed continuation lines, strips a leading `v`). Tagged `（JAR 清单）`. If the same JAR filename maps to conflicting manifest versions, it refuses to guess and keeps "version not obtained". |
| Spring Boot embedded components | Scans `BOOT-INF/lib/` entries for `tomcat-embed-core`, `log4j-core` and `log4j` 1.x only (excludes `log4j-api`, `log4j-over-slf4j`, etc.). Shown in row tooltips, in the read-only **内嵌组件** field of the review dialog, and in the **内嵌组件** column of the detailed export. Never mixed into purpose or ledger version cells. |
| Native binary package lookup | Resolves rpm/dpkg package ownership for running `redis-server`, `mysqld`, `mariadbd`, `mongod`, `memcached`, `httpd`/`apache2`, `haproxy`, `caddy` binaries, filtered by a package-name allowlist. Tagged `（运行文件所属包）` and takes precedence over generic installed-package metadata. |
| RabbitMQ process attribution | Maps `beam.smp` listening ports to `rabbitmq-server` **only when** that process executable belongs to the `rabbitmq-server` package (prevents mislabeling other Erlang apps such as ejabberd). |
| Node.js runtime | Detects `node`/`nodejs` under Middleware (visible in the default view). Version evidence order: running path clue (`.nvm/versions/node/vX.Y.Z` or `node-vX.Y.Z...`) > running binary's owning package > installed package, with matching evidence tag. |
| Ledger three-column export | **导出服务清单** now offers either the exact three ledger columns or the five-column detailed report. |
| PowerShell 5.1 packaging | `Package.ps1` and `qa/ReleaseSmoke.ps1` run on both Windows PowerShell 5.1 and PowerShell 7. |

### Read-only JAR inspection on the target

- Uses `unzip -p` / `unzip -l` when `unzip` is installed; otherwise falls back to `python3` / `python` standard-library `zipfile`.
- If neither tool exists, collection continues and the run log notes `目标机缺少 unzip 或 Python，未读取 JAR 清单与内嵌组件版本`.
- When the `timeout` utility exists, each zip read is bounded to 5 seconds. Nothing is extracted to disk.
- After inode deduplication, at most **32 unique JARs** are inspected for manifests and at most **512 embedded-library entries** are returned per host. Limits emit explicit truncation warnings in the log.

## Version evidence and 无 ("none")

The UI **服务版本** (Service version) column keeps evidence tags such as `（运行文件所属包）` (running file's package), `（运行路径线索）` (running path clue), `（JAR 清单）` (JAR manifest), `（类路径 JAR 文件名）` (classpath JAR filename), `（JAR 文件名）` (JAR filename), `（运行时）` (runtime metadata) and `（安装包）` (installed package).

In **复制服务** and the **ledger three-column export**, routine evidence tags are stripped and Enterprise Linux package release tags are cleaned (e.g. `6.2.7-1.el7` becomes `6.2.7`):

- Example: `kafka版本：3.9.0 端口：9092` ("kafka version: 3.9.0 port: 9092"), `apollo-portal版本：1.9.2 端口：8070`, `redis版本：6.2.7 端口：6379`.
- **无** means "no value reported / not applicable". For example, `kafka版本：无 端口：9192` means a broker main class was seen without a version; `端口：无` means no dedicated listener port could be attributed (shared Java ports described as `见各应用或本机端口` are also rendered as `无`).
- **Warnings that matter are kept**: tags like `（磁盘候选，非运行证据）` ("on-disk candidate, not runtime proof") are deliberately preserved in copied text so a stale binary on disk is not mistaken for a running version.

## Copy, export and pasting into a ledger

### Option 1: **复制服务** (Copy services) — two columns, instant paste

1. Set the desired host/category/search filter (copying always uses the current filtered rows).
2. Click **复制服务**. The clipboard holds a tab-separated two-column table, one row per host:
   - Left cell: service names, newline-separated within the cell.
   - Right cell: matching `<service>版本：<version or 无> 端口：<port or 无>` lines — **the line count and order exactly match the left cell**.
3. Paste into Excel (`Ctrl+V`):
   - To fill ledger columns **运行服务** and **服务版本**, paste into two adjacent target columns and enter/merge **服务用途概述** separately.
   - Because both cells wrap by the exact same number of lines, they stay aligned row-for-row in Excel (you can also use the merge-and-center approach for shared host cells in your ledger).
   - The clipboard carries both an HTML table (used by Excel/WPS, with `<br>` line breaks inside cells) and plain-text Markdown (visible as `| ... | ... |` when pasted into Notepad). Paste directly into worksheet cells, not into the formula bar.

### Option 2: **导出服务清单** (Export service list) — CSV or XLSX

Click **导出服务清单** to choose a format for all currently filtered services:

| Option (Chinese label) | Columns | Best for |
| --- | --- | --- |
| **台账三列** (Ledger 3 columns, default) | `运行服务` (Service), `服务用途概述` (Purpose summary), `服务版本` (Version + port) | Pasting straight into ledger columns (e.g. J/K/L). Purpose contains only the description — **no port text mixed in**. Version cell is concise (`<name>版本：<ver> 端口：<ports>`). |
| **详细五列** (Detailed 5 columns) | `服务器名称` (Host), `运行服务` (Service), `服务用途概述` (Purpose summary), `服务版本` (Version with evidence tag), `内嵌组件` (Embedded components) | Archiving audit evidence. Note that purpose here appends `（监听端口 …）` and version retains its evidence tag. |

Formats:
- `.xlsx`: cells formatted as text (`numFmtId=49`), frozen header row, so versions like `1.9.2` are never converted to numbers/dates.
- `.csv`: UTF-8 with BOM for clean Excel opening; values starting with `+`, `-`, `=` or `@` are prefixed with `'` to prevent formula injection.

On the **本机端口** tab, the export button writes the port-detail table instead.

## Local ports and bind scope

The **本机端口** tab lists all observed TCP `LISTEN` sockets and unconnected UDP bindings independently of service category filters.

- **绑定范围 (Bind scope)**:
  - `通配绑定` (Wildcard bind): bound to `*`, `0.0.0.0` or `::` (all interfaces).
  - `回环地址` (Loopback only): `127.0.0.1` or `::1` (not reachable from remote hosts).
  - `指定地址或接口` (Specific address/interface): a specific NIC address or scoped link-local address (e.g. `fe80::1%eth0`).
- **所属进程 (Owning process)**: process short name from `ss`/`netstat` or `/proc/net`. With an unprivileged SSH account, the kernel may hide ownership of other users' sockets (`-`). **The port is still reported.**
- Local binding does not prove external reachability: host firewalls (iptables/firewalld), cloud security groups and container NAT rules all filter traffic. The tool **never port-scans**; it reads the target's own socket table only.

## Security and privacy boundaries

- **Strictly read-only**: no `sudo`, no service start/stop, no configuration changes, no temporary files written on targets, no scanning of other hosts.
- **Never executes inspected programs**: Java versions come from JDK `release` files or packages; JAR versions from filenames or zip manifests; embedded libs from zip entry names; Nginx versions from binary string data. It never runs `java -jar`, `java -version` or inspected binaries.
- **Command lines and secrets stay on the target**: `/proc/<pid>/cmdline` is parsed in memory on the Linux host. Only allowlisted structured fields are returned: service identifiers, versions, embedded library names/versions, package names/versions, local listen addresses/ports and process short names. **Full command arguments, directory paths and environment variables are never sent back, and application config files are not read.** Your SSH password is used only by SSH.NET for authentication and is never passed to shell commands.
- **Audit trail**: SSH logins and reading `/proc` or package databases are normal admin actions and may appear in target audit logs.

## Local credentials and settings

- Settings and SSH passwords are encrypted with Windows **DPAPI (CurrentUser scope)** and bound to host context (name, OS, address, port, username). Default file:
  `%LOCALAPPDATA%\EnterpriseServerInspector\hosts.dpapi`
  It can only be decrypted by the **same Windows user on the same Windows machine**.
- **清除凭据** (Clear credentials) removes the stored password for the selected host only.
- **Full reset**: exit the app first (single-instance mutex `Local\LinuxInventory.Desktop.1`) and delete `hosts.dpapi`. The next launch starts empty. This never changes server-side passwords.
- **导入旧版** (Import previous version) merges Linux entries from an older `.dpapi` file and skips already-configured hosts or duplicate addresses.
- **Isolated profile for testing**: run `LinuxInventory.exe --profile "D:\test\profile.dpapi"` to use a separate settings file without touching your main profile.
- Keep `.dpapi` profiles, exported real inventories, screenshots and `qa/` outputs out of the repository (covered by `.gitignore`).

## Windows Server script

In an approved RDP session, open Windows PowerShell 5.1 or PowerShell 7, place [Show-RunningServices.ps1](Show-RunningServices.ps1) in an approved directory and run:

```powershell
.\Show-RunningServices.ps1
.\Show-RunningServices.ps1 -AdditionalServiceNames 'ExampleWorker','ExampleApi*'
```

- `-AdditionalServiceNames` matches extra Windows service names (wildcards supported).
- Needs neither WinRM nor a desktop-client connection. It prints to the PowerShell window and writes no files on the target.
- Default mode reads local services, processes, TCP listeners and version metadata (file versions, JAR manifests, JDK `release` files, dotnet runtime directories). External probes (`$EnableExternalVersionProbe = $false`) are off by default, so commands like `java -version` and `docker` are not executed unless you explicitly opt in.
- If versions or ports are missing, check the session account's read permissions on service binaries. Follow your organization's execution policy.

## Build and test from source

Requirements:
- Windows x64 with **.NET 10 SDK** (exact package versions pinned in `packages.lock.json`).
- **Windows PowerShell 5.1 or PowerShell 7** for `Package.ps1` and `qa/ReleaseSmoke.ps1`.
- Git Bash for `RuntimeTests.sh`.

Standard workflow (PowerShell):

```powershell
dotnet restore --locked-mode --packages .packages
dotnet build -c Debug --no-restore --packages .packages -p:DefineConstants=QA
# WinExe self-test: verify qa/tests.log contains only PASS lines
& './bin/Debug/net10.0-windows/win-x64/LinuxInventory.exe' '--self-test'
Get-Content ./qa/tests.log | Where-Object { -not $_.StartsWith('PASS ') }
dotnet publish -c Release --no-restore --packages .packages -o ./artifacts/v1.3.12
./Package.ps1 -PackagesDirectory '.packages'
./qa/ReleaseSmoke.ps1 -Version 1.3.12 -Isolated
./qa/WindowsScriptTests.ps1
```

Simulated Linux collection test (connects to no real hosts) in Git Bash:

```bash
bash RuntimeTests.sh
```

Tests cover strict protocol validation, evidence precedence, MANIFEST conflict suppression, embedded library filtering, exact PID-to-port mapping, negative privacy assertions (paths/passwords must not leak), and launch/normal-exit smoke checks of the single-file executable. `Package.ps1` emits `THIRD-PARTY-NOTICES.txt` and `SHA256.txt` into `artifacts/v1.3.12`.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| Version is `无` or `未取得应用版本` | Unversioned JAR filename without `Implementation-Version` in MANIFEST, conflicting manifest versions for the same JAR filename, or insufficient permission to read another user's JAR/binary. Check the **运行日志** (Run log) tab for specific `WARN` explanations. |
| Log mentions missing `unzip` and Python | systemd services and ports are unaffected; only MANIFEST and embedded Tomcat/log4j reads are skipped. Installing `unzip` on the target (via your change process) enables them on the next run. |
| Embedded components box is empty | Not a Spring Boot fat JAR (e.g. plain JAR, WAR on external Tomcat, non-Java process), missing zip tools, or beyond the 32-JAR per-host inspection cap. |
| Port owner shows `-` | Unprivileged SSH account cannot read socket-to-process ownership for other users' sockets; the port itself is accurate. This is expected — do not switch to root just to resolve owner names. |
| Test connection reports fingerprint mismatch | Confirm whether the host was rebuilt or re-keyed before updating the saved fingerprint. Never blindly accept a changed key. |
| Excel cannot save export | Close the already-open file in Excel and retry. Exports write to a temp file and atomically move it into place, so failures do not leave half-written files. |

Licensed under the repository's [MIT license](LICENSE).
