using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    // Only the worker thread owns window state and HICONs. Shell or window messages
    // to an app that has stopped responding must never stall the launcher UI.
    public sealed class RunningTaskbarIcons : IDisposable
    {
        const uint GetIcon = 0x007f, SetIcon = 0x0080;
        const uint AbortIfHung = 2, Block = 1, ErrorOnExit = 32;
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        readonly object gate = new object();
        readonly Thread worker;
        readonly SecurityIdentifier user;
        readonly Dictionary<IntPtr, Window> windows = new Dictionary<IntPtr, Window>();
        Dictionary<string, string> desired = new Dictionary<string, string>(Paths);
        bool stopping;
        long revision;
        // New windows are looked for every two seconds for ten seconds after somebody changed to another window: that may be a new
        // one, and can still change its icon for a moment. Without such a change a look every half minute is enough. Windows calls on
        // the thread that made this object, which has a message loop.
        const int Soon = 2000, Rest = 30000;
        readonly WinEvent changed;
        readonly IntPtr hook;
        long lookUntil;
        // Windows of other programs, by their process: each is asked for its program once.
        readonly Dictionary<IntPtr, uint> others = new Dictionary<IntPtr, uint>();
        static long After(int milliseconds) { return Stopwatch.GetTimestamp() + milliseconds / 1000 * Stopwatch.Frequency; }

        public RunningTaskbarIcons()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) user = identity.User;
            lookUntil = After(10000);
            changed = delegate { lock (gate) { lookUntil = After(10000); revision++; Monitor.Pulse(gate); } };
            hook = SetWinEventHook(3, 3, IntPtr.Zero, changed, 0, 0, 2); // EVENT_SYSTEM_FOREGROUND, not of this process
            worker = new Thread(Watch) { IsBackground = true, Name = "BetterIcon running window icons" };
            worker.Start();
        }

        static string AppName(string value)
        {
            return value.Replace("-", "").Replace("_", "").Replace(" ", "");
        }

        public void Update(IEnumerable<AppEntry> apps)
        {
            var matches = new Dictionary<string, List<AppEntry>>(Paths);
            foreach (AppEntry app in apps) {
                // Application is the canonical ArtCraft name from shortcut discovery, or the key of an app the user added.
                // A renamed shortcut to a Python/command/browser host cannot identify its windows.
                if (String.IsNullOrEmpty(app.Application) || !File.Exists(app.Target) ||
                    !Paths.Equals(Path.GetExtension(app.Target), ".exe") ||
                    !(Paths.Equals(AppName(Path.GetFileNameWithoutExtension(app.Target)), AppName(app.Application)) ||
                        ArtCraftApps.IsNamed(Path.GetFileNameWithoutExtension(app.Target), app.Application)) ||
                    !File.Exists(app.AppliedIconPath) || !Paths.Equals(Path.GetExtension(app.AppliedIconPath), ".ico")) continue;
                string target = Path.GetFullPath(app.Target);
                List<AppEntry> entries;
                if (!matches.TryGetValue(target, out entries)) matches.Add(target, entries = new List<AppEntry>());
                entries.Add(app);
            }
            var next = new Dictionary<string, string>(Paths);
            foreach (var match in matches) {
                // Two shortcuts can launch the identical executable. Prefer the user's
                // applied choice. If equally scoped shortcuts disagree, leave the app in control.
                var personal = match.Value.Where(app => (app.AppliedIconScope ?? app.Scope) == "CurrentUser");
                var icons = (personal.Any() ? personal : match.Value).Select(app => Path.GetFullPath(app.AppliedIconPath)).Distinct(Paths).ToArray();
                if (icons.Length == 1) next.Add(match.Key, icons[0]);
            }
            lock (gate) {
                if (stopping) return;
                desired = next;
                revision++;
                Monitor.Pulse(gate);
            }
        }

        public void Dispose()
        {
            lock (gate) {
                if (stopping) return;
                stopping = true;
                desired = new Dictionary<string, string>(Paths);
                Monitor.Pulse(gate);
            }
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            worker.Join(2000);
        }

        void Watch()
        {
            Dictionary<string, string> before = null; long next = 0;
            for (;;) {
                Dictionary<string, string> targets;
                long observed, now = Stopwatch.GetTimestamp();
                bool final, soon;
                lock (gate) { targets = desired; observed = revision; final = stopping; soon = hook == IntPtr.Zero || now < lookUntil; }
                // Other programs count now, or there have been thousands of windows since.
                if (targets != before || others.Count > 4096) { others.Clear(); before = targets; next = 0; }
                if (targets.Count > 0 && (soon || now >= next)) { Discover(targets); next = After(Rest); }
                foreach (Window window in windows.Values.ToArray()) {
                    uint pid;
                    bool gone = GetWindowThreadProcessId(window.Handle, out pid) != window.ThreadId || pid != window.ProcessId;
                    string artwork;
                    targets.TryGetValue(window.Target, out artwork);
                    if (!gone) {
                        window.Small.Update(window.Handle, 0, artwork);
                        window.Large.Update(window.Handle, 1, artwork);
                        window.Group.Update(window.Handle, artwork);
                    }
                    if (gone || final || (artwork == null && !window.Small.HasIcons && !window.Large.HasIcons && !window.Group.Applied)) {
                        if (gone) { window.Small.Release(); window.Large.Release(); }
                        CloseHandle(window.Process);
                        windows.Remove(window.Handle);
                    }
                }
                if (final) return;
                lock (gate) {
                    if (!stopping && observed == revision)
                        // The windows that have BetterIcon's icon are looked at every time: an app may have set its own again.
                        Monitor.Wait(gate, targets.Count == 0 && windows.Count == 0 ? Timeout.Infinite : soon || windows.Count > 0 ? Soon : Rest);
                }
            }
        }

        void Discover(Dictionary<string, string> targets)
        {
            // EnumWindows enumerates the calling desktop. Test the resolved executable
            // and token owner before sending any messages; leave helper/owned/tool windows alone.
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                if (windows.ContainsKey(hwnd) || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero ||
                    (GetWindowLong(hwnd, -20) & 0x80) != 0) return true;
                uint pid, known;
                uint thread = GetWindowThreadProcessId(hwnd, out pid);
                if (others.TryGetValue(hwnd, out known) && known == pid) return true;
                others[hwnd] = pid;
                IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
                if (process == IntPtr.Zero) return true;
                try {
                    string path = ProgramOf(process);
                    if (path == null || !targets.ContainsKey(path) || !IsSameUser(process, user)) return true;
                    // Keeping the process object alive prevents its PID from being recycled.
                    windows.Add(hwnd, new Window { Handle = hwnd, Process = process, ThreadId = thread, ProcessId = pid, Target = path });
                    others.Remove(hwnd);
                    process = IntPtr.Zero;
                }
                finally { if (process != IntPtr.Zero) CloseHandle(process); }
                return true;
            }, IntPtr.Zero);
        }

        // The full path of the program a process runs, or null.
        internal static string ProgramOf(IntPtr process)
        {
            var image = new StringBuilder(512);
            int size = image.Capacity;
            if (!QueryFullProcessImageName(process, 0, image, ref size)) {
                if (Marshal.GetLastWin32Error() != 122) return null; // ERROR_INSUFFICIENT_BUFFER
                image.EnsureCapacity(32768);
                size = image.Capacity;
                if (!QueryFullProcessImageName(process, 0, image, ref size)) return null;
            }
            return image.ToString();
        }

        // Whether a process is this user's, and not an administrator's.
        internal static bool IsSameUser(IntPtr process, SecurityIdentifier user)
        {
            IntPtr token;
            if (!OpenProcessToken(process, 8, out token)) return false; // TOKEN_QUERY
            try {
                int elevated, bytes;
                if (!GetTokenInformation(token, 20, out elevated, sizeof(int), out bytes) || elevated != 0) return false;
                using (var identity = new WindowsIdentity(token)) return user.Equals(identity.User);
            }
            catch (System.Security.SecurityException) { return false; }
            catch (ArgumentException) { return false; }
            finally { CloseHandle(token); }
        }

        sealed class Window
        {
            internal IntPtr Handle, Process;
            internal uint ThreadId, ProcessId;
            internal string Target;
            internal readonly IconSlot Small = new IconSlot(), Large = new IconSlot();
            internal readonly GroupIcon Group = new GroupIcon();
        }

        // An explicit AppUserModelID window may publish a separate icon for its whole
        // taskbar group. Retain its identity and command. With no published resource
        // Windows already uses the matching shortcut; creating a new property on a
        // foreign window would require removing it before that app destroys the window.
        sealed class GroupIcon
        {
            string original, installed;
            internal bool Applied { get { return installed != null; } }

            internal void Update(IntPtr hwnd, string path)
            {
                if (path == null && !Applied) return;
                Guid iid = typeof(IPropertyStore).GUID;
                IPropertyStore store;
                if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) < 0 || store == null) return;
                try {
                    string appId, current;
                    if (!ReadString(store, 5, out appId) || !ReadString(store, 3, out current)) return;
                    if (current != installed) installed = null;
                    string next = path == null || String.IsNullOrEmpty(appId) ? null : path + ",0";
                    if (next == null) {
                        if (Applied && WriteIcon(store, original)) installed = null;
                    } else if (!String.IsNullOrEmpty(current) && current != next) {
                        if (!Applied) original = current;
                        if (WriteIcon(store, next)) installed = next;
                    }
                }
                finally { Marshal.ReleaseComObject(store); }
            }

            static bool WriteIcon(IPropertyStore store, string text)
            {
                var key = new PropertyKey(3);
                var value = new PropVariant { Type = 31, Pointer = Marshal.StringToCoTaskMemUni(text) };
                try { return store.SetValue(ref key, ref value) >= 0; }
                finally { PropVariantClear(ref value); }
            }
        }

        internal static bool ReadString(IPropertyStore store, uint id, out string text)
        {
            var key = new PropertyKey(id);
            PropVariant value;
            int hr = store.GetValue(ref key, out value);
            try {
                text = value.Type == 31 && hr >= 0 ? Marshal.PtrToStringUni(value.Pointer) : null;
                return hr >= 0 && (value.Type == 0 || value.Type == 31); // VT_EMPTY / VT_LPWSTR
            }
            finally { PropVariantClear(ref value); }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyKey
        {
            static readonly Guid AppUserModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
            Guid format;
            uint property;
            internal PropertyKey(uint id) { format = AppUserModel; property = id; }
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        internal struct PropVariant
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr Pointer;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        sealed class IconSlot
        {
            IntPtr original, installed, pending;
            string installedPath, pendingPath;
            Dictionary<string, IntPtr> delayed;
            internal bool HasIcons { get { return installed != IntPtr.Zero || pending != IntPtr.Zero || delayed != null; } }

            internal void Update(IntPtr hwnd, int size, string path)
            {
                IntPtr current;
                if (!Message(hwnd, GetIcon, size, IntPtr.Zero, out current)) return;
                Observe(current);
                if (Paths.Equals(installedPath, path)) return;

                IntPtr next = original;
                if (path != null) {
                    if (delayed == null || !delayed.TryGetValue(path, out next))
                        next = LoadImage(IntPtr.Zero, path, 1, GetSystemMetrics(size == 0 ? 49 : 11),
                            GetSystemMetrics(size == 0 ? 50 : 12), 0x10); // IMAGE_ICON, LR_LOADFROMFILE (private)
                    if (next == IntPtr.Zero) return;
                    pending = next;
                    pendingPath = path;
                    if (installed == IntPtr.Zero) original = current;
                }
                IntPtr previous;
                if (!Message(hwnd, SetIcon, size, next, out previous)) {
                    // A timeout can return while the target's window procedure still
                    // holds the message. Reuse this HICON for retries and keep it
                    // valid until the window is gone, even if another pack is applied.
                    if (path != null) {
                        if (delayed == null) delayed = new Dictionary<string, IntPtr>(Paths);
                        delayed[path] = next;
                    }
                    return;
                }
                if (path != null && previous != installed && previous != IntPtr.Zero) original = previous;
                // A window procedure can ignore WM_SETICON. Only free a handle
                // once the owner thread confirms which icon the window now uses.
                if (Message(hwnd, GetIcon, size, IntPtr.Zero, out current)) Observe(current);
            }

            void Observe(IntPtr current)
            {
                if (installed != IntPtr.Zero && current != installed) {
                    ReleaseConfirmed(installed);
                    installed = IntPtr.Zero;
                    installedPath = null;
                }
                if (pending != IntPtr.Zero) {
                    if (pending == current) {
                        installed = pending;
                        installedPath = pendingPath;
                    } else ReleaseConfirmed(pending);
                }
                pending = IntPtr.Zero;
                pendingPath = null;
                if (installed == IntPtr.Zero && current != IntPtr.Zero && delayed != null) {
                    foreach (var icon in delayed) {
                        if (icon.Value == current) { installed = current; installedPath = icon.Key; break; }
                    }
                }
            }

            void ReleaseConfirmed(IntPtr icon)
            {
                if (delayed == null || !delayed.ContainsValue(icon)) DestroyIcon(icon);
            }

            internal void Release()
            {
                if (installed != IntPtr.Zero) ReleaseConfirmed(installed);
                if (pending != IntPtr.Zero) ReleaseConfirmed(pending);
                if (delayed != null) foreach (IntPtr icon in delayed.Values) DestroyIcon(icon);
            }
        }

        static bool Message(IntPtr hwnd, uint message, int size, IntPtr value, out IntPtr result)
        {
            return SendMessageTimeout(hwnd, message, (IntPtr)size, value, AbortIfHung | Block | ErrorOnExit, 100, out result) != IntPtr.Zero;
        }

        delegate bool EnumProc(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int item, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr module, string path, uint type, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int informationClass, out int value, int size, out int returned);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
    }

    // A window of an app that is open.
    public sealed class OpenWindow
    {
        public IntPtr Handle;
        // The app ID it goes by on the taskbar, its own or its package's. Null: none.
        public string Id;
        // The full path of the program that shows it, and what that was started with, but for files and addresses to open.
        public string Program, Options;
        public bool OtherDesktop, Minimized;
        // Kept above all others, as a call or a video in a small window of its own is. Windows lists such windows first, however
        // long ago they were used.
        public bool OnTop;
    }

    // Finds the window of the app a Launcher tile opens, so that the tile can bring it forward instead of opening the app
    // again. Where it can't be told which window is the app's, there is none, and the app opens as ever: a wrong window would
    // be worse than one more.
    public static class RunningApp
    {
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        // The app's window among those that are open, which come in their order on the screen, the topmost first. id, target and
        // arguments are the tile's shortcut's: its app ID or null, its program and what it starts that with. others: the app IDs
        // of the shortcuts of other tiles that start the same program, null for one that has none.
        public static OpenWindow Match(string id, string target, string arguments, bool developerBuild, IEnumerable<OpenWindow> windows, IEnumerable<string> others = null)
        {
            OpenWindow[] open = windows.Where(window => !ShowsAnything(window.Program)).ToArray(), found;
            // An updater's options name the program it starts, which runs without them.
            string named = String.IsNullOrEmpty(target) ? null : ProgramIdentity.Named(target, ProgramIdentity.Options(arguments));
            if (named != null) { target = named; arguments = ""; }
            // What the shortcut starts its program with. One program can be several apps: Hiero is Nuke, started with an option. A
            // window says what its program was started with, but not which file it shows: null where the shortcut opens one.
            string[] words = WordsOf(arguments);
            string options = words.Any(IsToOpen) ? null : String.Join(" ", words);
            Func<OpenWindow, bool> alike = window => options != null && (window.Options ?? "") == options;
            // A developer build's arguments are BetterIcon's own, and no other app runs from its folder.
            if (developerBuild) found = open.Where(window => Names.Equals(target, window.Program)).ToArray();
            else if (!String.IsNullOrEmpty(id)) {
                // SeaMonkey's safe mode has the ID of SeaMonkey, and only what they were started with tells the two apart.
                if (others != null && others.Any(other => String.IsNullOrEmpty(other) || Names.Equals(other, id))) open = open.Where(alike).ToArray();
                // Brave and the web apps it installs are one program, and only their IDs tell them apart. So a window with another
                // ID is another app's, and one without any is taken only when no window has this one.
                found = open.Where(window => Names.Equals(window.Id, id)).ToArray();
                if (found.Length == 0) found = open.Where(window => String.IsNullOrEmpty(window.Id) && Runs(target, window.Program) && alike(window)).ToArray();
            }
            else {
                found = open.Where(window => Runs(target, window.Program) && !IsWebApp(window.Id) && alike(window)).ToArray();
                if (found.Where(window => !String.IsNullOrEmpty(window.Id)).Select(window => window.Id).Distinct(Names).Count() > 1) return null;
            }
            // A service or a login shortcut can start the same app silently. Prefer the exact launch above. Only
            // relax startup options for a single tile of the actual executable, never a host, a profile or a document.
            if (found.Length == 0 && !developerBuild && named == null && (options == "" || options == "--show") &&
                (others == null || !others.Any()) && IsProgram(target) && !ProgramIdentity.IsHost(target) && !IsWebApp(id)) {
                OpenWindow[] same = open.Where(window => Names.Equals(target, window.Program)).ToArray();
                if (same.Length != 0 && same.All(window => String.IsNullOrEmpty(window.Id) || (String.IsNullOrEmpty(id) && !IsWebApp(window.Id))) &&
                    same.Select(window => window.Id ?? "").Distinct(Names).Count() == 1)
                    found = same.Where(window => StartupOnly(window.Options)).ToArray();
            }
            return found.OrderBy(window => window.OnTop).ThenBy(window => window.OtherDesktop).ThenBy(window => window.Minimized).FirstOrDefault();
        }
        // Recognize how the program came up, not which app it is. Some service launchers also pass their
        // version and a private IPC channel. Neither alone is evidence of a background start.
        static readonly Regex StartupFlag = new Regex(
            @"\A(?:--?|/|:)(?:auto[-_]?start|background|tray|silent|(?:start[-_]?(?:in[-_]?)?)?minimized|start[-_]?(?:in[-_]?)?tray|relaunched|app_silent)(?:=1|=true)?\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex ServiceArgument = new Regex(
            @"\A(?:SERVICE_LAUNCHED_V[0-9]+|LOADER_V[0-9]+|[A-Z0-9]+_IPC_[A-F0-9]+)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static bool StartupOnly(string options)
        {
            if (String.IsNullOrEmpty(options)) return false;
            bool startup = false;
            foreach (string word in WordsOf(options)) {
                string value = word.Trim('"');
                if (StartupFlag.IsMatch(value)) startup = true;
                else if (!ServiceArgument.IsMatch(value)) return false;
            }
            return startup;
        }
        // A window of File Explorer is a folder, one of a terminal whatever runs there, and one of Windows Installer some
        // program's. Which one it is can't be told, so no tile goes to them, not even their own.
        static readonly HashSet<string> Anything = new HashSet<string>(new[] { "explorer", "cmd", "powershell", "pwsh", "wt", "WindowsTerminal", "OpenConsole", "conhost", "mmc", "msiexec" }, Names);
        static bool ShowsAnything(string program) { return !String.IsNullOrEmpty(program) && Anything.Contains(Path.GetFileNameWithoutExtension(program)); }
        // An app that Brave, Chrome or another browser of their family installed from the web.
        static bool IsWebApp(string id) { return id != null && id.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase) >= 0; }
        static readonly Regex VersionFolder = new Regex(@"\Aapp-[0-9][0-9A-Za-z.\-]*\z", RegexOptions.CultureInvariant);
        // A program that only runs others says nothing about what they are.
        static bool IsProgram(string target)
        {
            return !String.IsNullOrEmpty(target) && Names.Equals(Path.GetExtension(target), ".exe") && !LauncherForm.HostPrograms.Contains(Path.GetFileNameWithoutExtension(target));
        }
        // Whether a window's program is the one a shortcut starts: the same file; the same name in a folder of its version beside
        // it, where Discord's updater keeps it; or the one that Blender's launcher starts. The folder alone says nothing.
        static bool Runs(string target, string program)
        {
            if (!IsProgram(target) || String.IsNullOrEmpty(program)) return false;
            string name = Path.GetFileNameWithoutExtension(target), running = Path.GetFileNameWithoutExtension(program);
            if (Names.Equals(target, program)) return true;
            string folder = Path.GetDirectoryName(target), beside = Path.GetDirectoryName(program);
            if (Names.Equals(name, running)) return VersionFolder.IsMatch(Path.GetFileName(beside)) && Names.Equals(Path.GetDirectoryName(beside), folder);
            return Names.Equals(name, running + "-launcher") && Names.Equals(folder, beside);
        }

        // The app ID a shortcut gives its app on the taskbar, or null.
        public static string AppIdOf(string shortcut)
        {
            if (String.IsNullOrEmpty(shortcut)) return null;
            Guid iid = typeof(RunningTaskbarIcons.IPropertyStore).GUID;
            RunningTaskbarIcons.IPropertyStore store;
            if (SHGetPropertyStoreFromParsingName(shortcut, IntPtr.Zero, 0, ref iid, out store) < 0 || store == null) return null;
            return AppIdOf(store);
        }
        static string AppIdOf(RunningTaskbarIcons.IPropertyStore store)
        {
            string id;
            try { return RunningTaskbarIcons.ReadString(store, 5, out id) && !String.IsNullOrEmpty(id) ? id : null; }
            finally { Marshal.ReleaseComObject(store); }
        }
        static string AppIdOf(IntPtr window)
        {
            Guid iid = typeof(RunningTaskbarIcons.IPropertyStore).GUID;
            RunningTaskbarIcons.IPropertyStore store;
            return SHGetPropertyStoreForWindow(window, ref iid, out store) < 0 || store == null ? null : AppIdOf(store);
        }

        // Whether there is anything to see of a window. A program that stays in the notification area often keeps one that has no
        // title, is tiny or transparent, lets clicks through or lies beyond every screen: its app is not open.
        static bool IsSeen(IntPtr window, int style, Bounds area)
        {
            uint key, flags; byte alpha;
            if (GetWindowTextLength(window) == 0) return false;
            if (IsIconic(window)) return true;
            // WS_EX_TRANSPARENT, and WS_EX_LAYERED with LWA_ALPHA.
            if ((style & 0x20) != 0 || ((style & 0x80000) != 0 && GetLayeredWindowAttributes(window, out key, out alpha, out flags) && (flags & 2) != 0 && alpha == 0)) return false;
            return area.Right - area.Left >= 100 && area.Bottom - area.Top >= 50 && MonitorFromWindow(window, 0) != IntPtr.Zero;
        }
        sealed class Owner { public string Program, Package, Options; }
        // The windows a person can switch to, the topmost first. Not BetterIcon's own, and not those of a program that runs as an
        // administrator: this one may not bring them forward.
        public static IList<OpenWindow> Windows()
        {
            List<OpenWindow> found = new List<OpenWindow>();
            Dictionary<uint, Owner> owners = new Dictionary<uint, Owner>();
            IVirtualDesktopManager desktops = null;
            uint own; SecurityIdentifier user;
            using (Process current = Process.GetCurrentProcess()) own = (uint)current.Id;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) user = identity.User;
            EnumWindows(delegate(IntPtr window, IntPtr unused) {
                // GW_OWNER, WS_EX_TOOLWINDOW, and WS_EX_NOACTIVATE without WS_EX_APPWINDOW: an overlay that never comes to the front.
                int style = GetWindowLong(window, -20);
                if (!IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero || (style & 0x80) != 0 || (style & 0x08040000) == 0x08000000) return true;
                OpenWindow one = new OpenWindow { Handle = window, Minimized = IsIconic(window), OnTop = (style & 0x8) != 0 }; // WS_EX_TOPMOST
                Bounds area;
                if (!GetWindowRect(window, out area) || !IsSeen(window, style, area)) return true;
                uint process; Owner owner;
                GetWindowThreadProcessId(window, out process);
                if (process == 0 || process == own) return true;
                int cloaked;
                if (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0) {
                    // So Windows keeps the windows of the other virtual desktops out of sight, and those of Store apps it suspended.
                    bool here;
                    if (cloaked != 2) return true; // DWM_CLOAKED_SHELL
                    try {
                        if (desktops == null) desktops = (IVirtualDesktopManager)new VirtualDesktopManager();
                        if (desktops.IsWindowOnCurrentVirtualDesktop(window, out here) < 0 || here) return true;
                    }
                    catch (COMException) { return true; }
                    catch (InvalidCastException) { return true; }
                    one.OtherDesktop = true;
                }
                if (!owners.TryGetValue(process, out owner)) owners[process] = owner = OwnerOf(process, user);
                if (owner == null) return true;
                one.Program = owner.Program; one.Options = owner.Options; one.Id = AppIdOf(window) ?? owner.Package;
                found.Add(one);
                return true;
            }, IntPtr.Zero);
            if (desktops != null) Marshal.ReleaseComObject(desktops);
            return found;
        }
        static Owner OwnerOf(uint id, SecurityIdentifier user)
        {
            IntPtr process = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (process == IntPtr.Zero) return null;
            try {
                string program = RunningTaskbarIcons.ProgramOf(process);
                if (program == null || !RunningTaskbarIcons.IsSameUser(process, user)) return null;
                var package = new StringBuilder(256); uint length = (uint)package.Capacity;
                return new Owner { Program = program, Package = GetApplicationUserModelId(process, ref length, package) == 0 ? package.ToString() : null, Options = OptionsOf(CommandLineOf(process)) };
            }
            finally { CloseHandle(process); }
        }
        // The line a program was started with, or null where Windows doesn't tell.
        static string CommandLineOf(IntPtr process)
        {
            // ProcessCommandLineInformation: how long the text is and where it stands, which is right behind.
            int size;
            NtQueryInformationProcess(process, 60, IntPtr.Zero, 0, out size);
            if (size <= 0) return null;
            IntPtr answer = Marshal.AllocHGlobal(size);
            try {
                if (NtQueryInformationProcess(process, 60, answer, size, out size) < 0) return null;
                IntPtr text = Marshal.ReadIntPtr(answer, IntPtr.Size);
                return text == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text, (ushort)Marshal.ReadInt16(answer) / 2);
            }
            finally { Marshal.FreeHGlobal(answer); }
        }
        // What stands in such a line behind the program, but for files and addresses to open. A line that isn't known counts as
        // one with options.
        public static string OptionsOf(string line)
        {
            if (line == null) return "?";
            line = line.TrimStart();
            int end = line.StartsWith("\"", StringComparison.Ordinal) ? line.IndexOf('"', 1) + 1 : line.IndexOf(' ');
            if (end <= 0) return "";
            return String.Join(" ", WordsOf(line.Substring(end)).Where(word => !IsToOpen(word)));
        }
        static string[] WordsOf(string options) { return Regex.Matches(ProgramIdentity.Options(options), "\"[^\"]*\"|[^\\s\"]+").Cast<Match>().Select(one => one.Value).ToArray(); }
        static bool IsToOpen(string word) { return ToOpen.IsMatch(word.Trim('"')); }
        static readonly Regex ToOpen = new Regex(@"\A(?:[A-Za-z]:[\\/]|\\\\|[A-Za-z][A-Za-z0-9+.\-]+://)", RegexOptions.CultureInvariant);
        // Windows allows it to the program that has the click. False: the window did not come forward.
        public static bool BringForward(IntPtr window)
        {
            IntPtr front = Front(window);
            if (IsIconic(window)) ShowWindowAsync(window, 9); // SW_RESTORE
            return SetForegroundWindow(front);
        }
        // The one that gets the keys with an app's window. A message box over the app has them, and that of a minimized app is hidden
        // with it and comes back with it. Any other popup that is hidden, as a menu or a list is once it was left, would have them with
        // nobody seeing it.
        public static IntPtr Front(IntPtr window)
        {
            IntPtr popup = GetLastActivePopup(window);
            return IsIconic(window) || IsWindowVisible(popup) ? popup : window;
        }

        [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
        [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")] class VirtualDesktopManager { }
        [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVirtualDesktopManager
        {
            [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr window, [MarshalAs(UnmanagedType.Bool)] out bool here);
            [PreserveSig] int GetWindowDesktopId(IntPtr window, out Guid desktop);
            [PreserveSig] int MoveWindowToDesktop(IntPtr window, ref Guid desktop);
        }
        delegate bool EnumProc(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds area);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder id);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int kind, IntPtr answer, int size, out int needed);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint otherwise);
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out RunningTaskbarIcons.IPropertyStore store);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out RunningTaskbarIcons.IPropertyStore store);
    }

    // A Launcher tile does what a taskbar button does: it switches to its app while the app is open. One switch in Settings turns
    // that off for all of them.
    public sealed partial class LauncherForm
    {
        public static class SwitchTexts
        {
            public const string Setting = "Switch to apps that are already open", SettingHint = "Shift+click opens another window.";
            public const string SettingTip = "Clicking an app that is open brings its window to the front, where BetterIcon can tell which one it is. Shift+click opens another window.";
            public const string On = "The Launcher switches to apps that are already open.", Off = "The Launcher opens an app each time, also while it is open.";
            // On a tile, in the place of "Click to open."
            public const string TileTip = "Click to open it, or to switch to it when it's open. Shift+click opens another window.";
        }
        // The windows that are open, and the way to bring one forward.
        Func<IList<OpenWindow>> openWindows;
        Func<IntPtr, bool> bringForward = RunningApp.BringForward;
        // How long the app's window is looked for before the app is opened as ever. Explorer, which knows the other desktops, can
        // take its time.
        const int SwitchWait = 400;
        bool lookingForWindow;
        // Where an app's ID can stand: in the shortcut the tile opens, or in another one the tile stands for.
        string[] ShortcutsOf(AppEntry entry)
        {
            if (entry.DeveloperBuild) return new string[0];
            return new[] { entry }.Concat(TileOf(entry).Shortcuts).Select(app => app.Shortcut).Where(path => !String.IsNullOrEmpty(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        void ToggleSwitchToOpen()
        {
            preferences.SwitchToOpen = !preferences.SwitchToOpen;
            // What the tiles say of a click.
            MarkHiddenTiles();
            SaveLauncherChoice(preferences.SwitchToOpen ? SwitchTexts.On : SwitchTexts.Off);
        }
        // Opens an app, or brings its window forward while it has one. again: in any case another window.
        async void OpenApp(AppEntry entry, bool again)
        {
            if (Changing || lookingForWindow) return;
            if (again || !preferences.SwitchToOpen) { Launch(entry); return; }
            lookingForWindow = true;
            try {
                OpenWindow window = await FindWindow(entry);
                if (IsDisposed || Changing) return;
                if (window != null && bringForward(window.Handle)) { TraceFixture("Switched to " + entry.Name); return; }
            }
            // The app can still be opened.
            catch (Exception error) { Trace.WriteLine("BetterIcon open windows: " + error.Message); }
            finally { lookingForWindow = false; }
            Launch(entry);
        }
        // The first question for a shortcut's app ID loads much of Windows' shell, which can take as long as a click waits for the
        // app's window. It is asked once the apps are known, away from the window.
        Task shellReady;
        void ReadyShell()
        {
            string shortcut = shellReady != null || !preferences.SwitchToOpen ? null : catalog.Apps.Select(app => app.Shortcut).FirstOrDefault(path => !String.IsNullOrEmpty(path));
            if (shortcut != null) shellReady = Task.Run(() => { RunningApp.AppIdOf(shortcut); });
        }
        async Task<OpenWindow> FindWindow(AppEntry entry)
        {
            Func<IList<OpenWindow>> list = openWindows;
            string target = entry.Target, arguments = entry.Arguments; bool build = entry.DeveloperBuild; string[] shortcuts = ShortcutsOf(entry);
            // A developer build is an app of its own, although it can go by the ID of the app it is a build of.
            string[] builds = build ? new string[0] : developerBuilds.Select(other => other.Target).ToArray();
            // The other tiles that start the same program, where only the options of the shortcuts may tell them apart.
            string[] others = build ? new string[0] : appTiles.Where(tile => !tile.Entry.DeveloperBuild && !tile.Source.Opens(entry)).SelectMany(tile => tile.Source.Shortcuts)
                .Where(app => String.Equals(app.Target, target, StringComparison.OrdinalIgnoreCase)).Select(app => app.Shortcut).ToArray();
            // Windows says of an open program where it really is, which is another path than the shortcut's when a folder on the
            // way is a link, as Scoop makes one for each app.
            Func<string, string> real = path => DeveloperBuilds.FinalPath(path) ?? path;
            Task<OpenWindow> found = Task.Run(() => {
                // A Store app goes by its own ID there, which its shortcut names only as what it starts.
                string id = shortcuts.Select(RunningApp.AppIdOf).FirstOrDefault(one => one != null) ?? StoreApp.Of(target, arguments), program = ProgramPath(target) ?? target;
                HashSet<string> apart = new HashSet<string>(builds.Concat(builds.Select(real)), StringComparer.OrdinalIgnoreCase);
                OpenWindow[] open = list().Where(window => !apart.Contains(window.Program ?? "")).ToArray(); string[] ids = others.Select(RunningApp.AppIdOf).ToArray();
                return RunningApp.Match(id, program, arguments, build, open, ids) ?? RunningApp.Match(id, real(program), arguments, build, open, ids);
            });
            return await Task.WhenAny(found, Task.Delay(SwitchWait)) == found ? await found : null;
        }
    }
}
