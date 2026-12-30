# Enterprise Server Inspector · 服务盘点助手

[English guide](README.en.md) · [下载页面](https://github.com/supercj/enterprise-server-inspector/releases)

在 Windows x64 桌面上批量通过 SSH 盘点 Linux 服务器的运行服务、用途、版本和本机监听端口。Windows 服务器使用独立的 [PowerShell 脚本](Show-RunningServices.ps1)，在目标机的远程桌面会话内运行。

## Linux 桌面端

1. 从 [v1.3.10](https://github.com/supercj/enterprise-server-inspector/releases/tag/v1.3.10) 下载 `LinuxInventory.exe` 并双击。它是独立的 Windows x64 成品，无需解压或另装 .NET。可用 `Get-FileHash .\LinuxInventory.exe -Algorithm SHA256` 与同页的 `SHA256.txt` 核对。
2. 首次启动清单为空。点击「添加服务器」，或用 [CSV 模板](hosts.example.csv) 批量导入。支持 `生产`、`测试`、`其他` 分组。先用 **IP 或主机名、SSH 端口、用户名** 配置连接，再在程序里为每台主机单独输入密码。CSV 不接受密码列。
3. 从可信的运维台账、管理控制台或服务器管理员处取得 SSH **SHA256 主机指纹**。保存配置后点「测试连接」。首次弹出的指纹必须与独立来源一致。指纹更换时先向管理员核实，再更新配置及密码。
4. 勾选主机并点「批量查询」。默认显示业务服务和中间件，可在分类菜单里显示运维、系统和待确认项。选择左侧某台主机时，服务和端口会切到该主机。点击「当前服务器」可切回全部结果。
5. 「复制服务」将当前筛选结果按主机整理为两列，每台一行。右列格式为 `kafka版本：3.9.0 端口：9092`，同一主机的多个服务在单元格内换行。可导出 CSV 或 XLSX。

「设置」中的「补充应用进程」可识别未注册为 systemd 服务的应用，例如 Java JAR、Kafka 服务端和 Nacos。可按需填写额外的进程短名。版本来源可能是运行文件、JDK 元数据、软件包或文件名，界面会标注证据。缺少证据时保留提示，复制中的「无」表示该字段未取得或该行没有独立汇总。双击服务可在本机校对。

「本机端口」列出 TCP 监听和未连接的 UDP 绑定，可独立导出。低权限账号有时只能看见端口，无法核对归属。防火墙、容器网络和访问策略会影响网络可达性。工具只读取本机绑定，不扫描其他端口，不使用 sudo，不启停服务，也不启动被检测的程序。SSH 登录和读取操作可能留下正常的审计日志。

### 本机凭据

新版使用 Windows 当前用户的 DPAPI 加密保存配置和密码，默认文件为 `%LOCALAPPDATA%\EnterpriseServerInspector\hosts.dpapi`。选择主机后点「清除凭据」可移除该主机的本地密码。要重置整个清单和校对，请先退出程序，再删除上述文件。此操作不会更改服务器密码。

旧配置原样保留。需要迁移时，在同一 Windows 用户下点击「导入旧版」并显式选择原 `.dpapi` 文件。导入只合并 Linux 配置，跳过已维护主机和重复地址。请勿提交配置文件、导出结果或运行截图。

## Windows 服务器

在允许的 RDP 会话内打开 Windows PowerShell 5.1 或 PowerShell 7，将 [Show-RunningServices.ps1](Show-RunningServices.ps1) 放到组织批准的位置，然后运行：

```powershell
.\Show-RunningServices.ps1
.\Show-RunningServices.ps1 -AdditionalServiceNames 'ExampleWorker','ExampleApi*'
```

第二行按 Windows 服务名补充查询，支持通配符。桌面程序无需连接 Windows 服务器，脚本不需要 WinRM。默认只读本机服务、进程、TCP 监听及版本元数据，结果输出到 PowerShell 窗口。外部版本探测默认关闭。版本或端口未取得时，检查账号的读取权限及详细输出。执行策略受组织管理时，请使用批准的方式运行。

## 从源码构建

在 Windows x64 上安装 .NET 10 SDK。测试脚本 `qa/ReleaseSmoke.ps1` 和成品校验脚本 `Package.ps1` 使用 PowerShell 7。

```powershell
dotnet restore --locked-mode --packages .packages
dotnet build -c Debug --no-restore -p:DefineConstants=QA
$p = Start-Process './bin/Debug/net10.0-windows/win-x64/LinuxInventory.exe' -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
Get-Content ./qa/tests.log
if ($p.ExitCode) { throw 'QA failed' }
dotnet publish -c Release --no-restore -o ./artifacts/v1.3.10
./Package.ps1
./qa/ReleaseSmoke.ps1 -Version 1.3.10 -Isolated
./qa/WindowsScriptTests.ps1
```

在 Git Bash 中执行 `bash RuntimeTests.sh` 可验证模拟的 Linux 采集。QA 不连接真实服务器。成品发布时一并提供第三方许可和 SHA256 校验文件。项目沿用仓库的 [MIT 许可证](LICENSE)。
