# TraeDaily · TRAE 每日签到

Windows 上的非官方 TRAE 国内版签到助手。一个 EXE 文件，支持定时签到、错过后补查、手动签到和本地记录。设置完成后可以关闭助手。

**[下载 TraeDaily.exe](https://github.com/liuxingzhe/TraeDaily/releases/latest/download/TraeDaily.exe)**　·　[下载 ZIP](https://github.com/liuxingzhe/TraeDaily/releases/latest/download/TraeDaily-win-x64.zip)　·　[版本说明与 SHA-256 校验值](https://github.com/liuxingzhe/TraeDaily/releases/latest)

适用于 Windows 10/11 x64，需要 .NET Framework 4.8、简体中文 OCR 和 TRAE 国内版中文 Agent 界面。已在 Windows 10、TRAE CN 3.4.44 上核对已领取状态。客户端改版可能影响识别。

## 首次使用

1. 将 `TraeDaily.exe` 放在固定文件夹中。下载 ZIP 的用户请先解压，压缩包中只有这一个程序。
2. 登录 TRAE 国内版，保留一个 Agent 主窗口，展开左侧栏，让头像位于左下角。建议保持客户端默认缩放。
3. 双击助手，选择每天的签到时间，点击 **开启计划**。助手会为当前 Windows 用户创建任务，无需手动配置任务计划程序。首次打开时默认显示 `09:00`，点击开启后才会定时运行。
4. 想提前执行，可以点击 **立即签到**。确认已领取后，当天不再重复操作。修改时间后点击 **保存时间**，点击 **暂停** 可移除计划。

![TraeDaily 设置窗口示例，使用模拟签到记录](docs/preview.png)

关闭签到助手不影响已开启的计划。程序无需常驻。计划直接引用当前 EXE 的绝对路径。移动文件后请在新位置打开 EXE 并重新保存计划。卸载时先暂停计划，再删除程序和快捷方式即可。

## 执行条件和记录

- 按 Windows 本地时间运行。到点后如电脑关机、睡眠或锁屏，程序不会唤醒或解锁电脑。当天在设定时间后登录或解锁会触发补查。未确认领取时，每 30 分钟重试，跨日后按新一天的时间重新开始。无法补领过去日期的奖励。
- 客户端未运行时，程序会尝试从 Windows 注册的安装目录或默认安装目录打开 TRAE。最小化的窗口可能会短暂恢复。签到时尽量避免切换 TRAE 视图。
- 只向 TRAE 窗口发送操作，不移动系统鼠标。识别“每日签到”及积分说明后，单独检查右侧领取按钮。每个步骤都会复核界面。只有识别到“已领取”“已签到”等回执才记为完成。每次尝试最多点击一次领取。
- 按当前 Windows 用户和本地日期去重，适合单个 TRAE 账号。当天更换账号不会重新签到。
- 在“查看全部记录”中查看结果。记录保存在 `%LOCALAPPDATA%\TraeDaily\history.tsv`，包含时间、结果和说明。程序不读取账号密码或 Cookie，不写入截图，也不上传识别内容。
- 计划任务名为 `TraeDaily-<当前用户 SID>`。仅在当前用户的交互会话中运行。锁屏延后或当天已领取时，计划任务也可能正常退出。以助手的领取回执为准。

## 常见问题

| 提示 | 处理 |
| --- | --- |
| 等待解锁 | 登录并解锁 Windows，等待约 15 秒后自动补查。 |
| 未识别签到入口 | 检查 TRAE 登录状态，切回中文 Agent 界面并展开左侧栏，关闭遮挡弹窗后重试。 |
| 存在多个窗口 | 保留一个 TRAE Agent 主窗口，避免误操作其他项目。 |
| 无法确认按钮或未看到成功回执 | 打开左下角头像菜单中的“每日签到”查看领取状态。若遇验证提示，请自行在 TRAE 中完成。界面改版后可能需要更新识别规则。 |
| 缺少简体中文 OCR | 在 Windows 可选功能中安装简体中文光学字符识别组件。 |

## 构建与测试

运行 EXE 需要 .NET Framework 4.8 和 Windows 简体中文 OCR。构建还需要 Visual Studio 2022 的 C# 编译器和 Windows 10/11 SDK。无需安装 Python、Node.js 或 NuGet 依赖。

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -Release
```

普通构建输出到项目根目录。`-Test` 会用模拟界面验证 OCR、按钮定位、状态切换和防重复逻辑，并在 `obj` 中生成带模拟数据的窗口预览。测试仅读取本工具的计划状态，不修改任务、操作真实 TRAE 窗口或领取奖励。`-Release` 在 `dist` 下生成 EXE、单文件 ZIP 和校验清单。

## 命令行用法

| 命令 | 功能 |
| --- | --- |
| `TraeDaily.exe --run` | 尝试执行一次，已确认领取则跳过 |
| `TraeDaily.exe --schedule 09:00` | 创建或更新当前用户的每日计划 |
| `TraeDaily.exe --disable` | 移除本程序的每日计划 |

命令行返回码 0 表示正常完成或无需执行，1 表示未确认或出错，2 表示另一实例运行中，3 表示手动执行时桌面不可用，64 表示参数不正确。
