# 格式輪盤 FormatWheel — 繁體中文版（Windows ＋ Mac）

拖著檔案按一下 Shift，螢幕上出現輪盤；朝格子方向拖過去、放開，就把檔案轉好存在原檔旁邊。

這是 [Elise616/FormatWheel](https://github.com/Elise616/FormatWheel)（macOS，MIT）的繁體中文版與 Windows 移植版。Windows 版，照 Swift 原始碼一比一改寫成 C#（.NET 10、WPF、SkiaSharp）。輪盤外觀、GTA 風格圖示、音效和轉檔功能都和 Mac 版相同。

## 下載
- **Windows**：`FormatWheel-Windows-1.0.zip`
- **Mac**（繁體中文版，macOS 14 以上）：`FormatWheel-Mac-zh-TW-1.0.0.zip`，原始碼在 `mac/`。第一次開啟被擋時，見 `mac/README.md` 的「安裝」。

都在 [Releases v1.0](https://github.com/azusagawayuuta/FormatWheel-Windows/releases/tag/v1.0)。Windows 版解壓縮後雙擊 `FormatWheel.exe`：

- 不用另外安裝 .NET、FFmpeg 或 LibreOffice，全部都在 `Tools` 資料夾裡。
- 使用方法見 `發佈文件/使用說明.txt`。

## 專案結構
| 路徑 | 說明 |
|---|---|
| `mac/` | Mac 繁體中文版 Swift 原始碼（Windows 版以它為準） |
| `src/FormatWheel.Core` | 跨平台引擎與畫面（Skia） |
| `src/FormatWheel.Windows` | WPF + 系統匣外殼 |
| `src/FormatWheel.MacTest` | 在 Mac 上測試 Core 用的主控台 |
| `發佈文件/` | 使用說明、測試清單、第三方授權（會打包進 zip） |
| `setup-tools.ps1` | 從 `downloads/` 準備 `Tools`（FFmpeg、LibreOffice、摳圖模型） |
| `package.ps1` | publish 並打包成 zip |

`downloads/`（LibreOffice msi、FFmpeg LGPL 建置與原始碼、isnet-general-use.onnx）太大，沒有放進 repo；來源見 `發佈文件/第三方元件與授權.txt`。

## 授權
- 本專案：MIT（見 `LICENSE`，保留原作 Elise616 的著作權聲明）。
- 附帶的 FFmpeg（LGPL）、LibreOffice（MPL 2.0）、IS-Net 模型（Apache 2.0）等依各自授權，見 `發佈文件/第三方元件與授權.txt`。
