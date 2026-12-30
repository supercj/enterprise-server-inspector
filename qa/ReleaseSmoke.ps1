param([int]$PreviousTestId = 0,[string]$Version = '1.3.12',[switch]$Isolated)
$ErrorActionPreference='Stop'
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class InventorySmokeWindows {
    delegate bool Callback(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    public static Dictionary<IntPtr,string> ForProcess(int process) {
        var matches = new Dictionary<IntPtr,string>();
        EnumWindows((window, state) => {
            int owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == process) {
                var caption = new StringBuilder(512);
                if (GetWindowText(window, caption, caption.Capacity) != 0) matches.Add(window, caption.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return matches;
    }
}
'@
$exe=(Resolve-Path -LiteralPath "artifacts/v$Version/LinuxInventory.exe").Path
if($PreviousTestId){
    $previous=Get-Process -Id $PreviousTestId -ErrorAction SilentlyContinue
    if($previous -and $previous.Path -eq $exe -and $previous.StartTime -ge (Get-Date).AddMinutes(-20)){
        $windows=[InventorySmokeWindows]::ForProcess($previous.Id)
        foreach($window in $windows.GetEnumerator()){
            if($window.Value -like "*Linux*$Version*" -and ![InventorySmokeWindows]::IsWindowVisible($window.Key)){
                [void][InventorySmokeWindows]::PostMessage($window.Key,16,0,0)
                if($previous.WaitForExit(10000) -and $previous.ExitCode -eq 0){
                    "Verified main window $($window.Value) and normal exit of the previous test process"
                    exit 0
                }
            }
        }
    }
}
if(Get-Process -Name LinuxInventory -ErrorAction SilentlyContinue){throw 'An inventory instance is already running. A second instance was not launched.'}
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $PSScriptRoot 'bundle-smoke'
$launch=@{FilePath=$exe;WindowStyle='Hidden';PassThru=$true}
if($Isolated){
    $profile=Join-Path $PSScriptRoot ("smoke-"+[Guid]::NewGuid().ToString("N")+".dpapi")
    $launch.ArgumentList=@('--profile',('"{0}"' -f $profile))
}
$p=Start-Process @launch
try {
    $deadline=[DateTime]::UtcNow.AddSeconds(25)
    do {
        Start-Sleep -Milliseconds 250
        if($p.HasExited){throw "Application exited before startup with code $($p.ExitCode)"}
        $windows=[InventorySmokeWindows]::ForProcess($p.Id)
        $main=$windows.GetEnumerator() | Where-Object Value -Like "*Linux*$Version*" | Select-Object -First 1
    } until ($main -or [DateTime]::UtcNow -gt $deadline)
    if(!$main){throw "V$Version main window did not appear. Observed captions: $($windows.Values -join ', ')"}
    "Verified main window $($main.Value)"
    if(![InventorySmokeWindows]::PostMessage($main.Key,16,0,0) -or !$p.WaitForExit(10000)){throw "The V$Version test window did not close normally"}
    if($p.ExitCode -ne 0){throw "Unexpected exit code $($p.ExitCode)"}
    'Verified normal exit code 0'
    if($Isolated -and (Test-Path -LiteralPath $profile)){throw 'Startup unexpectedly wrote a settings file.'}
} finally {
    if(!$p.HasExited){
        foreach($window in [InventorySmokeWindows]::ForProcess($p.Id).Keys){[void][InventorySmokeWindows]::PostMessage($window,16,0,0)}
        if(!$p.WaitForExit(3000)){$p.Kill(); $p.WaitForExit()}
    }
}
