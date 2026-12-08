# 從 downloads 重建 Windows 版的 Tools 資料夾（ffmpeg、LibreOffice、摳圖模型）。在 Windows 上打包前先跑一次。
# 用法：powershell -ExecutionPolicy Bypass -File .\setup-tools.ps1 [-Dest 其他位置]
param([string]$Dest = (Join-Path $PSScriptRoot "Tools"))
$ErrorActionPreference = "Stop"
$dl = Join-Path $PSScriptRoot "downloads"
$tmp = Join-Path $env:TEMP "FormatWheel-tools-$(Get-Random)"
New-Item -ItemType Directory -Force $Dest, $tmp | Out-Null
try {
  Write-Host "1/3 ffmpeg"
  Expand-Archive (Join-Path $dl "ffmpeg-win64-lgpl.zip") "$tmp\ff" -Force
  $exe = Get-ChildItem "$tmp\ff" -Recurse -Filter ffmpeg.exe | Select-Object -First 1
  if (-not $exe) { throw "zip 裡找不到 ffmpeg.exe" }
  $ff = New-Item -ItemType Directory -Force "$Dest\ffmpeg"
  Copy-Item $exe.FullName, (Join-Path $exe.DirectoryName "ffprobe.exe") $ff
  $license = Get-ChildItem "$tmp\ff" -Recurse -Filter "LICENSE*" | Select-Object -First 1
  if ($license) { Copy-Item $license.FullName "$ff\LICENSE.txt" }

  Write-Host "2/3 LibreOffice（msiexec /a，不需要系統管理員）"
  $msi = Join-Path $dl "LibreOffice-Windows-x64.msi"
  $p = Start-Process msiexec.exe -ArgumentList "/a `"$msi`" /qn TARGETDIR=`"$tmp\lo`"" -Wait -PassThru
  if ($p.ExitCode -ne 0) { throw "msiexec 失敗（$($p.ExitCode)）" }
  $soffice = Get-ChildItem "$tmp\lo" -Recurse -Filter soffice.com | Select-Object -First 1
  if (-not $soffice) { throw "解出來的 LibreOffice 找不到 soffice.com" }
  $loRoot = Split-Path $soffice.DirectoryName
  if (Test-Path "$Dest\LibreOffice") { Remove-Item -Recurse -Force "$Dest\LibreOffice" }
  Move-Item $loRoot "$Dest\LibreOffice"

  Write-Host "3/3 摳圖模型"
  New-Item -ItemType Directory -Force "$Dest\models" | Out-Null
  Copy-Item (Join-Path $dl "isnet-general-use.onnx") "$Dest\models"
}
finally { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }

foreach ($f in "ffmpeg\ffmpeg.exe", "ffmpeg\ffprobe.exe", "LibreOffice\program\soffice.com", "models\isnet-general-use.onnx") {
  if (-not (Test-Path (Join-Path $Dest $f))) { throw "缺少 $f" }
}
Write-Host "完成：$Dest"
