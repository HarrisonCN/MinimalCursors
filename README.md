# MinimalCursors · Cursor Concept 3 极简流光动态鼠标指针套件（已基本适配所有形态，所以不再更新，若有未适配的形态请于yokarsleep@gamil.com联系我增加）

一套面向 Windows 10 / 11 的高质感全动态鼠标指针套件，包含 **4 套配色主题 × 40 个全动态角色 × 4 档 DPI 原生尺寸（`32 / 40 / 48 / 64px`）**，并附带无侵入式的**文档/应用扩展指针覆盖引擎**与**同色系极简流光粒子拖尾特效**。

![Cursor Concept 3 Animated Showcase](concept3_animated.svg)

---

## 核心特性

- **全 40 角色全动态（`.ani` + `.cur` 回退）**：
  - **17 个 Windows 系统标准角色**：正常选择、帮助选择（渐进书写 `?` 弹跳）、后台运行（流沙翻转沙漏）、忙、精确选择、文本选择 I-Beam、手写输入、不可用（渐进书写红 `×` 弹跳）、四向缩放、四向移动、候选箭头、链接手型、位置选择、个人选择（含 Windows 11 `Person` 槽位加载修复）。
  - **23 个文档与高频编辑扩展角色**：右上指向行选择箭头 `↗`、表格左右列宽拉伸 `←||→`、表格上下行高拉伸 `↑=↓`、竖排文字、双击隐藏空白 `↓=↑` / 显示空白 `↑=↓`（横向与纵向 4 套）、拖放移动/复制/链接、格式刷、表格选格空心十字、放大/缩小镜、抓手/抓取、表格选列/选行四向箭头、图形旋转、橡皮擦、图片裁剪。
- **像素级锐利边缘与零外泄**：
  - 全角色采用 SDF 几何建模 + 单过渡带纯色描边（`stroke_w ≥ 1.2` 等比缩放）+ 边缘 2px 内 8×8 预乘 Alpha 超采样。
  - 默认 `halo_w = 0`，最外层即纯色描边，彻底消除白边外泄；仅保留柔和深色投影（`alpha ≤ 0.15`）。
  - 每帧原生内嵌 **`32 / 40 / 48 / 64px`** 四档尺寸（对应 100% / 125% / 150% / 200% 缩放），热点等比缩放取整。
- **4 套精选配色主题**：
  - `Concept-Mint`（薄荷流光 · 推荐）
  - `Concept-Yogurt`（冰川青蓝）
  - `Concept-Dark`（曜石暗夜）
  - `Concept-Light`（纯净云白）
- **无侵入式扩展指针覆盖 + 独立粒子拖尾（`CursorTrail.exe`）**：
  - 不修改第三方软件文件、不注入 DLL；17 个系统原生指针保持 **0 延迟硬件直通**。
  - 内置 395 个多 DPI（32/40/48/64px）精准像素指纹 + 通用几何识别器，自动覆盖 **WPS Office、Microsoft Word、RichEdit、OLE 拖放、Chrome、Edge、飞书**等应用的私有指针（如左侧行选择「右上指向 `↗`」、表格上下左右拉伸、「双击隐藏/显示空白」、格式刷、抓手等）。
  - 扩展覆盖与粒子拖尾完全解耦，可独立开关；自动避让管理员提权窗口并具备多级防丢失保护。

---

## 快速开始（开箱即用）

1. 点击本页右上角 **`Code` → `Download ZIP`** 下载并解压到本地任意路径。
2. 双击 **`一键安装并切换主题.bat`**，按提示选择主题即可一键安装并生效。
3. 常用独立开关脚本与快捷键：
   - 双击 **`开关文档扩展指针覆盖.bat`** 或按 **`Alt + E`**：一键开启/暂停文档与应用扩展指针覆盖（可不开拖尾、仅开覆盖）。
   - 双击 **`开关鼠标拖尾特效.bat`** 或按 **`Alt + T`**：一键开启/暂停粒子拖尾特效。
   - 按 **`Alt + Y`**：切换拖尾样式（圆润珠链 / 流光丝带 / 星尘微粒）。
   - 双击 **`恢复系统默认指针.bat`**：随时一键还原 Windows 默认指针并退出助手。

---

## 从源码重新构建

本项目零第三方依赖：

- **重新生成全部 4 套主题指针（Python 3）**：
  ```powershell
  python generate_cursors.py
  # 可选双圈高对比描边模式：
  python generate_cursors.py --dual-outline
  ```
- **重新编译 `CursorTrail.exe`（Windows 自带 .NET Framework 4 `csc.exe`）**：
  ```powershell
  C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /out:CursorTrail.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll CursorTrail.cs
  ```

---

## 目录说明

- `Concept-Light/`、`Concept-Dark/`、`Concept-Mint/`、`Concept-Yogurt/`：4 套主题成品指针（各含 40 个 `.ani`、40 个 `.cur` 及 `Install.inf`）
- `generate_cursors.py`：40 角色 SDF 渲染与 `.cur`/`.ani` 打包生成器
- `CursorTrail.cs` / `CursorTrail.exe`：文档扩展指针覆盖引擎与粒子拖尾托盘助手
- `Apply-Theme.ps1` 与 `*.bat`：一键安装、切换、开关与恢复脚本
- `preview.html`、`concept3_animated.svg`、`concept3_showcase.png`：交互与静态预览文件
