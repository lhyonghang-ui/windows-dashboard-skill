# 综合数据监控 · Windows Dashboard Skill

一个可吸附在屏幕边缘的 Windows 仪表盘，把硬件状态与 AI 额度放到同一屏。面板收起时只留蓝色细边，鼠标滑过展开，移开后自动收起。

![综合数据监控实机截图](docs/dashboard.webp)

## 功能

- **硬件监控**：CPU、GPU、内存、磁盘和网络。温度、功耗与风扇等传感器读数取决于硬件、驱动和权限。
- **屏幕吸附**：支持上、下、左、右四个方向。默认贴主屏右侧，也可拖到屏幕中间悬浮。
- **AI 用量**：同时展示短周期和周额度、已用百分比、重置时间与数据来源。Codex 另有近 7 天 Token 柱状图。

| 服务 | 数据来源 |
| --- | --- |
| ChatGPT / Codex | 本机 Codex 日志提供可用的 5 小时、周额度及 Token 统计 |
| Claude | 可接入 Claude Code 状态栏，也可手动录入 |
| Antigravity | 手动录入账号实际显示的额度 |
| Gemini | 手动录入账号实际显示的周期和额度 |

## 构建并运行

准备 Windows 10 或 11 x64 和 .NET 8 SDK。在仓库根目录执行：

```powershell
dotnet build .\src\WindowsDashboard\WindowsDashboard.csproj -c Release
dotnet run --project .\src\WindowsDashboard\WindowsDashboard.csproj -c Release
```

如需复制到另一台支持的电脑，生成自包含版本并保留发布目录中的所有文件：

```powershell
dotnet publish .\src\WindowsDashboard\WindowsDashboard.csproj -c Release -r win-x64 --self-contained true -o .\artifacts\win-x64
```

打开 `artifacts\win-x64\WindowsDashboard.exe`。运行自包含版本时无需额外安装 .NET。

## 使用 Codex Skill

将 [`skills/windows-dashboard`](skills/windows-dashboard/) 放进项目的 `.agents/skills/` 目录，或放到用户级的 `$HOME/.agents/skills/`。保留目录结构并让 Codex 在工作区中看到应用源码。随后可输入：

> $windows-dashboard 请在保留四边吸附与额度读取方式的前提下，把网络下载卡片改成带趋势图的版本。

## Claude Code 接入

将 [`scripts/claude-statusline.ps1`](scripts/claude-statusline.ps1) 复制到长期保留的位置。在 Claude Code 的 `~/.claude/settings.json` 里合并下面的配置，将路径替换成实际文件位置。已有自定义状态栏时，可把脚本调用合并进现有命令。

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell.exe -NoProfile -File \"C:\\Tools\\claude-statusline.ps1\""
  }
}
```

状态栏脚本只保存额度百分比与重置时间。Windows 应用从本机 Codex 会话记录提取用量字段，手动录入和 Claude 状态均保存在本机。

## 许可

本项目代码和 Skill 采用 [MIT](LICENSE)。[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 通过 NuGet 获取，由其上游许可约束。截图用于展示实际界面。
