# Codex 额度悬浮窗 · 简体中文版

在 Windows 桌面查看 Codex 剩余额度和重置倒计时。小窗大小为 174 × 36 DIP，可拖动、置顶或隐藏到托盘。

**感谢原作者 [Michael Guber（@guberm）](https://github.com/guberm) 开源了登录、额度查询和托盘显示功能。** 本项目基于 [Codex Usage for Windows v0.1.6](https://github.com/guberm/Codex-Usage-Windows/tree/919d378328e9c44cbf774af64aff19a17d1409fc) 修改，保留原作者署名与 [MIT 许可证](LICENSE)。喜欢这个工具，欢迎给[原项目点一颗 Star ⭐](https://github.com/guberm/Codex-Usage-Windows)。

## 界面预览

以下截图使用演示数据。实际可用的额度类型取决于账号。

| 正常 | 剩余 5% | 额度耗尽 |
| --- | --- | --- |
| <img src="docs/compact-zh.png" width="174" alt="剩余 86%"> | <img src="docs/warning-zh.png" width="174" alt="剩余 5%"> | <img src="docs/empty-zh.png" width="174" alt="剩余 0%"> |

<img src="docs/expanded-zh.png" width="320" alt="展开查看 5 小时和每周额度">

<details>
<summary>查看外观与设置</summary>

<img src="docs/settings-zh.png" width="320" alt="颜色、置顶和通知设置">

</details>

## 中文版改动

- **桌面胶囊**　点击展开详情，再点标题栏回到原位置。点击额度卡片可切换常驻显示项。倒计时不足一天时显示小时和分钟。
- **自选颜色**　在“外观与设置”中分别设置常规、每周、10% 和 0% 的颜色。默认从 10% 的橙色逐渐过渡到 0% 的红色。
- **精简通知**　每项额度从 10% 以上降至 10% 或以下时，每周期提醒一次。检测到周期重置时再提醒。普通刷新、继续下降或重复读到同一数值时保持安静。
- **全屏让位**　开启“全屏时暂停置顶”后，当同一显示器的前台窗口覆盖整屏时暂停置顶，退出全屏后恢复原设置。
- **简体中文**　登录、设置、托盘菜单、通知和错误提示均已汉化。收起时释放详情卡片，减少不必要的绘制。

## 从源码运行

适用于 Windows 10 / 11 x64。安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 后，在项目根目录打开 PowerShell。

~~~powershell
./build.ps1
./artifacts/publish/CodexUsage.exe --demo
~~~

演示模式无需登录。退出演示后，双击 `artifacts/publish/CodexUsage.exe` 启动正式模式。原仓库发布的程序不包含本分支的中文改动。

1. 点击“使用 ChatGPT 登录”，在 OpenAI 页面完成设备授权。
2. 点击要常驻显示的额度，再点击标题栏收起。
3. 需要更改刷新间隔、配色、置顶或通知时，打开“外观与设置”。默认每 5 分钟刷新一次。

仅查看额度无需使用重置功能。确认手动重置会消耗一次可用机会。

## 数据与许可

本工具为非官方社区项目。登录凭据由 Windows 当前用户的数据保护功能加密。设置、额度缓存和活动日志保存在本机 `%LOCALAPPDATA%\CodexUsage`，请勿公开该目录。

[上游英文说明](README.upstream.md) · [原作者仓库](https://github.com/guberm/Codex-Usage-Windows) · [MIT License](LICENSE)
