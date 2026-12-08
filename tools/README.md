# 外部工具

公开仓库不提交二进制工具。请按需在此目录放入：

- `repak.exe`：来自 https://github.com/trumank/repak/releases/tag/v0.2.3 。本机已验证版本的 SHA-256 为 `FCD538E5994B9BB833622D425AE346F4E0692F02D4B0025114A559F9B6286022`。
- `oo2core_9_win64.dll`：由使用者自行取得有权使用的副本；本仓库不提供或自动下载。

重新运行构建脚本后，这些本地依赖会复制到发布目录。它们已在 `.gitignore` 中排除；请勿上传含该 DLL 的本地便携包。

repak 使用 MIT / Apache-2.0 许可证，原文见本目录的 `LICENSE-MIT` 和 `LICENSE-APACHE`。Oodle 不适用这些许可证。
