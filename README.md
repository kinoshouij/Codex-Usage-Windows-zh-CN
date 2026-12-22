# Codex 额度悬浮窗 · 简体中文版

基于 Michael Guber 的 [Codex Usage for Windows](https://github.com/guberm/Codex-Usage-Windows/tree/919d378328e9c44cbf774af64aff19a17d1409fc) v0.1.6 修改。保留原作者署名与 [MIT 许可证](LICENSE)。这是社区汉化版，与 OpenAI 无隶属关系。

<img src="docs/compact-zh.png" width="190" alt="桌面胶囊，剩余 86%，距重置 2 时 15 分">

悬浮窗显示选中额度的剩余百分比和重置倒计时。点击标题栏展开或收起，拖动可调整位置。点击额度卡片切换常驻显示项。下图使用演示数据，实际项目取决于账号。

<details>
<summary>查看中文详情面板</summary>

<img src="docs/expanded-zh.png" width="340" alt="中文额度详情及设置">

</details>

## 中文版改动

- 汉化登录、设置、托盘菜单、通知、倒计时和错误提示。
- 收起详情后保留桌面胶囊。需要完全隐藏时，选择“隐藏到托盘”。
- 收起时释放详情卡片，避免重复创建。启用 WPF 软件渲染与 .NET 内存节约设置。

## 在 Windows 上运行

适用于 Windows 10 / 11 x64。安装 .NET 10 SDK，在项目根目录用 PowerShell 运行以下命令。

~~~powershell
./build.ps1
./artifacts/publish/CodexUsage.exe --demo
~~~

演示模式无需登录。退出演示后，直接双击 artifacts/publish/CodexUsage.exe 启动正式模式。上游发布的 exe 不包含本仓库的中文改动。

首次使用时点击“使用 ChatGPT 登录”，在 OpenAI 授权页面完成验证。默认每 5 分钟刷新，可在面板中更改。仅查看额度无需点击“使用重置次数”，确认重置会消耗一次可用机会。

登录凭据使用 Windows 当前用户的数据保护功能加密。设置、额度缓存和活动日志保存在本机 %LOCALAPPDATA%\CodexUsage。请勿公开这些文件。

[上游英文说明](README.upstream.md) · [原项目](https://github.com/guberm/Codex-Usage-Windows)
