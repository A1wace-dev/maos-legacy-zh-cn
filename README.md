# Mao's Legacy 简体中文补丁

这是面向 **Mao's Legacy Steam 最新版 1.8.5**（并支持通用 IL 兼容模式适配同系列小更新）的简体中文补丁。补丁占用英文语言槽，零外部依赖（无需安装 BepInEx、Python 或 .NET SDK），不修改 Unity 资源文件，也不包含游戏本体。

> [!IMPORTANT]
> 请务必从右侧 **[Releases（最新版本）](https://github.com/A1wace-dev/maos-legacy-zh-cn/releases/latest)** 下载正式补丁压缩包 **`MaoLegacyZH-1.8.5-zh-CN-v3.zip`**，**不要**下载仓库源码压缩包（`Source code`）。

## 安装与卸载

### 安装步骤（Windows 10/11）

1. 从 [最新 Release 页面](https://github.com/A1wace-dev/maos-legacy-zh-cn/releases/latest) 下载 `MaoLegacyZH-1.8.5-zh-CN-v3.zip`。
2. 确保游戏 `China.exe` 已完全关闭，将压缩包内**全部文件和文件夹**完整解压复制到游戏根目录（即 `China.exe` 所在文件夹，例如 `...\steamapps\common\Mao's Legacy\`）。解压后目录结构应包含：
   ```text
   Mao's Legacy/
   ├── China.exe
   ├── China_Data/
   ├── 安装汉化.cmd
   ├── 卸载汉化.cmd
   ├── 使用说明.txt
   ├── _MaoLegacyZhPatch/
   └── MaoLegacyZH/
   ```
3. 双击 `安装汉化.cmd`，等待提示 **“汉化安装完成！”** 后即可启动游戏。

> [!NOTE]
> - 游戏设置页中语言显示为“英语”属于正常现象（补丁占用英文槽），请保持不要切换。
> - 若之前已安装过 `v2` 补丁，直接解压覆盖后再次双击 `安装汉化.cmd` 即可升级到 `v3`，无需先卸载。
> - 安装器会自动解除 Windows 浏览器下载可能附带的锁定标记（`Unblock-File`），并完整兼容含空格、括号或单引号的目录路径（如默认目录 `Mao's Legacy`）。
> - 安装前会自动备份原版程序集（`*.original`）；若后续 Steam 更新了游戏，重新运行一次 `安装汉化.cmd` 即可自动基于新版程序集重新备份并注入。

### 卸载步骤

关闭游戏后，双击游戏根目录中的 `卸载汉化.cmd` 即可恢复原版程序集并清理汉化数据，**不会改动或删除 `NewData` 存档**。

### 模组兼容性

其他同时修改以下三个程序集的模组不能与本补丁混用：

- `Assembly-CSharp.dll`
- `Assembly-CSharp-firstpass.dll`
- `NewResolutionDialog.dll`

## v3 版本特性与质量保证

- **Steam 1.8.5 实机全量漏译补齐（v3 新增）**：基于本地离线漏译扫描器对 Steam 1.8.5 全部程序集（含纯英文方法）及 Unity 场景/资源文件的扫描结果，补齐 **43 条**玩家可见漏译——涵盖统计报表页（1989–1991 日期列、`物资短缺`、`经济增长`、`生产总值`、`发展指数`、史实/玩家报表标题）、战争援助按钮（`外交` / `人道` / `专家` / `武器`）、政党动态计数片段（`政党 (N)`）、1988 年美国大选事件选项、14 个场景的“返回”等通用按钮，以及华国锋时期与拉美 DLC 共 18 首背景音乐曲名。
- **全量文案精校与润色**：覆盖全部 **24 份英文 TextAsset（4,421 行）**、**2,375 条程序集托管字符串** 与 **496 条英文场景 UI 词条**（运行时词库共 **7,288 条精确映射**与 **658 条安全片段**），双项静态审计硬错误与疑似残留均为 0。
- **高性能运行时引擎（`ZhRuntime`）**：引入 O(1) 翻译缓存与 8 字节滚动哈希锚点索引，`anchors.map` 从 41.6 MB 压缩至 448 KB（整包解压体积从 47.75 MB 降至 6.5 MB），显著消除轮询卡顿并自动清理已销毁对象。
- **显示与交互稳定性**：修复 TMP 镜像文本清空/切换数字时的残影与越界问题；为 IMGUI 独立配置 14pt 动态字体避免按钮撑大；在片段替换时加入富文本标签与英文词边界保护，杜绝短词误替换正文；逻辑层保持英文原值，保障按钮、存档与事件分支正常交互。
- **实机验证**：已在 Windows 实机 Steam 原版 1.8.5 环境下完成安装、启动、存档/读档、实机全量扫描与卸载验证。

## 常见问题

- **提示找不到 `_MaoLegacyZhPatch\install.ps1` 或缺少 `strings.map`？**
  请确认下载的是 Releases 附件中的 `MaoLegacyZH-*.zip`（而非 `Source code` 源码包），且已保留完整文件夹结构解压到 `China.exe` 同级目录，不要多套一层子文件夹。
- **为什么旧版游戏留下的存档无法读取？**
  本补丁不会改写存档格式，1.8.5 版本下新建的存档可正常保存与读取；旧版本游戏遗留的存档不兼容属于游戏本体 1.8.5 的存档版本变更。
- **如何反馈漏译、误译或界面排版问题？**
  欢迎提交 [Issue](https://github.com/A1wace-dev/maos-legacy-zh-cn/issues)，附上问题截图、事件名称和复现步骤；也可以运行仓库内置的离线漏译扫描器生成脱敏报告一并提交。

## 构建与维护工具（开发者）

需要 Python 3.10+ 与 .NET SDK（无需 Unity 编辑器）。仓库内置与 Mao's Legacy 1.8.5 二进制签名一致的编译期 Unity 引用桩（`runtime_patch/UnityStubs/`），可直接一键完成编译、双项翻译审计、隐私与编码校验并生成发布包：

```bash
python tools/build_release_patch.py
```

如本地有 Steam 游戏目录，也可传入 `--game-dir` 直接链接真实 `China_Data/Managed`：

```powershell
python tools\build_release_patch.py --game-dir "C:\Program Files (x86)\Steam\steamapps\common\Mao's Legacy"
```

单独运行各步骤：

```powershell
dotnet build runtime_patch\MaoLegacyZh.Patcher\MaoLegacyZh.Patcher.csproj -c Release -o runtime_patch\build\patcher
dotnet build runtime_patch\MaoLegacyZh.Runtime\MaoLegacyZh.Runtime.csproj -c Release -o runtime_patch\build\runtime
python tools\build_runtime_zh_data.py --out-dir dist\data\MaoLegacyZH
python tools\audit_managed_translations.py --english
python tools\audit_visible_english.py
```

### 本地离线漏译扫描工具

当游戏发布小更新或需要排查漏译时，可构建零依赖便携版 Windows 扫描器（不上传任何游戏文件，仅输出脱敏后的 `untranslated_report.json` 与 `untranslated_report.txt`）：

```bash
python tools/build_scanner_package.py
```

仓库已配置两个手动触发的 GitHub Actions 工作流：
- `.github/workflows/build-release.yml`：云端自动构建、审计并上传 Draft Release 补丁压缩包；
- `.github/workflows/build-scanner.yml`：云端自动构建便携版 Windows 漏译扫描器 `MaoLegacyZH-Scanner.zip`。
