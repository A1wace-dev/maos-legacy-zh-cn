# Mao's Legacy 简体中文补丁

这是 Mao's Legacy Steam 版 1.8.5 的简体中文补丁。补丁占用英文语言槽，不修改 Unity 资源文件，也不包含游戏本体。

> [!WARNING]
> **这是测试版，可能仍存在较多问题。** 包括但不限于漏译、误译、文字越界、特殊事件显示异常、按钮兼容问题或与其他模组冲突。安装前请备份存档；遇到问题时请附上截图、事件名称和复现步骤提交 Issue。

当前预览版已处理 24 个英文 TextAsset、2375 条程序集字符串和 7329 条运行时显示映射。国家名使用兼容旧版 Unity 的中文字体镜像，长事件会自动按中文标点换行。保存、读取、设置、菜单、事件选项和动态组合文本同样走英文源替换。

## 安装

从 Releases 下载 `MaoLegacyZH-1.8.5-zh-CN-preview.zip`，把压缩包内全部文件复制到 `China.exe` 所在目录，再双击 `安装汉化.cmd`。

设置页仍显示“英语”，因为补丁使用英文槽。安装器会核对 1.8.5 原版程序集哈希；版本不符时会停止，不会写入未知版本。其他修改以下文件的模组不能同时使用：

- `Assembly-CSharp.dll`
- `Assembly-CSharp-firstpass.dll`
- `NewResolutionDialog.dll`

双击 `卸载汉化.cmd` 可恢复安装时保存的原版程序集。卸载器不会删除 `NewData` 存档。

## 已验证内容

发布包在一份全新的 Steam 1.8.5 副本中完成过安装、启动、实际游玩和卸载测试。主菜单、地图国家名、首个长事件、四个事件选项、结果页、保存/读取详情及设置页均能显示中文并正常交互。卸载后三份程序集的 SHA-256 与原版一致。

静态审计覆盖 454 条英文场景词和 4421 行英文 TextAsset；普通外文残留、俄文字母、缺失中文和格式硬错误均为 0。组织缩写如 NATO、IMF、CENTO 会保留，但正文使用中文全称。

## 构建

准备 Mao's Legacy 1.8.5 游戏目录、Python 3.10 以上版本和 .NET SDK，然后构建两个 C# 项目。运行时项目需要游戏的 `China_Data/Managed` 作为引用目录：

```powershell
dotnet build runtime_patch\MaoLegacyZh.Patcher\MaoLegacyZh.Patcher.csproj -c Release
dotnet build runtime_patch\MaoLegacyZh.Runtime\MaoLegacyZh.Runtime.csproj -c Release -p:GameManagedDir="C:\Games\Mao's Legacy\China_Data\Managed"
```

生成数据并运行审计：

```powershell
python tools\build_runtime_zh_data.py "C:\Games\Mao's Legacy"
python tools\audit_managed_translations.py --english
python tools\audit_visible_english.py
```

`MaoLegacyZh.Patcher` 从原版程序集备份重新写入钩子，因此重复安装不会叠加 IL 修改。运行时在逻辑层保持英文值，只在 TextAsset、TextMesh、UI.Text、TextMeshPro 和 IMGUI 的显示边界替换中文，避免汉化文本改变按钮判断或事件分支。
