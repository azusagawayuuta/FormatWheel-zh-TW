# 打包格式輪盤 Windows 版 → 交付\格式輪盤-Windows-1.0.zip
# 用法：powershell -ExecutionPolicy Bypass -File .\package.ps1 [-Out 暫存資料夾] [-Zip 輸出zip]
# 暫存的展開資料夾放在 OneDrive 之外（1 GB 以上的小檔案，避免同步）；只有最後的 zip 放進專案的「交付」資料夾。
param(
  [string]$Out = "$env:USERPROFILE\FormatWheel-dist",
  [string]$Zip = (Join-Path $PSScriptRoot "交付\格式輪盤-Windows-1.0.zip")
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$stage = Join-Path $Out "格式輪盤"
$zip = $Zip

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
if (Test-Path $zip) { Remove-Item -Force $zip }

Write-Host "1/4 dotnet publish"
dotnet publish "$root\src\FormatWheel.Windows" -c Release -o $stage -nologo -v q -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw "publish 失敗" }
# 套件附帶的除錯符號和匯入程式庫，執行時用不到
Get-ChildItem $stage -File | Where-Object { $_.Extension -in ".pdb", ".lib" } | Remove-Item -Force

Write-Host "2/4 精簡 LibreOffice（只在發佈複本上）"
$lo = Join-Path $stage "Tools\LibreOffice"
if (-not (Test-Path "$lo\program\soffice.com")) { throw "Tools 不完整：先執行 setup-tools.ps1 從 downloads 重建 Tools" }
Get-ChildItem "$lo\share\extensions" -Directory -Filter "dict-*" | Where-Object Name -ne "dict-en" | Remove-Item -Recurse -Force
Get-ChildItem "$lo\program\resource" -Directory | Where-Object Name -notin "common", "zh_TW", "zh_CN", "en_GB" | Remove-Item -Recurse -Force
if (Test-Path "$lo\help") { Remove-Item -Recurse -Force "$lo\help" }

Write-Host "3/4 說明文件與 FFmpeg 原始碼（LGPL）"
Copy-Item "$root\發佈文件\*.txt" $stage
$src = Join-Path $stage "原始碼"
New-Item -ItemType Directory -Force $src | Out-Null
Copy-Item "$root\downloads\ffmpeg-9.1.tar.xz" $src

Write-Host "4/4 壓縮"
# 不用 Windows 內建 tar：它用系統語系編碼（Big5 等）寫檔名、又不標 UTF-8，日文 Windows 或 Mac 解開會變亂碼。
# 逐檔加入：路徑分隔用「/」（Mac 才認得資料夾），編碼必須是 [Text.Encoding]::UTF8 本身，.NET Framework 才會設定 UTF-8 旗標（bit 11）。
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
$base = Split-Path $stage
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create, [Text.Encoding]::UTF8)
try {
  foreach ($f in Get-ChildItem $stage -Recurse -File) {
    $name = $f.FullName.Substring($base.Length + 1).Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
  }
}
finally { $archive.Dispose() }

$mb = [math]::Round((Get-Item $zip).Length / 1MB)
Write-Host "完成：$zip（$mb MB）"
