from pathlib import Path
import hashlib
root=Path(__file__).resolve().parent
stage=root/'package'/'WeChatTimer'
stage.mkdir(parents=True,exist_ok=True)
files=[root/'src'/name for name in (
    '01-Plan.cs', '02-Webhook.cs', '03-Windows.cs', '04-Layout.cs',
    '05-Behavior.cs', '05-Dialogs.cs', '06-Tests.cs', '07-StorageTest.cs'
)]
def combine(indexes):
    return '\n\n'.join('// ' + f.stem + '\n' + f.read_text('utf-8').rstrip() for f in files if int(f.name[:2]) in indexes)
def write_win(path, text, encoding='utf-8-sig'):
    path.write_bytes((text.replace('\r\n','\n').strip('\n').replace('\n','\r\n')+'\r\n').encode(encoding))
script=r"""#requires -Version 5.1
<#
.SYNOPSIS
  群消息定时助手。默认只打开编辑窗口，不自动发送。
.DESCRIPTION
  Windows 10 / 11，Windows PowerShell 5.1，.NET Framework 4.8。
  直接在本地编译下方的 C# 代码，无需安装模块，仅在启动机器人计划后按时向企业微信提交正文。
  请使用已获授权的企业微信群机器人。
  关闭窗口即停止。日志位于 %LOCALAPPDATA%\WeComReminder\v1。
.EXAMPLE
  .\WeChatTimer.ps1
.EXAMPLE
  .\WeChatTimer.ps1 -SelfTest
  只测试调度和模拟发送，不联网。也可用 PowerShell 7 运行。
.EXAMPLE
  .\WeChatTimer.ps1 -Check
  执行离线验收和 Windows 本地加密保存测试，不联网。
#>
[CmdletBinding(DefaultParameterSetName='App')]
param(
    [Parameter(ParameterSetName='Offline')]
    [switch] $SelfTest,
    [Parameter(ParameterSetName='Windows')]
    [switch] $Check,
    [Parameter(ParameterSetName='Storage')]
    [switch] $StorageTest
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$core = @'
@@CORE@@
'@

$offline = @'
@@TEST@@
'@

$windows = @'
@@WIN@@
'@

# The self-test assembly contains no Windows implementation or GUI code.
try {
    $isDesktop = $PSVersionTable.PSEdition -eq 'Desktop'
    if ($SelfTest) {
        $code = $core + [Environment]::NewLine + $offline
        if ($isDesktop) {
            Add-Type -TypeDefinition $code -Language CSharp -ReferencedAssemblies @('System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll')
        } else {
            Add-Type -TypeDefinition $code -Language CSharp
        }
        [GroupTimer.OfflineTests]::Run()
        return
    }

    if (-not $isDesktop -or [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw '请在 Windows 中双击 Start.cmd。图形界面需要 Windows PowerShell 5.1。其他平台仅支持 -SelfTest。'
    }
    if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne [Threading.ApartmentState]::STA) {
        throw '需要 STA 窗口线程。请双击 Start.cmd，或以 powershell.exe -STA 运行此脚本。'
    }
    $refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','System.Security.dll','System.Drawing.dll','System.Windows.Forms.dll')
    $code = $core + [Environment]::NewLine + $windows
    if ($Check) { $code += [Environment]::NewLine + $offline }
    Add-Type -TypeDefinition $code -Language CSharp -ReferencedAssemblies $refs
    if ($Check) {
        [GroupTimer.OfflineTests]::Run()
        [GroupTimer.StorageTest]::Run()
    } elseif ($StorageTest) {
        [GroupTimer.StorageTest]::Run()
    } else {
        [GroupTimer.DesktopApp]::Run()
    }
} catch {
    [Console]::Error.WriteLine($_.Exception.GetBaseException().Message)
    exit 1
}
"""
script=script.replace('@@CORE@@',combine({1,2})).replace('@@TEST@@',combine({6})).replace('@@WIN@@',combine({3,4,5,7}))
write_win(stage/'WeChatTimer.ps1',script)
launcher=r"""@echo off
setlocal DisableDelayedExpansion
set "ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%ps%" (
    echo Windows PowerShell 5.1 is required.
    pause
    exit /b 1
)
"%ps%" -NoLogo -NoProfile -STA -ExecutionPolicy RemoteSigned -File "%~dp0WeChatTimer.ps1"@@OPTION@@
set "rc=%errorlevel%"
if not "%rc%"=="0" (
    echo.
    echo Unable to finish. See the message above and README.txt.
    pause
    exit /b %rc%
)
@@OK@@exit /b 0
"""
write_win(stage/'Start.cmd',launcher.replace('@@OPTION@@','').replace('@@OK@@',''),'ascii')
write_win(stage/'Check.cmd',launcher.replace('@@OPTION@@',' -Check').replace('@@OK@@','pause\n'),'ascii')
print(stage, len(script),hashlib.sha256((stage/'WeChatTimer.ps1').read_bytes()).hexdigest())


# Package only named files. No user plans, logs, development files or local paths.
from zipfile import ZipFile, ZipInfo, ZIP_STORED
write_win(stage/'README.txt', (root/'docs'/'使用说明.txt').read_text('utf-8'))
write_win(stage/'LICENSE', (root/'LICENSE').read_text('utf-8'), 'ascii')
archive = stage.parent/'WeChatTimer-v0.1.0-Windows.zip'
with ZipFile(archive, 'w') as z:
    for name in ['Check.cmd', 'Start.cmd', 'WeChatTimer.ps1', 'README.txt', 'LICENSE']:
        item = ZipInfo('WeChatTimer/' + name, (2026, 1, 1, 0, 0, 0))
        item.create_system = 0
        item.external_attr = 32
        z.writestr(item, (stage/name).read_bytes(), compress_type=ZIP_STORED)
digest = hashlib.sha256(archive.read_bytes()).hexdigest()
(archive.parent/'SHA256SUMS.txt').write_bytes((digest+'  '+archive.name+'\n').encode('ascii'))
print(digest, archive.name)
