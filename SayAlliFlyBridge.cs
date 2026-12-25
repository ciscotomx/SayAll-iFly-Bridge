using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SayAlliFlyBridge
{
    [DataContract]
    internal sealed class SwitchTarget
    {
        [DataMember(Order = 0)] public string Label = "";
        [DataMember(Order = 1)] public bool IsBrowser = true;
        [DataMember(Order = 2)] public string[] Processes = new string[0];
        [DataMember(Order = 3)] public string[] Keywords = new string[0];
    }

    [DataContract]
    internal sealed class BridgeConfig
    {
        [DataMember(Order = 0)] public int ConfigVersion = 3;
        [DataMember(Order = 1)] public bool HoldSyncMode = true;
        [DataMember(Order = 2)] public bool EnableSwitchHotkeys = true;
        [DataMember(Order = 3)] public SwitchTarget[] Targets = null;

        public static string ConfigPath
        {
            get
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath) ?? AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(dir, "SayAlliFlyBridge.json");
            }
        }

        public static SwitchTarget[] CreateDefaultTargets()
        {
            string[] browsers = { "msedge", "chrome", "firefox", "brave", "vivaldi", "opera", "arc", "360chrome", "qqbrowser" };
            return new[]
            {
                new SwitchTarget
                {
                    Label = "Antigravity 网页",
                    IsBrowser = true,
                    Processes = browsers,
                    Keywords = new[] { "Antigravity" }
                },
                new SwitchTarget
                {
                    Label = "DeepSeek 网页",
                    IsBrowser = true,
                    Processes = browsers,
                    Keywords = new[] { "DSH", "DeepSeek Harness", "DeepSeek" }
                },
                new SwitchTarget
                {
                    Label = "Antigravity 应用",
                    IsBrowser = false,
                    Processes = new[] { "Antigravity" },
                    Keywords = new string[0]
                },
                new SwitchTarget
                {
                    Label = "OpenCode 应用",
                    IsBrowser = false,
                    Processes = new[] { "opencode-desktop", "opencode" },
                    Keywords = new string[0]
                }
            };
        }

        public static BridgeConfig LoadOrCreate()
        {
            string path = ConfigPath;
            bool needResave = false;
            BridgeConfig loaded = null;
            try
            {
                if (File.Exists(path))
                {
                    using (var fs = File.OpenRead(path))
                    {
                        var ser = new DataContractJsonSerializer(typeof(BridgeConfig));
                        loaded = ser.ReadObject(fs) as BridgeConfig;
                    }
                }
            }
            catch
            {
                loaded = null;
            }

            if (loaded != null)
            {
                if (loaded.ConfigVersion < 3 || loaded.Targets == null || loaded.Targets.Length == 0)
                {
                    loaded.ConfigVersion = 3;
                    if (loaded.Targets == null || loaded.Targets.Length == 0)
                    {
                        loaded.HoldSyncMode = true;
                        loaded.EnableSwitchHotkeys = true;
                        loaded.Targets = CreateDefaultTargets();
                    }
                    else
                    {
                        bool hasOpenCode = false;
                        foreach (var t in loaded.Targets)
                        {
                            if (t.Processes != null)
                            {
                                foreach (var p in t.Processes)
                                {
                                    if (string.Equals(p, "opencode-desktop", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(p, "opencode", StringComparison.OrdinalIgnoreCase))
                                    {
                                        hasOpenCode = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (!hasOpenCode)
                        {
                            var list = new List<SwitchTarget>(loaded.Targets);
                            list.Add(new SwitchTarget
                            {
                                Label = "OpenCode 应用",
                                IsBrowser = false,
                                Processes = new[] { "opencode-desktop", "opencode" },
                                Keywords = new string[0]
                            });
                            loaded.Targets = list.ToArray();
                        }
                    }
                    needResave = true;
                }
                loaded.Normalize();
                if (needResave) loaded.Save();
                return loaded;
            }

            var def = new BridgeConfig
            {
                ConfigVersion = 3,
                HoldSyncMode = true,
                EnableSwitchHotkeys = true,
                Targets = CreateDefaultTargets()
            };
            def.Save();
            return def;
        }

        public void Normalize()
        {
            if (Targets == null || Targets.Length == 0)
            {
                Targets = CreateDefaultTargets();
            }
            foreach (var t in Targets)
            {
                if (t.Processes == null) t.Processes = new string[0];
                if (t.Keywords == null) t.Keywords = new string[0];
                if (string.IsNullOrEmpty(t.Label)) t.Label = t.Processes.Length > 0 ? t.Processes[0] : "Target";
            }
        }

        public void Save()
        {
            try
            {
                using (var ms = new MemoryStream())
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, true, true, "  "))
                {
                    var ser = new DataContractJsonSerializer(typeof(BridgeConfig));
                    ser.WriteObject(writer, this);
                    writer.Flush();
                    File.WriteAllBytes(ConfigPath, ms.ToArray());
                }
            }
            catch
            {
                // Ignore write error if folder is read-only
            }
        }
    }

    internal static class Program
    {
        private const string AppName = "SayAlliFlyBridge";
        private const string MutexName = "Local\\SayAlliFlyBridge_SingleInstance";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string IFlyTaskName = "iFlyVoiceAutoStart";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                try
                {
                    if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    {
                        SetProcessDPIAware();
                    }
                }
                catch
                {
                    SetProcessDPIAware();
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new BridgeContext());
            }
        }

        internal static bool IsAutoStartEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
            {
                if (key == null) return false;
                var val = key.GetValue(AppName) as string;
                return !string.IsNullOrEmpty(val);
            }
        }

        internal static void SetAutoStart(bool enable)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key == null) return;
                if (enable)
                {
                    key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                }
                else
                {
                    key.DeleteValue(AppName, false);
                }
            }
        }

        internal static bool IsRunningAsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static string FindIFlyVoicePath()
        {
            try
            {
                string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string cfgXml = Path.Combine(commonAppData, @"iFly Info Tek\iFlyIME\iflyImeCfg.xml");
                if (File.Exists(cfgXml))
                {
                    string text = File.ReadAllText(cfgXml, Encoding.Default);
                    var m = Regex.Match(text, @"<installPath_ver2>\s*([^<]+?)\s*</installPath_ver2>", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string candidate = Path.Combine(m.Groups[1].Value.Trim(), "iFlyVoice.exe");
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            catch
            {
            }

            string[] regPaths =
            {
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\iFlyIME",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\iFlyIME"
            };
            foreach (var rp in regPaths)
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(rp, false))
                    {
                        if (key == null) continue;
                        string loc = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(loc))
                        {
                            string candidate = Path.Combine(loc.Trim(), "iFlyVoice.exe");
                            if (File.Exists(candidate)) return candidate;
                        }
                        string icon = key.GetValue("DisplayIcon") as string;
                        if (!string.IsNullOrEmpty(icon))
                        {
                            string dir = Path.GetDirectoryName(icon.Trim().Trim('"'));
                            if (!string.IsNullOrEmpty(dir))
                            {
                                string candidate = Path.Combine(dir, "iFlyVoice.exe");
                                if (File.Exists(candidate)) return candidate;
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            string[] progRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };
            foreach (var root in progRoots)
            {
                try
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    string baseDir = Path.Combine(root, @"iFlytek\iFlyIME");
                    if (!Directory.Exists(baseDir)) continue;
                    var dirs = Directory.GetDirectories(baseDir);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string candidate = Path.Combine(dirs[i], "iFlyVoice.exe");
                        if (File.Exists(candidate)) return candidate;
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        internal static bool IsIFlyVoiceAutoStartEnabled()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/Query /TN \"" + IFlyTaskName + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(3000);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static bool SetIFlyVoiceAutoStart(bool enable, out string errorMsg)
        {
            errorMsg = null;
            string tempXml = null;
            try
            {
                if (enable)
                {
                    string exePath = FindIFlyVoicePath();
                    if (string.IsNullOrEmpty(exePath))
                    {
                        errorMsg = "未在本机检测到讯飞输入法语音模块 (iFlyVoice.exe)。";
                        return false;
                    }

                    string workDir = Path.GetDirectoryName(exePath) ?? "";
                    string userSid;
                    string userName;
                    using (var id = WindowsIdentity.GetCurrent())
                    {
                        userSid = id.User != null ? id.User.Value : id.Name;
                        userName = id.Name;
                    }

                    string xml = string.Format(
                        "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                        "<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                        "  <RegistrationInfo>\r\n" +
                        "    <URI>\\{0}</URI>\r\n" +
                        "  </RegistrationInfo>\r\n" +
                        "  <Principals>\r\n" +
                        "    <Principal id=\"Author\">\r\n" +
                        "      <UserId>{1}</UserId>\r\n" +
                        "      <LogonType>InteractiveToken</LogonType>\r\n" +
                        "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                        "    </Principal>\r\n" +
                        "  </Principals>\r\n" +
                        "  <Settings>\r\n" +
                        "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                        "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                        "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                        "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                        "    <UseUnifiedSchedulingEngine>true</UseUnifiedSchedulingEngine>\r\n" +
                        "  </Settings>\r\n" +
                        "  <Triggers>\r\n" +
                        "    <LogonTrigger>\r\n" +
                        "      <Enabled>true</Enabled>\r\n" +
                        "      <Delay>PT10S</Delay>\r\n" +
                        "      <UserId>{2}</UserId>\r\n" +
                        "    </LogonTrigger>\r\n" +
                        "  </Triggers>\r\n" +
                        "  <Actions Context=\"Author\">\r\n" +
                        "    <Exec>\r\n" +
                        "      <Command>{3}</Command>\r\n" +
                        "      <WorkingDirectory>{4}</WorkingDirectory>\r\n" +
                        "    </Exec>\r\n" +
                        "  </Actions>\r\n" +
                        "</Task>\r\n",
                        SecurityElement.Escape(IFlyTaskName),
                        SecurityElement.Escape(userSid),
                        SecurityElement.Escape(userName),
                        SecurityElement.Escape(exePath),
                        SecurityElement.Escape(workDir));

                    tempXml = Path.Combine(Path.GetTempPath(), "iFlyVoiceAutoStart_" + Guid.NewGuid().ToString("N") + ".xml");
                    File.WriteAllText(tempXml, xml, Encoding.Unicode);

                    if (!RunSchtasks("/Create /TN \"" + IFlyTaskName + "\" /XML \"" + tempXml + "\" /F", true, out errorMsg))
                    {
                        return false;
                    }

                    if (Process.GetProcessesByName("iFlyVoice").Length == 0)
                    {
                        string ignore;
                        RunSchtasks("/Run /TN \"" + IFlyTaskName + "\"", false, out ignore);
                    }
                    return true;
                }
                else
                {
                    return RunSchtasks("/Delete /TN \"" + IFlyTaskName + "\" /F", true, out errorMsg);
                }
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempXml))
                {
                    try { File.Delete(tempXml); } catch { }
                }
            }
        }

        private static bool RunSchtasks(string args, bool needAdmin, out string errorMsg)
        {
            errorMsg = null;
            try
            {
                bool elevate = needAdmin && !IsRunningAsAdmin();
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = args,
                    UseShellExecute = elevate,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (elevate)
                {
                    psi.Verb = "runas";
                }
                else
                {
                    psi.CreateNoWindow = true;
                }

                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        errorMsg = "无法启动 schtasks.exe。";
                        return false;
                    }
                    p.WaitForExit(15000);
                    if (p.ExitCode != 0)
                    {
                        errorMsg = "计划任务命令返回错误码：" + p.ExitCode;
                        return false;
                    }
                    return true;
                }
            }
            catch (System.ComponentModel.Win32Exception wex)
            {
                if (wex.NativeErrorCode == 1223)
                {
                    errorMsg = "已取消管理员授权。";
                    return false;
                }
                errorMsg = wex.Message;
                return false;
            }
        }
    }

    internal enum ActionKind
    {
        TapF10,
        CycleNext,
        CyclePrev,
        FocusIndex
    }

    internal struct QueuedAction
    {
        public ActionKind Kind;
        public int TargetIndex;
    }

    internal sealed class ResolvedTarget
    {
        public AutomationElement Window;
        public AutomationElement Tab;
        public IntPtr Hwnd;
    }

    internal sealed class BridgeContext : ApplicationContext
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const uint VK_LCONTROL = 0xA2;
        private const uint VK_RCONTROL = 0xA3;
        private const uint VK_LMENU = 0xA4;
        private const uint VK_RMENU = 0xA5;       // Right Alt
        private const ushort VK_F10 = 0x79;       // F10
        private const uint VK_OEM_PERIOD = 0xBE;  // .>
        private const uint VK_OEM_2 = 0xBF;       // /?
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        private static readonly UIntPtr ExtraInfoTag = new UIntPtr(0x53414946u); // "SAIF"

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const int SW_RESTORE = 9;

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int X, int Y);

        private readonly NotifyIcon _trayIcon;
        private readonly Icon _activeIcon;
        private readonly Icon _pausedIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _lastActionItem;
        private readonly ToolStripMenuItem _enableSwitchItem;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _holdModeItem;
        private readonly ToolStripMenuItem _toggleModeItem;
        private readonly ToolStripMenuItem _autoStartItem;
        private readonly ToolStripMenuItem _iFlyAutoStartItem;
        private readonly List<ToolStripMenuItem> _targetMenuItems = new List<ToolStripMenuItem>();

        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookHandle = IntPtr.Zero;
        private readonly BlockingCollection<QueuedAction> _actionQueue = new BlockingCollection<QueuedAction>();
        private readonly Thread _workerThread;
        private readonly System.Windows.Forms.Timer _watchdogTimer;
        private readonly SynchronizationContext _uiContext;

        private BridgeConfig _config;
        private volatile bool _paused = false;
        private bool _isRightAltDown = false;
        private int _stuckRightAltTicks = 0;
        private bool _isLCtrlDown = false;
        private bool _isRCtrlDown = false;
        private bool _isLAltDown = false;
        private bool _swallowedSlashDown = false;
        private bool _swallowedPeriodDown = false;

        public BridgeContext()
        {
            _config = BridgeConfig.LoadOrCreate();

            _statusItem = new ToolStripMenuItem("SayAll → 讯飞语音桥接：运行中") { Enabled = false };
            _lastActionItem = new ToolStripMenuItem("最近切页：等待触发") { Enabled = false };
            _enableSwitchItem = new ToolStripMenuItem("启用轮替快捷键 (Ctrl+Alt+/ 下一个, Ctrl+Alt+. 上一个)", null, OnToggleSwitchHotkeys) { Checked = _config.EnableSwitchHotkeys };
            _holdModeItem = new ToolStripMenuItem("按住说话模式（按下/松开各触发 F10）", null, OnSelectHoldMode) { Checked = _config.HoldSyncMode };
            _toggleModeItem = new ToolStripMenuItem("单次切换模式（仅按下触发 F10）", null, OnSelectToggleMode) { Checked = !_config.HoldSyncMode };
            _pauseItem = new ToolStripMenuItem("暂停全部桥接", null, OnTogglePause);
            _autoStartItem = new ToolStripMenuItem("开机自启本桥接程序", null, OnToggleAutoStart) { Checked = Program.IsAutoStartEnabled() };
            _iFlyAutoStartItem = new ToolStripMenuItem("开机静默自启 讯飞语音 (免UAC弹窗)", null, OnToggleIFlyAutoStart) { Checked = Program.IsIFlyVoiceAutoStartEnabled() };

            _menu = new ContextMenuStrip();
            _menu.Opening += (s, e) =>
            {
                _autoStartItem.Checked = Program.IsAutoStartEnabled();
                _iFlyAutoStartItem.Checked = Program.IsIFlyVoiceAutoStartEnabled();
            };
            RebuildMenu();
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            _activeIcon = CreateTrayIcon(true);
            _pausedIcon = CreateTrayIcon(false);

            _trayIcon = new NotifyIcon
            {
                Icon = _activeIcon,
                Text = "SayAll → 讯飞桥接 & 多应用轮替",
                ContextMenuStrip = _menu,
                Visible = true
            };

            _workerThread = new Thread(WorkerLoop) { IsBackground = true };
            _workerThread.SetApartmentState(ApartmentState.STA);
            _workerThread.Start();

            _hookProc = HookCallback;
            InstallKeyboardHook("startup");

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _watchdogTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            _watchdogTimer.Tick += OnWatchdogTick;
            _watchdogTimer.Start();

            ClearPhantomRightAltIfStuck("startup");
        }

        private static string LogPath
        {
            get
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath) ?? AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(dir, "SayAlliFlyBridge.log");
            }
        }

        private static void WriteLog(string msg)
        {
            try
            {
                string path = LogPath;
                if (File.Exists(path) && new FileInfo(path).Length > 100 * 1024)
                {
                    File.WriteAllText(path, "", Encoding.UTF8);
                }
                File.AppendAllText(path, string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} {1}\r\n", DateTime.Now, msg), Encoding.UTF8);
            }
            catch
            {
            }
        }

        private void InstallKeyboardHook(string reason)
        {
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            _isRightAltDown = false;
            _isLCtrlDown = false;
            _isRCtrlDown = false;
            _isLAltDown = false;
            _swallowedSlashDown = false;
            _swallowedPeriodDown = false;

            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(curModule.ModuleName), 0);
            }

            if (_hookHandle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                WriteLog("InstallKeyboardHook failed (" + reason + ") err=" + err);
                if (reason == "startup" || reason == "manual")
                {
                    System.Windows.Forms.MessageBox.Show("安装底层键盘钩子失败，错误码：" + err, "SayAll 桥接", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            else
            {
                WriteLog("InstallKeyboardHook ok (" + reason + ")");
            }
        }

        private void RunOnUi(Action action)
        {
            if (_uiContext != null)
            {
                _uiContext.Post(_ => action(), null);
            }
            else
            {
                action();
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.RemoteConnect)
            {
                string tag = "session_" + e.Reason;
                RunOnUi(() =>
                {
                    ClearPhantomRightAltIfStuck(tag);
                    InstallKeyboardHook(tag);
                });
            }
            else if (e.Reason == SessionSwitchReason.SessionLock)
            {
                RunOnUi(() => ClearPhantomRightAltIfStuck("session_lock"));
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                RunOnUi(() =>
                {
                    ClearPhantomRightAltIfStuck("power_resume");
                    InstallKeyboardHook("power_resume");
                });
            }
        }

        private void OnWatchdogTick(object sender, EventArgs e)
        {
            bool winAltDown = (GetAsyncKeyState((int)VK_RMENU) & 0x8000) != 0;
            if (!_isRightAltDown && winAltDown)
            {
                _stuckRightAltTicks++;
                if (_stuckRightAltTicks >= 2)
                {
                    _stuckRightAltTicks = 0;
                    ClearPhantomRightAltIfStuck("watchdog");
                }
            }
            else
            {
                _stuckRightAltTicks = 0;
            }
        }

        private static void ClearPhantomRightAltIfStuck(string reason)
        {
            if ((GetAsyncKeyState((int)VK_RMENU) & 0x8000) != 0)
            {
                var up = new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = (ushort)VK_RMENU,
                            wScan = (ushort)MapVirtualKey(VK_RMENU, 0),
                            dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP,
                            time = 0,
                            dwExtraInfo = ExtraInfoTag
                        }
                    }
                };
                SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
                WriteLog("Cleared phantom RightAlt (" + reason + ")");
            }
        }

        private void RebuildMenu()
        {
            _menu.Items.Clear();
            _targetMenuItems.Clear();

            _menu.Items.Add(_statusItem);
            _menu.Items.Add(_lastActionItem);
            _menu.Items.Add(new ToolStripSeparator());

            var header = new ToolStripMenuItem("轮替列表（+ 下一个 / - 上一个）：") { Enabled = false };
            _menu.Items.Add(header);

            for (int i = 0; i < _config.Targets.Length; i++)
            {
                int idx = i;
                var t = _config.Targets[i];
                var item = new ToolStripMenuItem(string.Format("  {0}. {1}", i + 1, t.Label), null, (s, e) =>
                    _actionQueue.Add(new QueuedAction { Kind = ActionKind.FocusIndex, TargetIndex = idx }));
                _targetMenuItems.Add(item);
                _menu.Items.Add(item);
            }

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_enableSwitchItem);
            _menu.Items.Add(_holdModeItem);
            _menu.Items.Add(_toggleModeItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("重新挂载键盘钩子（修复无响应）", null, (s, e) => { ClearPhantomRightAltIfStuck("manual"); InstallKeyboardHook("manual"); }));
            _menu.Items.Add(new ToolStripMenuItem("打开配置文件 (SayAlliFlyBridge.json)", null, OnOpenConfig));
            _menu.Items.Add(new ToolStripMenuItem("重新加载配置", null, OnReloadConfig));
            _menu.Items.Add(_pauseItem);
            _menu.Items.Add(_autoStartItem);
            _menu.Items.Add(_iFlyAutoStartItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("退出", null, OnExit));
        }

        private void SetLastStatus(string text)
        {
            try
            {
                if (_trayIcon != null && _trayIcon.ContextMenuStrip != null && _trayIcon.ContextMenuStrip.IsHandleCreated)
                {
                    _trayIcon.ContextMenuStrip.BeginInvoke((Action)(() => _lastActionItem.Text = text));
                }
                else
                {
                    _lastActionItem.Text = text;
                }
            }
            catch
            {
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_paused)
            {
                int msg = wParam.ToInt32();
                bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                if (isDown || isUp)
                {
                    var kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (kb.dwExtraInfo != ExtraInfoTag)
                    {
                        if (kb.vkCode == VK_LCONTROL) _isLCtrlDown = isDown;
                        else if (kb.vkCode == VK_RCONTROL) _isRCtrlDown = isDown;
                        else if (kb.vkCode == VK_LMENU) _isLAltDown = isDown;

                        if (kb.vkCode == VK_RMENU)
                        {
                            if (isDown)
                            {
                                if (!_isRightAltDown)
                                {
                                    _isRightAltDown = true;
                                    _actionQueue.Add(new QueuedAction { Kind = ActionKind.TapF10 });
                                }
                                return (IntPtr)1;
                            }
                            else
                            {
                                if (_isRightAltDown)
                                {
                                    _isRightAltDown = false;
                                    if (_config.HoldSyncMode)
                                    {
                                        _actionQueue.Add(new QueuedAction { Kind = ActionKind.TapF10 });
                                    }
                                }
                                // If Windows itself thinks RightAlt is stuck down, let the Up event pass through to unstick it
                                if ((GetAsyncKeyState((int)VK_RMENU) & 0x8000) != 0)
                                {
                                    return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                                }
                                return (IntPtr)1;
                            }
                        }

                        if (_config.EnableSwitchHotkeys)
                        {
                            bool ctrlHeld = _isLCtrlDown || _isRCtrlDown || (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                            bool altHeld = _isLAltDown || _isRightAltDown || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

                            if (kb.vkCode == VK_OEM_2)
                            {
                                if (isDown && ctrlHeld && altHeld)
                                {
                                    if (!_swallowedSlashDown)
                                    {
                                        _swallowedSlashDown = true;
                                        _actionQueue.Add(new QueuedAction { Kind = ActionKind.CycleNext });
                                    }
                                    return (IntPtr)1;
                                }
                                if (isUp && _swallowedSlashDown)
                                {
                                    _swallowedSlashDown = false;
                                    return (IntPtr)1;
                                }
                            }

                            if (kb.vkCode == VK_OEM_PERIOD)
                            {
                                if (isDown && ctrlHeld && altHeld)
                                {
                                    if (!_swallowedPeriodDown)
                                    {
                                        _swallowedPeriodDown = true;
                                        _actionQueue.Add(new QueuedAction { Kind = ActionKind.CyclePrev });
                                    }
                                    return (IntPtr)1;
                                }
                                if (isUp && _swallowedPeriodDown)
                                {
                                    _swallowedPeriodDown = false;
                                    return (IntPtr)1;
                                }
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private void WorkerLoop()
        {
            foreach (var action in _actionQueue.GetConsumingEnumerable())
            {
                try
                {
                    switch (action.Kind)
                    {
                        case ActionKind.TapF10:
                            SendF10Tap();
                            Thread.Sleep(30);
                            break;
                        case ActionKind.CycleNext:
                            WaitModifiersReleased();
                            CycleTarget(1);
                            break;
                        case ActionKind.CyclePrev:
                            WaitModifiersReleased();
                            CycleTarget(-1);
                            break;
                        case ActionKind.FocusIndex:
                            FocusTargetByIndex(action.TargetIndex);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    SetLastStatus("最近切页异常：" + ex.Message);
                }
            }
        }

        private static void WaitModifiersReleased()
        {
            for (int i = 0; i < 25; i++)
            {
                bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                if (!ctrl && !alt) break;
                Thread.Sleep(10);
            }
        }

        private static void SendF10Tap()
        {
            ushort scan = (ushort)MapVirtualKey(VK_F10, 0);
            var down = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_F10,
                        wScan = scan,
                        dwFlags = 0,
                        time = 0,
                        dwExtraInfo = ExtraInfoTag
                    }
                }
            };
            SendInput(1, new[] { down }, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(20);

            var up = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = VK_F10,
                        wScan = scan,
                        dwFlags = KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = ExtraInfoTag
                    }
                }
            };
            SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
        }

        private static List<AutomationElement> GetTopLevelWindows()
        {
            var list = new List<AutomationElement>();
            var root = AutomationElement.RootElement;
            var winCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
            var wins = root.FindAll(TreeScope.Children, winCond);
            foreach (AutomationElement w in wins)
            {
                list.Add(w);
            }
            return list;
        }

        private static string GetProcessNameSafe(AutomationElement win)
        {
            try
            {
                int pid = win.Current.ProcessId;
                using (var proc = Process.GetProcessById(pid))
                {
                    return proc.ProcessName ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private int DetectCurrentTargetIndex(List<AutomationElement> topWins)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return -1;

            AutomationElement fgWin = null;
            foreach (var w in topWins)
            {
                try
                {
                    if (new IntPtr(w.Current.NativeWindowHandle) == fg)
                    {
                        fgWin = w;
                        break;
                    }
                }
                catch
                {
                }
            }
            if (fgWin == null) return -1;

            string fgProc = GetProcessNameSafe(fgWin);
            string fgTitle = string.Empty;
            try { fgTitle = fgWin.Current.Name ?? string.Empty; } catch { }

            for (int i = 0; i < _config.Targets.Length; i++)
            {
                var t = _config.Targets[i];
                var procs = new HashSet<string>(t.Processes, StringComparer.OrdinalIgnoreCase);
                if (!procs.Contains(fgProc)) continue;

                if (t.Keywords == null || t.Keywords.Length == 0 || ContainsKeyword(fgTitle, t.Keywords))
                {
                    return i;
                }
            }
            return -1;
        }

        private static ResolvedTarget ResolveTarget(SwitchTarget t, List<AutomationElement> topWins)
        {
            var procs = new HashSet<string>(t.Processes, StringComparer.OrdinalIgnoreCase);
            var matchingProcWins = new List<AutomationElement>();

            foreach (var w in topWins)
            {
                try
                {
                    string pname = GetProcessNameSafe(w);
                    if (!procs.Contains(pname)) continue;
                    matchingProcWins.Add(w);

                    if (!t.IsBrowser)
                    {
                        Rect r = w.Current.BoundingRectangle;
                        IntPtr h = new IntPtr(w.Current.NativeWindowHandle);
                        bool usable = IsIconic(h) || (!r.IsEmpty && !double.IsInfinity(r.X) && r.Width >= 200 && r.Height >= 150);
                        if (!usable) continue;

                        if (t.Keywords == null || t.Keywords.Length == 0 || ContainsKeyword(w.Current.Name, t.Keywords))
                        {
                            return new ResolvedTarget { Window = w, Tab = null, Hwnd = h };
                        }
                    }
                    else
                    {
                        if (ContainsKeyword(w.Current.Name, t.Keywords))
                        {
                            return new ResolvedTarget { Window = w, Tab = null, Hwnd = new IntPtr(w.Current.NativeWindowHandle) };
                        }
                    }
                }
                catch
                {
                }
            }

            if (t.IsBrowser)
            {
                foreach (var w in matchingProcWins)
                {
                    var tab = FindMatchingBrowserTab(w, t.Keywords);
                    if (tab != null)
                    {
                        return new ResolvedTarget { Window = w, Tab = tab, Hwnd = new IntPtr(w.Current.NativeWindowHandle) };
                    }
                }
            }

            return null;
        }

        private void CycleTarget(int direction)
        {
            var targets = _config.Targets;
            if (targets == null || targets.Length == 0) return;

            var topWins = GetTopLevelWindows();
            int currentIdx = DetectCurrentTargetIndex(topWins);
            int n = targets.Length;

            int startIdx = currentIdx >= 0
                ? currentIdx
                : (direction > 0 ? n - 1 : 0);

            for (int step = 1; step <= n; step++)
            {
                int idx = ((startIdx + direction * step) % n + n) % n;
                var resolved = ResolveTarget(targets[idx], topWins);
                if (resolved != null)
                {
                    ActivateResolvedTarget(targets[idx], resolved);
                    return;
                }
            }

            SetLastStatus("最近切页：没有已打开的目标窗口");
        }

        private void FocusTargetByIndex(int index)
        {
            if (_config.Targets == null || index < 0 || index >= _config.Targets.Length) return;
            var topWins = GetTopLevelWindows();
            var resolved = ResolveTarget(_config.Targets[index], topWins);
            if (resolved == null)
            {
                SetLastStatus("最近切页：未打开 [" + _config.Targets[index].Label + "]");
                return;
            }
            ActivateResolvedTarget(_config.Targets[index], resolved);
        }

        private void ActivateResolvedTarget(SwitchTarget target, ResolvedTarget resolved)
        {
            if (resolved.Hwnd == IntPtr.Zero) return;

            ActivateWindow(resolved.Hwnd);

            if (resolved.Tab != null)
            {
                bool switched = false;
                object patObj;
                if (resolved.Tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out patObj))
                {
                    var selPat = (SelectionItemPattern)patObj;
                    if (!selPat.Current.IsSelected)
                    {
                        selPat.Select();
                        Thread.Sleep(40);
                        if (!selPat.Current.IsSelected)
                        {
                            Rect tabRect = resolved.Tab.Current.BoundingRectangle;
                            if (!tabRect.IsEmpty && !double.IsInfinity(tabRect.X))
                            {
                                ClickAndRestore((int)(tabRect.Left + tabRect.Width / 2), (int)(tabRect.Top + tabRect.Height / 2));
                            }
                        }
                        switched = true;
                    }
                }
                else
                {
                    Rect tabRect = resolved.Tab.Current.BoundingRectangle;
                    if (!tabRect.IsEmpty && !double.IsInfinity(tabRect.X))
                    {
                        ClickAndRestore((int)(tabRect.Left + tabRect.Width / 2), (int)(tabRect.Top + tabRect.Height / 2));
                        switched = true;
                    }
                }

                if (switched)
                {
                    Thread.Sleep(110);
                }
            }
            else
            {
                Thread.Sleep(60);
            }

            string focusedName = FocusChatInputInWindow(resolved.Window);
            if (string.IsNullOrEmpty(focusedName))
            {
                // Electron/Chromium apps may initialize accessibility tree lazily on the first UIA query
                Thread.Sleep(160);
                focusedName = FocusChatInputInWindow(resolved.Window);
            }

            SetLastStatus("最近切页：" + target.Label + (string.IsNullOrEmpty(focusedName) ? "（已切窗口）" : " → " + focusedName));
        }

        private static bool ContainsKeyword(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var kw in keywords)
            {
                if (!string.IsNullOrWhiteSpace(kw) && text.IndexOf(kw.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static AutomationElement FindMatchingBrowserTab(AutomationElement win, string[] keywords)
        {
            var walker = TreeWalker.ControlViewWalker;
            var queue = new Queue<AutomationElement>();
            queue.Enqueue(win);
            int visited = 0;

            while (queue.Count > 0 && visited < 600)
            {
                var node = queue.Dequeue();
                visited++;

                AutomationElement child;
                try
                {
                    child = walker.GetFirstChild(node);
                }
                catch
                {
                    continue;
                }

                while (child != null)
                {
                    try
                    {
                        var ct = child.Current.ControlType;
                        if (ct == ControlType.TabItem)
                        {
                            if (ContainsKeyword(child.Current.Name, keywords))
                            {
                                return child;
                            }
                        }
                        else if (ct != ControlType.Document)
                        {
                            queue.Enqueue(child);
                        }
                        child = walker.GetNextSibling(child);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
            return null;
        }

        private static void ActivateWindow(IntPtr hwnd)
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
                Thread.Sleep(80);
            }

            IntPtr fg = GetForegroundWindow();
            if (fg == hwnd) return;

            uint fgPid;
            uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out fgPid) : 0;
            uint curTid = GetCurrentThreadId();
            bool attached = false;

            if (fgTid != 0 && fgTid != curTid)
            {
                attached = AttachThreadInput(curTid, fgTid, true);
            }

            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(curTid, fgTid, false);
                }
            }

            if (GetForegroundWindow() != hwnd)
            {
                SwitchToThisWindow(hwnd, true);
            }
        }

        private static string FocusChatInputInWindow(AutomationElement win)
        {
            var docCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
            var docs = win.FindAll(TreeScope.Descendants, docCond);

            AutomationElement activeDoc = null;
            double bestDocArea = 0;

            foreach (AutomationElement d in docs)
            {
                try
                {
                    if (d.Current.IsOffscreen) continue;
                    Rect r = d.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsInfinity(r.X) || r.Width < 200 || r.Height < 200) continue;

                    double area = r.Width * r.Height;
                    if (string.Equals(d.Current.AutomationId, "RootWebArea", StringComparison.OrdinalIgnoreCase))
                    {
                        area += 10000000;
                    }
                    if (area > bestDocArea)
                    {
                        bestDocArea = area;
                        activeDoc = d;
                    }
                }
                catch
                {
                }
            }

            AutomationElement searchRoot = activeDoc ?? win;

            var inputCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)
            );
            var candidates = searchRoot.FindAll(TreeScope.Descendants, inputCond);

            AutomationElement bestInput = null;
            Rect bestRect = Rect.Empty;
            double bestScore = double.MinValue;

            foreach (AutomationElement el in candidates)
            {
                try
                {
                    if (!el.Current.IsKeyboardFocusable || !el.Current.IsEnabled || el.Current.IsOffscreen) continue;
                    Rect r = el.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsInfinity(r.X) || double.IsInfinity(r.Y) || r.Width < 100 || r.Height < 18) continue;

                    double score = r.Top + r.Width * 0.1;
                    string name = el.Current.Name ?? string.Empty;
                    if (HasInputNameHint(name))
                    {
                        score += 5000;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestInput = el;
                        bestRect = r;
                    }
                }
                catch
                {
                }
            }

            if (bestInput == null) return null;

            string bestName = bestInput.Current.Name ?? "输入框";
            try
            {
                bestInput.SetFocus();
            }
            catch
            {
            }

            if (!bestRect.IsEmpty && !double.IsInfinity(bestRect.X))
            {
                int clickX = (int)(bestRect.Left + Math.Min(80, bestRect.Width * 0.35));
                int clickY = (int)(bestRect.Top + bestRect.Height * 0.5);
                ClickAndRestore(clickX, clickY);
            }

            return bestName;
        }

        private static bool HasInputNameHint(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string[] hints = { "message", "input", "发消息", "创建任务", "输入", "提示词", "ask", "prompt", "chat", "send", "对话" };
            foreach (var h in hints)
            {
                if (name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static void ClickAndRestore(int x, int y)
        {
            POINT oldPt;
            bool hasOld = GetCursorPos(out oldPt);

            SetCursorPos(x, y);
            Thread.Sleep(15);

            var down = new INPUT
            {
                type = INPUT_MOUSE,
                u = new InputUnion
                {
                    mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN, dwExtraInfo = ExtraInfoTag }
                }
            };
            var up = new INPUT
            {
                type = INPUT_MOUSE,
                u = new InputUnion
                {
                    mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = ExtraInfoTag }
                }
            };
            SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(INPUT)));

            if (hasOld)
            {
                Thread.Sleep(15);
                SetCursorPos(oldPt.X, oldPt.Y);
            }
        }

        private void OnToggleSwitchHotkeys(object sender, EventArgs e)
        {
            _config.EnableSwitchHotkeys = !_config.EnableSwitchHotkeys;
            _enableSwitchItem.Checked = _config.EnableSwitchHotkeys;
            _config.Save();
        }

        private void OnTogglePause(object sender, EventArgs e)
        {
            _paused = !_paused;
            _isRightAltDown = false;
            _isLCtrlDown = false;
            _isRCtrlDown = false;
            _isLAltDown = false;
            _swallowedSlashDown = false;
            _swallowedPeriodDown = false;
            _pauseItem.Checked = _paused;
            _statusItem.Text = _paused ? "SayAll → 讯飞语音桥接：已暂停" : "SayAll → 讯飞语音桥接：运行中";
            _trayIcon.Icon = _paused ? _pausedIcon : _activeIcon;
        }

        private void OnSelectHoldMode(object sender, EventArgs e)
        {
            _config.HoldSyncMode = true;
            _holdModeItem.Checked = true;
            _toggleModeItem.Checked = false;
            _config.Save();
        }

        private void OnSelectToggleMode(object sender, EventArgs e)
        {
            _config.HoldSyncMode = false;
            _holdModeItem.Checked = false;
            _toggleModeItem.Checked = true;
            _config.Save();
        }

        private void OnOpenConfig(object sender, EventArgs e)
        {
            if (!File.Exists(BridgeConfig.ConfigPath))
            {
                _config.Save();
            }
            Process.Start("notepad.exe", "\"" + BridgeConfig.ConfigPath + "\"");
        }

        private void OnReloadConfig(object sender, EventArgs e)
        {
            _config = BridgeConfig.LoadOrCreate();
            _enableSwitchItem.Checked = _config.EnableSwitchHotkeys;
            _holdModeItem.Checked = _config.HoldSyncMode;
            _toggleModeItem.Checked = !_config.HoldSyncMode;
            RebuildMenu();
        }

        private void OnToggleAutoStart(object sender, EventArgs e)
        {
            bool next = !_autoStartItem.Checked;
            Program.SetAutoStart(next);
            bool enabled = Program.IsAutoStartEnabled();
            _autoStartItem.Checked = enabled;

            if (enabled && !Program.IsIFlyVoiceAutoStartEnabled() && !string.IsNullOrEmpty(Program.FindIFlyVoicePath()))
            {
                var ans = System.Windows.Forms.MessageBox.Show(
                    "检测到本机安装了讯飞语音输入法 (iFlyVoice.exe)。\n\n" +
                    "是否同时开启「开机静默自启 讯飞语音 (免UAC弹窗)」？\n" +
                    "（仅需现在点一次“是”授予管理员权限，以后每次开机自动就绪，不再弹两次确认框，且首次按语音键即可直接识别）",
                    "SayAll 桥接",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (ans == DialogResult.Yes)
                {
                    string err;
                    if (!Program.SetIFlyVoiceAutoStart(true, out err) && !string.IsNullOrEmpty(err))
                    {
                        System.Windows.Forms.MessageBox.Show(err, "SayAll 桥接", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    _iFlyAutoStartItem.Checked = Program.IsIFlyVoiceAutoStartEnabled();
                }
            }
        }

        private void OnToggleIFlyAutoStart(object sender, EventArgs e)
        {
            bool next = !_iFlyAutoStartItem.Checked;
            string err;
            if (!Program.SetIFlyVoiceAutoStart(next, out err) && !string.IsNullOrEmpty(err))
            {
                System.Windows.Forms.MessageBox.Show(err, "SayAll 桥接", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            _iFlyAutoStartItem.Checked = Program.IsIFlyVoiceAutoStartEnabled();
        }

        private void OnExit(object sender, EventArgs e)
        {
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            if (_watchdogTimer != null)
            {
                _watchdogTimer.Stop();
                _watchdogTimer.Dispose();
            }
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            ClearPhantomRightAltIfStuck("exit");
            _actionQueue.CompleteAdding();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _activeIcon.Dispose();
            _pausedIcon.Dispose();
            base.ExitThreadCore();
        }

        private static Icon CreateTrayIcon(bool active)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(active ? Color.FromArgb(24, 144, 255) : Color.FromArgb(140, 140, 140)))
                {
                    g.FillEllipse(bg, 2, 2, 28, 28);
                }
                using (var font = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("F10", font, fg, new RectangleF(1, 2, 30, 28), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }
    }
}
