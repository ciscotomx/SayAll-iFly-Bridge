# SayAll-iFly-Bridge

将 **SayAll 蓝牙语音遥控器** 与 **讯飞语音输入法** 无缝桥接的轻量级 Windows 后台托盘工具（单文件独立 `.exe`，零第三方运行时依赖）。

## 解决的问题

1. **热键不匹配与“按住/开关”模式不同步**
   - 讯飞语音输入法 PC 端的“开始/停止录音”快捷键仅支持 `F2`–`F10`（通过 `RegisterHotKey` 注册，按一下开始、再按一下停止）。
   - SayAll 遥控器语音键常用绑定为 `右Alt` / `左Alt` / `Ctrl+Win`，且仅支持按住说话（`hold` 模式：按下开启麦克风音频流、松开关闭音频流）。
   - 本程序通过 Windows 底层键盘钩子（`WH_KEYBOARD_LL`）拦截并屏蔽 `右Alt`：
     - **按下遥控器语音键** → 自动短按一次 `F10`（讯飞立刻开始录音）
     - **松开遥控器语音键** → 自动再短按一次 `F10`（讯飞立刻停止录音并上屏）
2. **遥控器按键在多网页 / 桌面应用间智能轮替并自动聚焦输入框**
   - 配合 SayAll 的按键映射，将遥控器 `音量+`（`Ctrl+Alt+/`）设为**下一个目标**、`音量-`（`Ctrl+Alt+.`）设为**上一个目标**。
   - 自动扫描当前已打开的浏览器窗口/标签页（Edge / Chrome / Firefox / Brave 等）和桌面应用，**自动跳过未打开的目标**，切到目标页面并自动聚焦聊天输入框，切换后直接按语音键即可输入。
3. **防卡死与休眠自恢复**
   - 监听系统锁屏解锁（`SessionSwitch`）与休眠唤醒（`PowerModeChanged`），自动清理残留的 `右Alt` 按键状态并重新挂载键盘钩子。
   - 内置每 1.5 秒一次的幽灵 `右Alt` 防卡死看门狗，避免极端情况下 `Alt` 卡住导致键盘无响应。

---

## 快速部署（复制到任意 Windows 10/11 电脑即可使用）

### 1. 复制文件
只需将仓库中的 [`SayAlliFlyBridge.exe`](./SayAlliFlyBridge.exe) 复制到目标电脑任意目录（如需保留自定义目标列表，可连同 [`SayAlliFlyBridge.json`](./SayAlliFlyBridge.json) 一起复制；首次运行若无配置文件会自动生成默认配置）。

### 2. SayAll 设置
1. 语音工具选择 **其他语音工具**，语音快捷键设为 **`右Alt`**。
2. （可选，用于多页面轮替）在 SayAll **按键映射** 中设置：
   - **`音量+`（单击）** → 发送快捷键 `Ctrl + Alt + /`
   - **`音量-`（单击）** → 发送快捷键 `Ctrl + Alt + .`

### 3. 讯飞输入法设置
1. 打开 **讯飞输入法设置** → **语音 / 按键**。
2. 勾选开启 **开始/停止录音** 快捷键并设为 **`F10`**。
3. 如使用小米遥控器采集语音，请确保 Windows 系统默认录音设备（或讯飞录音设备）为 **`CABLE Output (VB-Audio Virtual Cable)`**。

### 4. 启动与开机自启（含讯飞语音免 UAC 弹窗自启）
1. 双击运行 `SayAlliFlyBridge.exe`，屏幕右下角系统托盘会出现蓝色 **`F10`** 图标。
2. 右键托盘图标勾选 **“开机自启本桥接程序”**（写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）。
3. 如果本机安装了讯飞语音输入法，建议同时勾选 **“开机静默自启 讯飞语音 (免UAC弹窗)”**（开启“开机自启本桥接程序”时也会自动提示）：
   - 讯飞的 `iFlyVoice.exe` 与 `iFlyIMEConnector.exe` 默认带有管理员权限要求（`requireAdministrator`），平时只由 `iFlyInput.exe` 在首次按下 `F10` 时才临时拉起，导致每次开机后**第一次按语音键只用来启动程序并弹两次 UAC 确认框**，按第二次才能真正录音。
   - 勾选此项后，本工具会自动在 Windows **任务计划程序** 中创建一条登录时延迟 10 秒、以最高权限静默启动 `iFlyVoice.exe` 的任务（`iFlyVoiceAutoStart`，只需当时点一次管理员确认）。此后每次开机均无弹窗且首次按语音键即可直接开始录音。

---

## 自定义轮替目标（`SayAlliFlyBridge.json`）

程序同目录下的 `SayAlliFlyBridge.json` 支持自定义要轮替的网页或桌面应用：

```json
{
  "ConfigVersion": 3,
  "HoldSyncMode": true,
  "EnableSwitchHotkeys": true,
  "Targets": [
    {
      "Label": "Antigravity 网页",
      "IsBrowser": true,
      "Processes": ["msedge", "chrome", "firefox", "brave", "vivaldi", "opera", "arc", "360chrome", "qqbrowser"],
      "Keywords": ["Antigravity"]
    },
    {
      "Label": "DeepSeek 网页",
      "IsBrowser": true,
      "Processes": ["msedge", "chrome", "firefox", "brave", "vivaldi", "opera", "arc", "360chrome", "qqbrowser"],
      "Keywords": ["DSH", "DeepSeek Harness", "DeepSeek"]
    },
    {
      "Label": "Antigravity 应用",
      "IsBrowser": false,
      "Processes": ["Antigravity"],
      "Keywords": []
    },
    {
      "Label": "OpenCode 应用",
      "IsBrowser": false,
      "Processes": ["opencode-desktop", "opencode"],
      "Keywords": []
    }
  ]
}
```

- `IsBrowser: true`：匹配对应浏览器窗口标题与标签页标题中包含 `Keywords` 任意一项的页面。
- `IsBrowser: false`：匹配 `Processes` 对应的桌面应用窗口（`Keywords` 为空时匹配该进程主窗口）。
- 修改后在托盘右键菜单点击 **“重新加载配置”** 即可立即生效。

---

## 托盘右键菜单说明

- **轮替列表**：点击任意一项可直接跳转测试聚焦效果。
- **启用轮替快捷键**：可随时开关 `Ctrl+Alt+/` 与 `Ctrl+Alt+.` 拦截。
- **按住说话模式 / 单次切换模式**：默认按住说话（按下、松开各发一次 `F10`）。
- **重新挂载键盘钩子（修复无响应）**：手动立即清理残留修饰键并重挂底层钩子。
- **开机自启本桥接程序 / 开机静默自启 讯飞语音 (免UAC弹窗) / 暂停全部桥接 / 退出**。

---

## 从源码编译

无需安装 Visual Studio，在 Windows 10/11 上直接运行 PowerShell 脚本（调用系统自带 .NET Framework 4.x `csc.exe`）：

```powershell
.\build.ps1
```

运行日志会保存在同目录的 `SayAlliFlyBridge.log` 中（自动限制在 100 KB 以内）。
