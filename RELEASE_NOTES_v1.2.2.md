# PCL Unbound Edition v1.2.2

基于 [PCL CE](https://github.com/PCL-Community/PCL-CE) 的改版启动器。本次为 **v1.2.1 的紧急修复版**，只修复基岩版（Windows 版）启动相关问题，不包含新功能，也不改动 Java 版、实例、存档或任何游戏数据。

> v1.2.1 的覆盖安装修复经真实日志确认有效：`Microsoft.MinecraftUWP` 已成功从 1.26.7101.0 替换为 1.21.50.7（系统版本号 1.21.5007.0）。本版解决的是替换成功后点击「启动基岩版」只弹出「文档」文件夹的问题。

## 修复

### 修复点击「启动基岩版」只打开「文档」文件夹

- **现象**：覆盖安装到正式版 1.21.50.7 后，在启动页点击「启动基岩版」，提示「正在启动 Minecraft 正式版…」，但游戏并未启动，而是弹出了资源管理器的「文档」文件夹。
- **根因**：启动器原先假设官方正式版的包清单里应用 ID（`Application Id`）固定是 `Game`，于是拼出了 `Microsoft.MinecraftUWP_8wekyb3d8bbwe!Game`。而 1.21.50.7 正式版的实际清单是 `Id=App`（`Executable=Minecraft.Windows.exe`），系统中登记的正确 AUMID 是 `Microsoft.MinecraftUWP_8wekyb3d8bbwe!App`。预览版及较新的正式版才是 `Game`（`GameLaunchHelper.exe`）。把错误的 AUMID 交给 `explorer.exe shell:appsFolder\…` 时，系统找不到应用，explorer 便回退打开了「文档」。
- **修复**：
  - 不再硬编码应用 ID。枚举已安装的基岩版时，在同一次查询里通过 `Get-AppxPackageManifest` 读取每个包（官方正式版、预览版、松散注册实例一视同仁）已注册清单中的真实 `Application Id`；若读取失败，再兜底直接解析安装目录的 `AppxManifest.xml`（改用不依赖命名空间前缀的 `local-name()` 匹配，并禁用 DTD 与外部解析）。仍无法确定应用 ID 的包会记日志并跳过，不再猜测。
  - 安装前记录旧版信息所用的 `QueryOfficialPackage` 同步改为从清单读取应用 ID。
  - **启动前实时重新解析**：启动页缓存、选择页写回或下载页安装后的对象都可能是覆盖安装前的旧结果（版本号与 AppId 均已过期）。现在 `Launch` 每次都按当前系统状态重新枚举，用「包名 + 包家族名」匹配真正已注册的包，用实时读到的版本号与 AUMID 去启动；匹配不到就如实提示启动失败，不再拿过期的 AUMID 去碰运气。目标与缓存不一致时会在日志中记录刷新前后的值。

### 修复一次点击发出两次启动命令

- **根因**：主启动页的「启动」按钮在 XAML 里写了 `Click="BtnLaunch_Click"`，构造函数里又写了一次 `BtnLaunch.Click += BtnLaunch_Click`，同一次点击会触发两遍处理函数，日志里因此出现两条几乎同时的 `[Bedrock] 启动 …`。同类重复订阅的还有同页的「选择实例」「更多」「取消」按钮，以及登录对话框的取消按钮与账号皮肤页的切换档案按钮。
- **修复**：移除构造函数中重复的 `Click +=`，统一由 XAML 绑定触发一次；上述按钮均恢复为单击只处理一次。

### 其他修复

- 基岩版模式下按回车快捷键（直接调用 `LaunchButtonClick`）此前会误走 Java 版启动链，现在与点击「启动基岩版」一致。

## 变更

- 版本号提升至 1.2.2（程序集 / 文件版本 `1.2.2.0`，内部版本代号 `122`）。

## 验证范围

- 已在本机以 .NET 10 SDK 完成 Release 构建与 win-x64 自包含单文件发布（0 错误）。
- 只读核对本机系统状态：`Microsoft.MinecraftUWP` 1.21.5007.0 的已注册清单为 `App / Minecraft.Windows.exe`；预览版 `Microsoft.MinecraftWindowsBeta` 1.27.22.0 为 `Game`；三个松散实例为 `App`。用与代码相同的 PowerShell 查询实测可正确读出各包的真实应用 ID。
- 按日志与系统事件确认：v1.2.1 的覆盖安装已成功，修复前启动时系统没有任何基岩版进程创建事件。
- **未在本机实际启动基岩版游戏**：修复后的启动效果请在本机重新打开启动器后点击「启动基岩版」确认；正常时日志会显示启动目标为 `…!App`（1.21.50.7 正式版），且一次点击只出现一条 `[Bedrock] 启动 …`。

## 下载

见下方 Assets（`PCL-Unbound.exe`，Windows x64 自包含单文件，由 GitHub Actions 构建并签名）。
