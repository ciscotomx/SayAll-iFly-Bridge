$ErrorActionPreference = "Stop"
$csc = Get-ChildItem "$env:WINDIR\Microsoft.NET\Framework64\v4.0*\csc.exe" | Select-Object -First 1 -ExpandProperty FullName
if (-not $csc) {
    throw "未找到 .NET Framework 4.0 csc.exe 编译器。"
}

$wpf = Join-Path (Split-Path $csc -Parent) "WPF"
$cs = Join-Path $PSScriptRoot "SayAlliFlyBridge.cs"
$outExe = Join-Path $PSScriptRoot "SayAlliFlyBridge.exe"

& $csc /nologo /target:winexe /optimize+ /utf8output /out:$outExe `
    /reference:"System.Windows.Forms.dll,System.Drawing.dll,System.Runtime.Serialization.dll,$wpf\UIAutomationClient.dll,$wpf\UIAutomationTypes.dll,$wpf\WindowsBase.dll" `
    $cs

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Host "编译成功: $outExe"
