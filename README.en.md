# Enterprise Server Inspector

[简体中文](README.md) · [Downloads](https://github.com/supercj/enterprise-server-inspector/releases)

A Windows x64 desktop tool for inventorying running services, versions and local listeners on Linux hosts over SSH. For Windows servers, run the separate [PowerShell script](Show-RunningServices.ps1) inside the target server's Remote Desktop session. The interface and report labels are in Chinese.

## Linux desktop client

1. Download `LinuxInventory.exe` from [v1.3.10](https://github.com/supercj/enterprise-server-inspector/releases/tag/v1.3.10) and run it. The executable is self-contained and requires no archive extraction or separate .NET installation. To verify it, run `Get-FileHash .\LinuxInventory.exe -Algorithm SHA256` and compare against `SHA256.txt` on the same release page.
2. The host list starts empty. Use **添加服务器** (Add host) or **导入清单** (Import list) with the [CSV template](hosts.example.csv). Group values are `生产` (production), `测试` (test) and `其他` (other). Enter the IP address or hostname, SSH port, username and password for each host in the app. The CSV importer rejects password columns.
3. Get the SSH host key's SHA256 fingerprint from a trusted inventory, the management console or your server administrator. Save the settings and choose **测试连接** (Test connection). Confirm the fingerprint only when it matches the independent record. Investigate unexpected key changes before updating a host.
4. Select one or more hosts and click **批量查询** (Batch query). The default view shows applications and middleware. Use the category filter to include operations, system and unclassified services. Selecting a host also scopes the service and port views. Click **当前服务器** (Current host) to return to all results.
5. **复制服务** (Copy services) copies the current selection as a two-column table with one row per host. The right column contains lines such as `kafka版本：3.9.0 端口：9092` (Kafka version 3.9.0, port 9092). CSV and XLSX exports are also available.

Enable **补充应用进程** (Include application processes) in Settings to identify supported applications that run outside systemd services, including Java JARs, Kafka brokers and Nacos. You can provide additional process short names. Version labels distinguish runtime metadata, installed packages and filename evidence. Missing details stay marked. In copied output, **无** means no value was reported for that field. Double-click a service to review its details locally.

**本机端口** (Local ports) lists listening TCP sockets and unconnected UDP bindings separately. Limited permissions can hide process ownership. Network reachability also depends on firewall, container and access rules. Collection reads local metadata without scanning the network, invoking sudo, launching inspected programs or changing service state. SSH access and reads may appear in normal audit logs.

### Local credentials

Host settings and passwords use Windows DPAPI under the current Windows account. The default file is `%LOCALAPPDATA%\EnterpriseServerInspector\hosts.dpapi`. Select a host and choose **清除凭据** (Clear credentials) to remove only its stored password. To reset all settings and reviews, exit the app before deleting that file. These actions leave server passwords unchanged.

Older profiles are left in place. To migrate, use **导入旧版** (Import previous version) under the same Windows account and explicitly select the old `.dpapi` file. The importer merges Linux entries and skips configured hosts and duplicate addresses. Keep profiles, exported inventory and screenshots out of the repository.

## Windows Server

Open Windows PowerShell 5.1 or PowerShell 7 in an approved RDP session. Place [Show-RunningServices.ps1](Show-RunningServices.ps1) in an approved location and run it:

```powershell
.\Show-RunningServices.ps1
.\Show-RunningServices.ps1 -AdditionalServiceNames 'ExampleWorker','ExampleApi*'
```

Use the second form to include additional Windows service names. Wildcards are supported. The script does not require WinRM or a desktop-client connection. It reads local services, processes, TCP listeners and version metadata, then prints a report to PowerShell. External version probes are disabled by default. If a version or port is missing, check the detailed output and the session's read permissions. Follow your organization's script execution policy.

## Build from source

Install the .NET 10 SDK on Windows x64. The release smoke test and executable verification script use PowerShell 7.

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

For simulated Linux collection tests, run `bash RuntimeTests.sh` in Git Bash. Tests require no production hosts or credentials. The release includes third-party notices and SHA256 checksums. The repository's existing [MIT license](LICENSE) applies.
