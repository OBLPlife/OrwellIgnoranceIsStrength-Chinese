# 奥威尔：无知即力量 简体中文汉化补丁

适用于 Windows 版《Orwell: Ignorance is Strength》，已在 Steam Build **17763934** 的游戏副本上验证安装与还原。其他版本的兼容性取决于实际游戏文件。

**当前版本：** v0.1.1（预览版） · [Releases 下载页面](https://github.com/OBLPlife/OrwellIgnoranceIsStrength-Chinese/releases/latest)

## 安装与还原

**安装汉化**

1. 将游戏语言设置为英语，退出游戏。
2. 从 [Releases](https://github.com/OBLPlife/OrwellIgnoranceIsStrength-Chinese/releases/latest) 下载 `Orwell_Ignorance_Is_Strength_ZH_CN_Setup.exe`。
3. 将安装器放入游戏根目录，与 `Ignorance.exe` 位于同一文件夹。
4. 双击安装器，点击「安装」。
5. 安装完成后，正常启动游戏。

检测到游戏文件有差异时，安装器会询问是否继续安装。若部分资源缺失或不匹配，可选择「继续安装兼容项」。

**还原游戏文件**

退出游戏，在同一目录重新运行安装器，点击「还原」。

安装器会自动备份需要替换的文件，并在安装或还原后校验文件。请保留游戏目录下的 `Orwell-ZH-17763934-originals` 文件夹，其中保存了原文件和安装记录。

若部分备份缺失、损坏，或游戏文件在安装后被修改，可选择「继续还原安全项」，跳过受影响的文件。

安装与还原过程均显示 Windows 原生绿色进度条和当前阶段状态。操作结束后，安装器会列出跳过的项目及原因。发生错误时会尝试回滚已替换的文件。

## 汉化内容

- **游戏对话**：翻译游戏内人物对话及相关文本。
- **文件与文档**：翻译游戏调查过程中出现的文件、资料和文档。
- **菜单**：汉化游戏菜单及相关界面文本。
- **游戏内图像**：处理游戏内图像中的中文本地化内容。
- **视频字幕**：为序章及播客内容提供中文字幕。

## 从源码构建

构建环境：64 位 Windows、Python 3.11+、.NET Framework 4.x C# 编译器。

**重新构建安装器**

仓库中的 `resources/` 保存安装器使用的差分数据及资源布局信息。执行：

```powershell
python build.py
```

生成单文件安装器 `Orwell_Ignorance_Is_Strength_ZH_CN_Setup.exe`。

**重新生成汉化差分数据**

`repack.py` 会重新生成差分数据及资源布局信息。请将未经修改的 Steam Build **17763934** 游戏文件放入 `localization/steam-original/`，将 28 个汉化文件按原目录结构放入 `localization/staging/`，并安装 Python 依赖 `bsdiff4`、`numpy` 和 `UnityPy`。

```powershell
python repack.py
```

## 仓库结构

| 路径 | 说明 |
| --- | --- |
| `localization/` | 汉化译文及资源处理脚本 |
| `resources/` | 安装器使用的文件清单、差分数据及资源布局信息 |
| `OrwellZh.cs` | 安装、还原、文件校验、备份及失败回滚逻辑 |
| `Compatible.cs` | 资源兼容性检查及部分安装、还原逻辑 |
| `SetupWindow.cs` | Windows 安装器界面及进度显示 |
| `build.py` | 将源码和差分资源构建为单文件 EXE |
| `repack.py` | 根据汉化文件重新生成差分资源 |
| `layout.py` | 生成资源兼容性检查所需的布局信息 |
| `setup_manifest.py` | 校验补丁文件清单 |
| `setup.manifest` | Windows 程序清单 |

## 许可证

本项目采用 [PolyForm Noncommercial License 1.0.0](LICENSE)，允许非商业使用、修改和分发；**禁止未经授权的商业使用及收费倒卖**。
