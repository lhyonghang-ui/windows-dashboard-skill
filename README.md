# 综合数据监控 · Windows Dashboard Skill

一个可吸附在屏幕边缘的 Windows 仪表盘，把硬件状态与 AI 额度放到同一屏。面板收起时只留蓝色细边，鼠标滑过展开，移开后自动收起。

![综合数据监控实机截图](docs/dashboard.webp)

## 功能

- **硬件监控**：CPU、GPU、内存、磁盘和网络。温度、功耗与风扇等传感器读数取决于硬件、驱动和权限。
  - 磁盘读写不需要管理员权限；CPU 温度和功耗需要。没有权限时，CPU 卡片里有「显示温度和功耗」按钮，以管理员身份重启（Windows 询问一次）。
  - 「开机启动（以管理员权限）」通过任务计划程序创建登录任务，开启或关闭时询问一次，之后每次登录都直接以管理员权限启动。
- **省资源**：鼠标不在窗口上或窗口收起时，背景色块停止移动，玻璃卡片不再逐帧重绘；界面画好第一组读数后才显示窗口，启动不闪灰框。
- **屏幕吸附**：支持上、下、左、右四个方向。默认贴主屏右侧，也可拖到屏幕中间悬浮。
- **AI 用量**：同时展示短周期和周额度、已用百分比、重置时间与数据来源。Codex 另有近 7 天 Token 柱状图。

| 服务 | 数据来源 |
| --- | --- |
| ChatGPT / Codex | 自动读取本机日志的 5 小时、周额度及 Token 统计。只记录 Token 的日志条目不会清空上一笔额度 |
| Claude | 配置 Claude Code 状态栏后自动读取，也可手动录入 |
| Antigravity | 配置 Antigravity CLI 状态栏后自动读取指定配额组，也可手动录入 |
| Gemini | 手动录入账号实际显示的周期和额度 |

## 构建并运行

准备 Windows 10 或 11 x64、.NET 8 SDK 和 Node.js 20 以上。界面是 `web/` 里的网页（React + [Liquid Glass](https://liquidglass.onemorethink.dev) 液态玻璃组件），由 WebView2 显示；Windows 11 自带 WebView2 运行时，Windows 10 如缺少请从微软官网安装。

先构建界面，它会输出到 `src/WindowsDashboard/wwwroot`：

```powershell
cd web
npm install
npm run build
cd ..
```

再在仓库根目录执行：

```powershell
dotnet build .\src\WindowsDashboard\WindowsDashboard.csproj -c Release
dotnet run --project .\src\WindowsDashboard\WindowsDashboard.csproj -c Release
```

如需复制到另一台支持的电脑，生成自包含版本并保留发布目录中的所有文件：

```powershell
dotnet publish .\src\WindowsDashboard\WindowsDashboard.csproj -c Release -r win-x64 --self-contained true -o .\artifacts\win-x64
```

打开 `artifacts\win-x64\WindowsDashboard.exe`。运行自包含版本时无需额外安装 .NET。

### 修改界面

在 `web` 目录运行 `npm run dev`，用浏览器打开 http://localhost:5178 即可预览；不在仪表盘里时页面会用示例数据。改完运行 `npm run build` 再重新生成程序。

- 窗口位置、吸附收起、热键和数据读取仍在 C# 端（`MonitorForm.cs`），每 1.2 秒把数据以 JSON 发给页面；消息格式见 `web/src/bridge.ts`。
- 液态玻璃只能折射页面自己的内容，所以 AI 额度卡片下面有一条缓慢流动的彩色胶囊带（`App.tsx` 的 `Backdrop`），卡片边缘会把它们折射进来。
- `web/src/components/liquid-glass` 原样复制自 Liquid Glass（MIT），只通过属性和 className 定制。
- 旧版 GDI+ 绘制界面（`DashboardSurface.cs`、`QuotaEditor.cs`）可在 git 历史中找到。

## 使用 Codex Skill

将 [`skills/windows-dashboard`](skills/windows-dashboard/) 放进项目的 `.agents/skills/` 目录，或放到用户级的 `$HOME/.agents/skills/`。保留目录结构并让 Codex 在工作区中看到应用源码。随后可输入：

> $windows-dashboard 请在保留四边吸附与额度读取方式的前提下，把网络下载卡片改成带趋势图的版本。

## 自动接入 CLI 用量

先构建或发布仪表盘，再把示例中的路径替换为实际 EXE 路径。启动对应 CLI 后，仪表盘会在收到状态栏用量数据后自动刷新。已有自定义状态栏时，可以把仪表盘命令合并到现有命令中。

在 Claude Code 的 `~/.claude/settings.json` 中合并以下配置。也兼容原有的 [Claude 状态栏脚本](scripts/claude-statusline.ps1)。

```json
{
  "statusLine": {
    "type": "command",
    "command": "\"C:\\Tools\\WindowsDashboard.exe\" --statusline claude"
  }
}
```

在 Antigravity CLI 的 `~/.gemini/antigravity-cli/settings.json` 中合并以下配置。

```json
{
  "statusLine": {
    "type": "command",
    "command": "\"C:\\Tools\\WindowsDashboard.exe\" --statusline antigravity",
    "stack_with_default": true
  }
}
```

Antigravity 默认读取 `gemini-weekly`，以及能明确识别的同组 5 小时额度。也可在 `--statusline antigravity` 之后按顺序传入 5 小时和周配额 ID。

状态栏接入只保存额度百分比与重置时间，手动录入数据也保存在本机。Gemini 网页及桌面订阅额度可通过仪表盘的「录入额度」手动填写。

## 许可

本项目代码和 Skill 采用 [MIT](LICENSE)。[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 通过 NuGet 获取，由其上游许可约束。截图用于展示实际界面。
