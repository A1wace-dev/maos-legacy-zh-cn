# Mao's Legacy 简体中文补丁

这是面向 **Mao's Legacy Steam 最新版 1.8.5**（并兼容同系列小更新）的简体中文补丁。补丁占用英文语言槽，不修改 Unity 资源文件，也不包含游戏本体。

> [!IMPORTANT]
> 请务必从右侧 **Releases** 页面下载正式发布的补丁压缩包（`MaoLegacyZH-*.zip`），**不要**下载仓库源码压缩包（`Source code`）。解压时请保留 `_MaoLegacyZhPatch` 和 `MaoLegacyZH` 子文件夹结构。

当前版本处理了 24 个英文 TextAsset、2375 条程序集字符串与 7245 条运行时显示映射，采用索引化 O(1) 翻译缓存与 8 字节滚动锚点检索（`anchors.map` 从 41.6 MB 压缩至 448 KB），显著消除运行时轮询卡顿；同时修复了 TMP 镜像残影、IMGUI 默认字号过大、短词碎片误替换与含空格/单引号路径无法安装等问题。

## 安装

1. 从 [Releases](https://github.com/A1wace-dev/maos-legacy-zh-cn/releases) 下载 `MaoLegacyZH-1.8.5-zh-CN-v2.zip`。
2. 关闭正在运行的游戏，将压缩包内**全部文件和文件夹**解压复制到 `China.exe` 所在的游戏根目录（例如 `...\steamapps\common\Mao's Legacy\`）。
3. 双击 `安装汉化.cmd`，看到“汉化安装完成！”后启动游戏。

设置页仍显示“英语”（或中文提示）属于正常现象，因为补丁占用英文语言槽，请保持不要切换。安装器会自动识别原版 1.8.5 程序集；如遇到 32/64 位构建差异或 Steam 小更新，会启用通用 IL 兼容模式并在确认核心钩子完整后安全写入，同时自动备份原版（`*.original`）。如 Steam 后续更新游戏，重新运行一次 `安装汉化.cmd` 即可自动基于新版程序集重新备份并注入。

其他同时修改以下文件的模组不能与本补丁同时使用：

- `Assembly-CSharp.dll`
- `Assembly-CSharp-firstpass.dll`
- `NewResolutionDialog.dll`

## 卸载

关闭游戏后，双击 `卸载汉化.cmd` 即可恢复安装前保存的原版程序集并清理汉化数据，不会删除 `NewData` 存档。

## 构建

需要 Python 3.10+ 与 .NET SDK（无需安装 BepInEx，也无需提前准备 Unity 编辑器）。仓库内置了与 Mao's Legacy 1.8.5 二进制签名一致的编译期 Unity 引用桩（`runtime_patch/UnityStubs/`），可直接一键完成全量构建、翻译审计与发布包打包：

```bash
python tools/build_release_patch.py
```

如果本地有游戏目录，也可以显式传入游戏路径以直接链接真实 `China_Data/Managed`：

```powershell
python tools\build_release_patch.py --game-dir "C:\Games\Mao's Legacy"
```

单独运行各步骤：

```powershell
dotnet build runtime_patch\MaoLegacyZh.Patcher\MaoLegacyZh.Patcher.csproj -c Release -o runtime_patch\build\patcher
dotnet build runtime_patch\MaoLegacyZh.Runtime\MaoLegacyZh.Runtime.csproj -c Release -o runtime_patch\build\runtime
python tools\build_runtime_zh_data.py --out-dir dist\data\MaoLegacyZH
python tools\audit_managed_translations.py --english
python tools\audit_visible_english.py
```

`MaoLegacyZh.Patcher` 在修改 IL 前会执行宏展开/优化（`SimplifyMacros` / `OptimizeMacros`）并检测目标程序集是否已注入，确保重复安装不会叠加修改、游戏更新后不会用旧备份覆盖新版程序集。运行时在逻辑层保持英文原值，只在 TextAsset、TextMesh、UI.Text、TextMeshPro 和 IMGUI 的显示边界替换为简体中文，避免汉化破坏按钮判断、存档或事件分支。
