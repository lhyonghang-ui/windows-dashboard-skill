---
name: windows-dashboard
description: Build, run, troubleshoot, and customize the Windows hardware and AI usage dashboard. Use when working on WinForms edge docking, rounded windows, CPU/GPU/memory/disk/network metrics, or ChatGPT/Codex, Claude, Gemini, and Antigravity quota cards in this project.
---

# Windows Dashboard

1. Find `src/WindowsDashboard/WindowsDashboard.csproj` in the working tree. If the skill is installed separately, find the cloned project before attempting application edits.
2. Trace the requested change to the appropriate source:
   - Use `DashboardSurface.cs` for drawing, typography, cards, and graphs.
   - Use `MonitorForm.cs` and `ScreenDock.cs` for window shape, dragging, docking, cursor reveal, and collapse timing.
   - Use `SensorService.cs` and `SystemActivityService.cs` for hardware and Windows counters.
   - Use `CodexUsageService.cs`, `AiQuotaService.cs`, and `QuotaEditor.cs` for quota sources, displayed windows, and manual data. Use `scripts/claude-statusline.ps1` when troubleshooting Claude Code integration.
3. Preserve meaning when changing data sources or visuals. Keep 5-hour, weekly, and provider-specific periods distinct. Use a dash when a hardware counter or quota is unavailable. Keep automatic and manually entered readings identifiable.
4. Keep collapsed tabs within the selected screen's working area, including displays with negative coordinates. Check all four edges after changes. Ensure dialogs stay open during editing and that an occluded tab does not open when another window covers it.
5. Build from the repository root with `dotnet build src/WindowsDashboard/WindowsDashboard.csproj -c Release`. On Windows, smoke-test the changed behavior using fixture data where an account or sensor is unavailable. Use the commands in the repository README if a self-contained Windows x64 build is requested.
