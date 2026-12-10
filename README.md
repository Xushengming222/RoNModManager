# 严阵以待模组管家 / RoNModManager

Windows 桌面版 Ready or Not 模组管理工具，中文界面，基于 .NET 10 和 WinForms。当前版本：**1.4.1**。

## 功能

- 拖入 ZIP、7Z、RAR、PAK、已解压文件夹及可识别目录中的脚本文件，先预览再安装。
- 识别 PAK 与 UE4SS 目录，分别部署到 `ReadyOrNot/Content/Paks` 和 `ReadyOrNot/Binaries/Win64/ue4ss`。
- 自动读取 Steam Build ID；结合作者的版本声明及用户实测记录展示适配情况。信息不足时不会声称兼容。
- 同一模组更新识别，支持更名后的旧文件清理；不确定时可使用“更新单项”指定目标。
- 批量确认实测、批量卸载、单项恢复、批量永久删除。
- 中文名称、用途和自定义备注；PAK 内部资源覆盖检查。
- 写入前校验、事务日志、失败回滚及中断操作恢复。
- 普通权限启动，以便接受资源管理器拖放；后台任务使用进度条，避免残留忙碌光标。

## 构建

需要 Windows 10/11 x64 与 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
dotnet build .\ModManager.csproj -c Release
.\build.ps1
```

构建结果为 `publish/RoNModManager.exe`。运行需要 .NET 10 Desktop Runtime。本仓库不附带游戏、模组、UE4SS 运行库或第三方二进制文件；构建不会自动下载它们。

### 配置 PAK 工具

1. 从 [repak v0.2.3 官方发布页](https://github.com/trumank/repak/releases/tag/v0.2.3) 获取 Windows 版本，将 `repak.exe` 放到仓库的 `tools` 目录，再重新发布；也可直接放到发布目录的 `tools` 中。
2. 需要读取 Oodle 压缩内容时，由使用者自行取得有权使用的 `oo2core_9_win64.dll`，放到相同的 `tools` 目录。本仓库不提供或自动下载该组件。
3. repak 文件的已验证 SHA-256 见 [tools/README.md](tools/README.md)。第三方组件说明见 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)。

当前解码检查会要求 Oodle DLL 存在，因此隔离自测与 PAK 读取功能需要先配置这两个工具文件；仅编译不需要它们。

## 使用

1. 退出游戏，启动管家，选择包含 `ReadyOrNot` 子目录的游戏根目录。程序尝试从 Steam 安装信息发现游戏，无固定个人盘符。
2. 将模组压缩包、文件夹或文件拖进窗口，检查适配、冲突和部署清单后确认安装。UE4SS 模组推荐拖入包含 `Scripts/main.lua` 的完整文件夹。
3. 更新时直接拖入新版。程序根据已知模组身份、标准 Nexus 下载文件名中的模组编号或 `ronmod.json` 的 `modId` 匹配旧版；无法确定时只选一个目标，点击“更新单项”，提供完整更新包。
4. 自动识别更新按 PAK / 脚本组件类别替换，保留另一类组件；“更新单项”替换整个所选模组。程序不会联网查询或下载更新，不自动升级共享 UE4SS。
5. 正常卸载：声明匹配或已实测时保留恢复副本，明确不匹配时删除，信息不足时保留。永久删除单独确认，不保留管家的恢复记录。

管理数据在游戏根目录的 `RoNModManagerData`，包含恢复副本和事务日志，请完整保留。更新成功后须重新实测；静态检查不能保证游戏内兼容。完整操作说明见 [README.txt](README.txt)。

### 运行日志与临时数据

1.4.1 修复了将 DragRevive 的 `dr_log.txt` 和 `input_removed_*.txt` 当成不可变化文件的问题。前者会在运行中追加，后者会在还原按键映射后删除，这些变化不再阻止批量确认实测、卸载或更新。无需手动删除文件或逐次同步日志。

规则限定在独立 UE4SS 模组目录内：`.log`、模组根目录的 `log.txt` / `*_log.txt`，以及 DragRevive 根目录的 `input_removed_*.txt`。不会忽略所有 TXT、配置或脚本；代码及配置变化继续阻止操作。卸载时按现有策略保存最新运行数据，已消失的临时记录不会被重新恢复；更新同名脚本时保留现有日志，并跳过安装包内旧的运行记录。较早版本包含这些文件的实测指纹可能需要重新确认一次，之后日志变化不会再使实测失效。

## 作者元数据（可选）

模组内可附带 `ronmod.json`，例如：

```json
{
  "modId": "your-author.your-mod",
  "name": "Example mod",
  "version": "1.2.0",
  "gameBuilds": ["12345678"]
}
```

`modId` 应保持稳定且只用于同一模组。示例 Build 仅是占位值，请填写实际声明支持的 Steam Build；作者声明不等于经过运行测试。

## 验证

配置工具文件并构建后，可使用全新的隔离目录运行自测，**不要填写真实游戏目录**：

```powershell
.\publish\RoNModManager.exe --self-test "$env:TEMP\RoNModManager-test-$(Get-Date -Format yyyyMMddHHmmss)"
```

测试涵盖安装、更新、组件保留、卸载策略、永久删除、回滚、拖放及光标状态。公开版源码已在隔离目录验证，结果见 [docs/test-report.txt](docs/test-report.txt)。此测试不启动或修改真实游戏。

公共目录 `catalog/installed-snapshot.json` 默认为空；个人安装指纹、游戏文件、下载包、数据库及备份均未公开。未有作者版本声明的模组可能显示版本未知。

## 开源与反馈

本项目原创代码采用 [MIT 许可证](LICENSE)。第三方组件遵循各自许可证，不因本项目开源而改变授权。反馈问题时请说明软件版本、Windows 版本、操作步骤和错误提示，提交日志前删除个人路径和隐私信息。

本项目为社区工具，与游戏开发商、Steam、Nexus Mods 无隶属关系。
