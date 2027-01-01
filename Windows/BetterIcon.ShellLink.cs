// Windows Shell interop for BetterIcon-Craft Apps. Loaded locally by PowerShell.
// Change only the icon of an existing link; never reconstruct its launch data.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BetterIcon.Windows
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    internal class ShellLinkObject { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetHotkey(out short value);
        void SetHotkey(short value);
        void GetShowCmd(out int value);
        void SetShowCmd(int value);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [ComImport, Guid("45E2B4AE-B1C3-11D0-B92F-00A0C90312E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkDataList
    {
        void AddDataBlock(IntPtr block);
        [PreserveSig] int CopyDataBlock(uint signature, out IntPtr block);
        void RemoveDataBlock(uint signature);
        void GetFlags(out uint flags);
        void SetFlags(uint flags);
    }

    public sealed class LinkInfo
    {
        public string Target;
        public string Arguments;
        public string WorkingDirectory;
        public string Description;
        public string IconPath;
        public int IconIndex;
        public string InstallerIdentity;
        public string LaunchTarget;
        public string LaunchFingerprint;
        // The link carries a Windows Installer (Darwin) descriptor, whether or not its product is still installed.
        public bool Advertised;
        // MsiGetComponentPathW's install state for an advertised link that resolves; 3 means installed locally.
        public int ComponentState = -100;
        // The ID of the Store app that the shortcut names in place of a file, or null.
        public string StoreApp;
        // What another icon leaves as it is, and what is another once the shortcut is written anew: the program's file and its folders as Windows
        // wrote them down in it, with their times and the file's size of that moment, or the product for one of Windows Installer's while
        // that is installed. LaunchFingerprint can't tell the two apart: Windows adds records of its folders to some shortcuts as they get another icon.
        public string Stamp = "";
    }

    public static class ShellLink
    {
        private static void CheckShellPath(string path)
        {
            // Shell link APIs can still hit MAX_PATH limits, independently of .NET's
            // long-path support. Refuse before saving instead of trusting truncation.
            if (path.Length >= 260) throw new System.IO.PathTooLongException(
                "Windows Shell shortcut/icon paths must be shorter than 260 characters. Use a shorter shortcut or state directory.");
        }

        [StructLayout(LayoutKind.Sequential)] private struct AttributeTag { public uint Attributes; public uint Tag; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out AttributeTag info, uint size);
        [DllImport("shell32.dll")] private static extern uint ILGetSize(IntPtr idList);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint MsiGetShortcutTargetW(string path, StringBuilder product, StringBuilder feature, StringBuilder component);
        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int MsiGetComponentPathW(string product, string component, StringBuilder path, ref uint length);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(uint eventId, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string path, [MarshalAs(UnmanagedType.LPWStr)] string name);

        public static bool IsRedirectedPath(string path)
        {
            // Cloud placeholders (Dropbox/OneDrive) are reparse points too, but do
            // not redirect names. Only name-surrogate tags indicate linked paths.
            using (SafeFileHandle handle = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                AttributeTag info;
                if (!GetFileInformationByHandleEx(handle, 9, out info, 8))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                return (info.Tag & 0x20000000) != 0;
            }
        }

        // What a Windows Installer shortcut names in place of its program. Windows Installer answers only on a thread with a COM apartment
        // of its own (STA). Elsewhere, as on the threads of Task.Run, it fails, and the picture such a shortcut shows would pass for its target.
        static bool InstallerTarget(string path, StringBuilder product, StringBuilder feature, StringBuilder component)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return MsiGetShortcutTargetW(path, product, feature, component) == 0;
            bool found = false;
            Thread own = new Thread(() => found = MsiGetShortcutTargetW(path, product, feature, component) == 0) { IsBackground = true };
            own.SetApartmentState(ApartmentState.STA); own.Start(); own.Join();
            return found;
        }

        public static LinkInfo Read(string path)
        {
            CheckShellPath(path);
            object instance = new ShellLinkObject();
            try
            {
                ((IPersistFile)instance).Load(path, 0);
                IShellLinkW link = (IShellLinkW)instance;
                StringBuilder value = new StringBuilder(32768);
                LinkInfo info = new LinkInfo();
                IShellLinkDataList data = (IShellLinkDataList)instance;
                uint flags; data.GetFlags(out flags);
                // SLDF_HAS_DARWINID: a Windows Installer descriptor, kept even when its product is gone.
                info.Advertised = (flags & 0x1000u) != 0;
                StringBuilder product = new StringBuilder(39), feature = new StringBuilder(256), component = new StringBuilder(39);
                bool advertised = info.Advertised && InstallerTarget(path, product, feature, component);
                info.InstallerIdentity = advertised ? product + "|" + feature + "|" + component : "";
                link.GetPath(value, value.Capacity, IntPtr.Zero, 4);
                info.Target = value.ToString();
                info.LaunchTarget = info.Target;
                if (advertised)
                {
                    StringBuilder executable = new StringBuilder(32768);
                    uint capacity = (uint)executable.Capacity;
                    int state = MsiGetComponentPathW(product.ToString(), component.ToString(), executable, ref capacity);
                    info.LaunchTarget = state.ToString() + ":" + executable;
                    info.ComponentState = state;
                }
                value.Clear(); link.GetArguments(value, value.Capacity); info.Arguments = value.ToString();
                value.Clear(); link.GetWorkingDirectory(value, value.Capacity); info.WorkingDirectory = value.ToString();
                value.Clear(); link.GetDescription(value, value.Capacity); info.Description = value.ToString();
                value.Clear(); link.GetIconLocation(value, value.Capacity, out info.IconIndex); info.IconPath = value.ToString();
                short hotkey; int show;
                link.GetHotkey(out hotkey); link.GetShowCmd(out show);
                List<string> identity = new List<string> { info.LaunchTarget, info.Arguments, info.WorkingDirectory, info.Description, hotkey.ToString(), show.ToString() };
                IntPtr idList;
                link.GetIDList(out idList);
                if (idList != IntPtr.Zero)
                {
                    try
                    {
                        byte[] bytes = new byte[checked((int)ILGetSize(idList))];
                        Marshal.Copy(idList, bytes, 0, bytes.Length);
                        // For an advertised MSI link, the shell path/PIDL is its
                        // icon resource; the Darwin descriptor identifies launch.
                        info.Stamp = advertised ? product.ToString() : Convert.ToBase64String(bytes);
                        identity.Add(advertised ? "" : info.Stamp);
                        if (!advertised && info.Target.Length == 0) info.StoreApp = StoreApp.In(idList);
                    }
                    finally { Marshal.FreeCoTaskMem(idList); }
                }
                else { identity.Add(""); }

                // Preserve installer/Darwin data, application IDs/property stores,
                // environment targets and other launch-related extra data blocks.
                // IPersistFile also drops a relative-path hint when a copied
                // shortcut is on a different drive. Target/PIDL (or MSI launch
                // identity) are checked independently, so this is not a launch change.
                uint normalizedFlags = 0x40u | 0x4000u | 0x8u;
                identity.Add((flags & ~normalizedFlags).ToString());
                uint[] signatures = { 0xA0000001, 0xA0000002, 0xA0000003, 0xA0000004,
                    0xA0000005, 0xA0000006, 0xA0000008, 0xA0000009, 0xA000000B, 0xA000000C };
                foreach (uint signature in signatures)
                {
                    IntPtr block;
                    if (data.CopyDataBlock(signature, out block) >= 0 && block != IntPtr.Zero)
                    {
                        try
                        {
                            int length = Marshal.ReadInt32(block);
                            if (length < 8 || length > 1048576) throw new InvalidOperationException("Invalid shortcut data block.");
                            byte[] bytes = new byte[length];
                            Marshal.Copy(block, bytes, 0, length);
                            identity.Add(signature.ToString() + ":" + Convert.ToBase64String(bytes));
                        }
                        finally { LocalFree(block); }
                    }
                }
                identity.Add(info.InstallerIdentity);
                // Length-prefix fields so embedded separators cannot hide a difference.
                StringBuilder fingerprint = new StringBuilder();
                foreach (string field in identity) fingerprint.Append(field.Length).Append(':').Append(field);
                info.LaunchFingerprint = fingerprint.ToString();
                return info;
            }
            finally { Marshal.FinalReleaseComObject(instance); }
        }

        // A new shortcut that starts a program, with no arguments, in the program's own folder, or a Store app. Its icon is the
        // program's. The tray makes one only for a program the user added that no shortcut starts yet, and for each Store app.
        public static void Create(string path, string program, string description)
        {
            CheckShellPath(path);
            CheckShellPath(program);
            object instance = new ShellLinkObject();
            try
            {
                IShellLinkW link = (IShellLinkW)instance;
                if (StoreApp.Of(program) != null)
                {
                    IntPtr idList = StoreApp.IdList(program);
                    try { link.SetIDList(idList); }
                    finally { Marshal.FreeCoTaskMem(idList); }
                }
                else
                {
                    link.SetPath(program);
                    link.SetWorkingDirectory(Path.GetDirectoryName(program) ?? "");
                }
                if (!String.IsNullOrEmpty(description)) link.SetDescription(description);
                ((IPersistFile)instance).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(instance); }
        }

        public static void SetIcon(string path, string icon)
        {
            CheckShellPath(path);
            CheckShellPath(icon);
            object instance = new ShellLinkObject();
            try
            {
                IPersistFile file = (IPersistFile)instance;
                file.Load(path, 0);
                ((IShellLinkW)instance).SetIconLocation(icon, 0);
                file.Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(instance); }
        }

        public const uint Renamed = 1, Updated = 0x2000; // SHCNE_RENAMEITEM, SHCNE_UPDATEITEM
        // What Explorer is told of a shortcut that has another icon. The taskbar goes on showing the icon a pin had, unless the pin gets a
        // name, be it the one it has. An empty icon it draws again only for an update.
        public static uint[] News(string path) { return TaskbarPins.Is(path) ? new[] { Renamed, Updated } : new[] { Updated }; }
        // Never kill Explorer.
        public static void Notify(string path) { foreach (uint what in News(path)) Tell(what, path, what == Renamed ? path : null); }
        // SHCNF_PATHW, without waiting for Explorer.
        internal static void Tell(uint what, string path, string name) { SHChangeNotify(what, 0x2005, path, name); }
    }

    // The pins on the taskbar. Each has a shortcut in a folder, and Explorer a list of these files.
    public static class TaskbarPins
    {
        public static bool Is(string path) { return Path.GetDirectoryName(path).EndsWith(@"\User Pinned\TaskBar", StringComparison.OrdinalIgnoreCase); }

        // Up to 1.42.1 a change moved the old shortcut aside, as PhotoCraft.lnk~RF1a2b3c.TMP, and deleted it (File.Replace). Explorer's list
        // went along with the name, so the pin was left with an empty icon and nothing to open. The names of that kind in the list whose
        // shortcut is still in the folder. The list is Explorer's own business, but for the names that stand in it as text.
        public static string[] Lost(byte[] list, string folder)
        {
            var lost = new List<string>();
            if (list == null || list.Length < 2 || !Directory.Exists(folder)) return lost.ToArray();
            string even = Encoding.Unicode.GetString(list), odd = Encoding.Unicode.GetString(list, 1, list.Length - 1);
            foreach (string shortcut in Directory.GetFiles(folder, "*.lnk"))
                foreach (string text in new[] { even, odd })
                    foreach (Match name in Regex.Matches(text, Regex.Escape(Path.GetFileName(shortcut)) + @"(~RF[0-9a-f]+\.TMP)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        if (!lost.Contains(shortcut + name.Groups[1].Value)) lost.Add(shortcut + name.Groups[1].Value);
            return lost.ToArray();
        }
        // Explorer takes the pins back once it hears that their shortcuts have their own names again. After a new sign-in it has let go of
        // them, and they have to be pinned again.
        public static void Return()
        {
            try
            {
                byte[] list;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband")) list = key == null ? null : key.GetValue("Favorites") as byte[];
                foreach (string lost in Lost(list, ShortcutPlaces.Taskbar))
                {
                    string shortcut = lost.Substring(0, lost.LastIndexOf('~'));
                    ShellLink.Tell(ShellLink.Renamed, lost, shortcut); ShellLink.Notify(shortcut);
                }
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine("BetterIcon taskbar pins: " + error.Message); }
        }
    }

    // A shortcut as it will be: the same with another icon. It is made as a copy beside the shortcut, since what it says can depend on
    // the folder, read back, and kept here until the records name it. A few are made at a time, and no copy stays meanwhile.
    public sealed class NextShortcut
    {
        public string Shortcut, Icon, Digest;
        // Same: a shortcut with a record shows the icon already, so there is nothing to make. Failure: why none could be made.
        public bool Same;
        public Exception Failure;
        byte[] bytes;

        // Out of the Shell's sight, also in the folder of the taskbar pins.
        static string Beside(string shortcut) { return Path.Combine(Path.GetDirectoryName(shortcut), ".bettericon-" + Guid.NewGuid().ToString("N") + ".tmp"); }
        // Explorer, an indexer or a virus scanner can have a file open at this moment, above all one that has just appeared. After half a
        // second it counts as held.
        static void Again(Action step)
        {
            for (int tries = 0; ; tries++)
            {
                try { step(); return; }
                catch (IOException) { if (tries == 10) throw; }
                Thread.Sleep(50);
            }
        }
        // What stays in spite of that goes with a later change (RemoveLeft).
        static void Delete(string path) { try { Again(() => File.Delete(path)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        // On the first save of some installer shortcuts the Shell adds references to a known folder (often Program Files).
        // They can affect resolution, so don't exclude them from LaunchFingerprint. Undo only additions on the scratch
        // copy, then ask the Shell to verify the whole link again. A changed or missing original block still fails.
        static bool UndoAddedFolders(string original, string copy)
        {
            byte[] saved = File.ReadAllBytes(copy);
            Dictionary<uint, int> before = FolderBlocks(File.ReadAllBytes(original)), after = FolderBlocks(saved);
            if (before == null || after == null) return false;
            int length = saved.Length;
            // Remove the later one first so the other offset stays valid.
            var added = new List<int>();
            foreach (var block in after) if (!before.ContainsKey(block.Key)) added.Add(block.Value);
            if (added.Count == 0) return false;
            added.Sort();
            for (int i = added.Count - 1; i >= 0; i--)
            {
                int at = added[i];
                int size = BitConverter.ToInt32(saved, at);
                length -= size;
                Buffer.BlockCopy(saved, at + size, saved, at, length - at);
            }
            Again(() => { using (var file = new FileStream(copy, FileMode.Truncate, FileAccess.Write)) file.Write(saved, 0, length); });
            return true;
        }

        // MS-SHLLINK sections 2.1–2.5. Walk the optional sections by their lengths, never by looking for a signature
        // inside a path or another block. A malformed or ambiguous layout is not eligible for repair.
        static Dictionary<uint, int> FolderBlocks(byte[] link)
        {
            if (link.Length < 76 || BitConverter.ToUInt32(link, 0) != 76) return null;
            uint flags = BitConverter.ToUInt32(link, 20);
            int at = 76;
            if ((flags & 1) != 0) { // LinkTargetIDList
                if (link.Length - at < 2) return null;
                at += 2 + BitConverter.ToUInt16(link, at);
            }
            if ((flags & 2) != 0) { // LinkInfo includes its own size
                if (link.Length - at < 4) return null;
                int size = BitConverter.ToInt32(link, at);
                if (size < 28 || size > link.Length - at) return null;
                at += size;
            }
            int width = (flags & 128) != 0 ? 2 : 1;
            for (uint bit = 4; bit <= 64; bit <<= 1) { // five counted strings
                if ((flags & bit) == 0) continue;
                if (link.Length - at < 2) return null;
                int size = 2 + width * BitConverter.ToUInt16(link, at);
                if (size > link.Length - at) return null;
                at += size;
            }
            var folders = new Dictionary<uint, int>();
            while (link.Length - at >= 4)
            {
                int size = BitConverter.ToInt32(link, at);
                if (size == 0 && link.Length - at == 4) return folders;
                if (size < 8 || size > link.Length - at) return null;
                uint type = BitConverter.ToUInt32(link, at + 4);
                if (type == 0xA0000005 || type == 0xA000000B) {
                    if (size != (type == 0xA0000005 ? 16 : 28) || folders.ContainsKey(type)) return null;
                    folders.Add(type, at);
                }
                at += size;
            }
            return null;
        }

        void Make(bool recorded)
        {
            string copy = Beside(Shortcut);
            try
            {
                LinkInfo before = ShellLink.Read(Shortcut);
                if (recorded && Icon.Equals(before.IconPath, StringComparison.OrdinalIgnoreCase) && before.IconIndex == 0) { Same = true; return; }
                if ((File.GetAttributes(Shortcut) & FileAttributes.ReadOnly) != 0) throw new UnauthorizedAccessException("The shortcut is read-only.");
                File.Copy(Shortcut, copy, false);
                Again(() => ShellLink.SetIcon(copy, Icon));
                LinkInfo after = ShellLink.Read(copy);
                if (before.LaunchFingerprint != after.LaunchFingerprint && UndoAddedFolders(Shortcut, copy)) after = ShellLink.Read(copy);
                if (before.LaunchFingerprint != after.LaunchFingerprint) throw new IOException("Windows changed launch metadata while saving. Original shortcut left untouched.");
                if (!Icon.Equals(after.IconPath, StringComparison.OrdinalIgnoreCase) || after.IconIndex != 0) throw new IOException("Windows did not preserve the requested icon.");
                bytes = File.ReadAllBytes(copy); Digest = FileFacts.Digest(bytes);
            }
            catch (Exception error) { Failure = error; }
            finally { Delete(copy); }
        }
        // recorded: whether BetterIcon has a record of the shortcut. Shell links want threads with an apartment of their own.
        public static NextShortcut[] Make(string[] shortcuts, string[] icons, bool[] recorded)
        {
            NextShortcut[] all = new NextShortcut[shortcuts.Length];
            int next = -1;
            Thread[] threads = new Thread[Math.Min(4, all.Length)];
            for (int i = 0; i < threads.Length; i++)
            {
                threads[i] = new Thread(delegate() { int at; while ((at = Interlocked.Increment(ref next)) < all.Length) { all[at] = new NextShortcut { Shortcut = shortcuts[at], Icon = icons[at] }; all[at].Make(recorded[at]); } });
                threads[i].SetApartmentState(ApartmentState.STA); threads[i].Start();
            }
            foreach (Thread thread in threads) thread.Join();
            return all;
        }
        // The shortcut becomes this one, if it still is the one this was made from (current: its digest).
        public void Place(string current) { Write(Shortcut, bytes, Digest, current, DateTime.UtcNow); }
        // The shortcut becomes the original again: the copy that was kept of it (original: its digest), which has the original's time as well.
        // That tells the shortcuts of an installer from others.
        public static void Restore(string shortcut, string kept, string original, string current) { Write(shortcut, File.ReadAllBytes(kept), original, current, File.GetLastWriteTimeUtc(kept)); }
        [DllImport("kernel32.dll")] static extern bool SetFileTime(SafeFileHandle file, IntPtr created, IntPtr read, ref long written);
        // Into the file that is there, as Windows' own window for a shortcut does it. Explorer goes along with a file that is moved aside for
        // another one: a pin on the taskbar was lost with it (TaskbarPins), and a shortcut on the desktop its place.
        static void Write(string shortcut, byte[] next, string digest, string current, DateTime written)
        {
            long time = written.ToFileTimeUtc();
            if (FileFacts.Digest(next) != digest) throw new IOException("The new shortcut failed integrity verification. Left untouched.");
            Again(() => {
                using (FileStream file = Open(shortcut))
                {
                    byte[] now = All(file);
                    if (FileFacts.Digest(now) != current) throw new InvalidDataException("Shortcut changed before replacement. Left untouched.");
                    file.Position = 0; file.Write(next, 0, next.Length);
                    if (next.Length < now.Length) file.SetLength(next.Length);
                    SetFileTime(file.SafeFileHandle, IntPtr.Zero, IntPtr.Zero, ref time);
                }
            });
        }
        // Nobody else writes while it is open. Without a buffer the new contents go in at once, and they are on the disk before the file
        // gets shorter.
        static FileStream Open(string shortcut) { return new FileStream(shortcut, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1, FileOptions.WriteThrough); }
        static byte[] All(FileStream file)
        {
            byte[] all = new byte[file.Length];
            for (int at = 0, got; at < all.Length && (got = file.Read(all, at, all.Length - at)) > 0; at += got) { }
            return all;
        }
        // A worker was ended after the new contents went in and before the rest of longer old ones was cut off. A shortcut ends with four
        // zeros, and these contents are known by their digest.
        static void CutRest(string shortcut, string digest)
        {
            using (FileStream file = Open(shortcut))
            {
                byte[] all = All(file);
                if (FileFacts.Digest(all) == digest) return;
                for (int end = 80; end < all.Length; end++)
                {
                    if (BitConverter.ToInt32(all, end - 4) != 0) continue;
                    byte[] start = new byte[end]; Buffer.BlockCopy(all, 0, start, 0, end);
                    if (FileFacts.Digest(start) == digest) { file.SetLength(end); return; }
                }
            }
        }
        // What a worker left that was ended by force: copies, a shortcut that isn't cut off yet, and up to 1.42.1 one that File.Replace had
        // moved aside, which goes back where no new one is. A change looks for them beside its shortcuts, and as an administrator only in
        // the folders for everyone, whatever the records name.
        public static void RemoveLeft(string[] shortcuts, ShortcutPlaces places)
        {
            HashSet<string> folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string shortcut in shortcuts) if (places.Scope != "AllUsers" || FileFacts.Under(shortcut, places.Shared)) folders.Add(Path.GetDirectoryName(shortcut));
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder) || FileFacts.IsLinked(folder)) continue;
                foreach (string file in Directory.GetFiles(folder, ".bettericon-*.tmp"))
                    if (Regex.IsMatch(Path.GetFileName(file), @"\A\.bettericon-[0-9a-f]{32}\.tmp\z") && File.GetCreationTimeUtc(file) < DateTime.UtcNow.AddMinutes(-1)) Delete(file);
                foreach (string file in Directory.GetFiles(folder, "*.lnk~RF*.TMP"))
                {
                    string shortcut = file.Substring(0, file.LastIndexOf('~'));
                    if (Array.Exists(shortcuts, one => one.Equals(shortcut, StringComparison.OrdinalIgnoreCase))) { if (File.Exists(shortcut)) Delete(file); else File.Move(file, shortcut); }
                }
            }
            // The records name what a change was about to write, until it has written all.
            List<ShortcutRecord> records = ShortcutRecord.Read(places);
            if (records == null) return;
            foreach (ShortcutRecord record in records)
                if (!String.IsNullOrEmpty(record.PendingHash) && Array.Exists(shortcuts, one => one.Equals(record.Path, StringComparison.OrdinalIgnoreCase)) && File.Exists(record.Path) && folders.Contains(Path.GetDirectoryName(record.Path)) && !FileFacts.IsLinked(record.Path))
                    try { CutRest(record.Path, record.PendingHash); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // What the window and the module ask of hundreds of files and folders. PowerShell needs longer for one than the disk does.
    public static class FileFacts
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFileAttributesW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, [Out] long[] basic, uint size);
        // When a file was put where it is, or last changed there: the later one of two times. An installer gives a program the time it was built, but
        // not these. The first of all times where Windows doesn't say.
        public static DateTime PutThere(string path)
        {
            long[] basic = new long[5]; // FILE_BASIC_INFO: created, read, written, changed, attributes
            using (SafeFileHandle file = CreateFileW(path, 0x80, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) // FILE_READ_ATTRIBUTES, OPEN_EXISTING
                return !file.IsInvalid && GetFileInformationByHandleEx(file, 0, basic, 40) ? DateTime.FromFileTimeUtc(Math.Max(0, Math.Max(basic[0], basic[3]))) : DateTime.MinValue;
        }

        // A full path without a backslash at its end, but for that of a drive.
        public static string Full(string path)
        {
            string full = Path.GetFullPath(path);
            return full == Path.GetPathRoot(full) ? full : full.TrimEnd('\\');
        }
        // Whether a path is inside one of these folders. A path that isn't a full one is in none.
        public static bool Under(string path, string[] folders)
        {
            if (String.IsNullOrEmpty(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(path)) return false;
            string full;
            // A shortcut can name anything as its icon, "app.exe:icon" too.
            try { full = Full(path); } catch (NotSupportedException) { return false; } catch (ArgumentException) { return false; } catch (PathTooLongException) { return false; }
            return Array.Exists(folders, folder => !String.IsNullOrEmpty(folder) && full.StartsWith(Full(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
        // Follow no directory junctions or symbolic links during writes or discovery. A part of the path that isn't there is none.
        public static void CheckRegular(string path)
        {
            for (string part = Full(path); !String.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
            {
                int attributes = GetFileAttributesW(part);
                if (attributes == -1 && Marshal.GetLastWin32Error() == 5) throw new UnauthorizedAccessException("Access to the path '" + part + "' is denied.");
                if (attributes != -1 && (attributes & (int)FileAttributes.ReparsePoint) != 0 && ShellLink.IsRedirectedPath(part)) throw new IOException("Linked paths are not supported: " + part);
            }
        }
        // Whether another program has a file, or a part of it, to itself: ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
        public static bool Held(Exception error) { return error.HResult == unchecked((int)0x80070020) || error.HResult == unchecked((int)0x80070021); }
        // The same as an answer. A path that can't be looked at counts as linked.
        public static bool IsLinked(string path) { try { CheckRegular(path); return false; } catch (Exception) { return true; } }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string from, string to, int flags);
        // Puts a file in the place of another, or where none is, in one step: the old one or the new one is there at any moment.
        // File.Replace takes the old one away first, and leaves none where the program is ended then.
        public static void Put(string file, string place)
        {
            // MOVEFILE_REPLACE_EXISTING, MOVEFILE_WRITE_THROUGH. Another program can have one of them open for a moment.
            for (int tries = 0; tries < 10; tries++) { if (MoveFileExW(file, place, 9)) return; Thread.Sleep(10); }
            // One that has the old file open for longer can still let it be moved aside, as one that syncs a folder does. Otherwise this
            // says what is in the way.
            if (File.Exists(place)) File.Replace(file, place, null); else File.Move(file, place);
        }
        static string Hex(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
        public static string Digest(byte[] bytes) { using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
        public static string Digest(string path) { using (FileStream stream = File.OpenRead(path)) using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(stream)); }
        // What a shortcut's records and backups are named by, however its path is written.
        public static string PathId(string path) { return Digest(Encoding.UTF8.GetBytes(Full(path).ToLowerInvariant())); }
        // The files of a folder and its subfolders with these extensions: those of the first, then those of the next. appArtwork: not
        // those in folders for file types.
        public static FileInfo[] Find(string root, string[] extensions, bool appArtwork)
        {
            if (!Directory.Exists(root)) return new FileInfo[0];
            CheckRegular(root);
            List<FileInfo>[] found = Array.ConvertAll(extensions, extension => new List<FileInfo>());
            Stack<DirectoryInfo> pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(root));
            while (pending.Count > 0)
                foreach (FileSystemInfo item in pending.Pop().GetFileSystemInfos())
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0 && ShellLink.IsRedirectedPath(item.FullName)) continue;
                    DirectoryInfo folder = item as DirectoryInfo;
                    int at = folder != null ? -1 : Array.FindIndex(extensions, extension => extension.Equals(item.Extension, StringComparison.OrdinalIgnoreCase));
                    if (at >= 0) found[at].Add((FileInfo)item);
                    else if (folder != null && !(appArtwork && folder.Name.Equals("FileTypes", StringComparison.OrdinalIgnoreCase))) pending.Push(folder);
                }
            List<FileInfo> all = new List<FileInfo>();
            foreach (List<FileInfo> list in found) all.AddRange(list);
            return all.ToArray();
        }
    }

    // An app from the Microsoft Store, or another that comes as a package, as Claude does. Its program is in a folder with the version
    // in its name, so every update moves it, and a shortcut to that file is soon dead. What stays is the app's ID, which Windows
    // starts it by: the name of the package's family and that of the app in it, as in Claude_pzs8sxrjxfjjc!Claude. Where any other
    // app has the path of its program, such an app has "shell:AppsFolder\" and this ID, which Windows can open as well.
    public static class StoreApp
    {
        const string Folder = @"shell:AppsFolder\";
        // A family's name ends with 13 letters and digits that stand for the publisher. Windows has IDs of other forms for other programs.
        static readonly Regex Form = new Regex(@"\A[a-z0-9.\-]{1,64}_[a-z0-9]{13}![a-z0-9._\-]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr idList, uint wanted, out uint attributes);
        [DllImport("shell32.dll")] static extern int SHGetNameFromIDList(IntPtr idList, uint kind, out IntPtr name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref uint count, [Out] IntPtr[] names, ref uint length, IntPtr text);

        public static bool IsId(string text) { return text != null && Form.IsMatch(text); }
        public static string Target(string id) { return Folder + id; }
        // The ID in such a target, or null for anything else, as the path of a file.
        public static string Of(string target)
        {
            string text = (target ?? "").Trim().Trim('"');
            if (!text.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) return null;
            text = text.Substring(Folder.Length);
            return IsId(text) ? text : null;
        }
        // The same for a shortcut: a person can also have File Explorer open the app by its ID.
        public static string Of(string target, string arguments)
        {
            string file = (target ?? "").Trim().Trim('"');
            return Of(target) ?? (file.Substring(file.LastIndexOf('\\') + 1).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? Of(arguments) : null);
        }
        // Whether what a shortcut or a record names is there: such an app, installed for this account, or a file.
        public static bool IsThere(string target)
        {
            string id = Of(target);
            return id == null ? File.Exists(target) : Package(id) != null;
        }
        static string Family(string id) { return id.Substring(0, id.IndexOf('!')); }
        // The app's package as it is installed for this account, with its version in its name, or null.
        public static string Package(string id)
        {
            uint count = 0, length = 0;
            // ERROR_INSUFFICIENT_BUFFER, as long as an update doesn't bring a longer name in between.
            while (GetPackagesByPackageFamily(Family(id), ref count, null, ref length, IntPtr.Zero) == 122 && count > 0)
            {
                IntPtr[] names = new IntPtr[count];
                IntPtr text = Marshal.AllocHGlobal(checked((int)length * 2));
                try
                {
                    int answer = GetPackagesByPackageFamily(Family(id), ref count, names, ref length, text);
                    if (answer == 0) return count == 0 ? null : Marshal.PtrToStringUni(names[0]);
                    if (answer != 122) return null;
                }
                finally { Marshal.FreeHGlobal(text); }
                count = length = 0;
            }
            return null;
        }
        // The app a shortcut's ID list names, or null.
        internal static string In(IntPtr idList)
        {
            IntPtr name;
            if (SHGetNameFromIDList(idList, 0x80018001, out name) < 0) return null; // SIGDN_PARENTRELATIVEPARSING
            try { string id = Marshal.PtrToStringUni(name); return IsId(id) ? id : null; }
            finally { Marshal.FreeCoTaskMem(name); }
        }
        internal static IntPtr IdList(string target)
        {
            IntPtr idList; uint attributes;
            Marshal.ThrowExceptionForHR(SHParseDisplayName(target, IntPtr.Zero, out idList, 0, out attributes));
            return idList;
        }
    }

    // Which program a shortcut starts, as text to compare: the program's file, however the shortcut spells it. The options a
    // shortcut passes on don't count, since one that starts an app at sign-in often has some of its own. They do where they
    // say what runs: with a host such as Python, and with a browser's web apps. The tray and the module both ask, to tell
    // apart apps whose names have the same letters. Taskbar pins keep their own rule, by the exact arguments.
    public static class ProgramIdentity
    {
        // Programs that run what their options name.
        static readonly HashSet<string> Hosts = new HashSet<string>(new[] { "explorer", "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "conhost", "wt", "msiexec",
            "python", "pythonw", "py", "pyw", "java", "javaw", "node", "dotnet", "update", "chrome_proxy", "msedge_proxy", "mmc", "control" }, StringComparer.OrdinalIgnoreCase);
        // Brave writes where its shortcut is into the shortcut.
        static readonly Regex Source = new Regex(@"(^|\s)--source-shortcut-location=\S+", RegexOptions.CultureInvariant);
        // Discord and others start through an updater beside them, or name themselves as it does.
        static readonly Regex Started = new Regex(@"(?:^|\s)--processStart(?:AndWait)?[\s=]+(?:""([^""\\/]+\.exe)""|([^""\s\\/]+\.exe))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex WebApp = new Regex(@"(^|\s)--app(-id)?=", RegexOptions.CultureInvariant);

        public static bool IsHost(string program) { return Hosts.Contains(Path.GetFileNameWithoutExtension((program ?? "").Trim('"'))); }
        // The options that change how the program starts.
        public static string Options(string arguments) { return Source.Replace(arguments ?? "", "").Trim(); }
        // The program file as the shortcut spells it. A Windows Installer link has the state of its component in front.
        public static string Target(LinkInfo link)
        {
            if (link.StoreApp != null) return StoreApp.Target(link.StoreApp);
            string target = link.LaunchTarget ?? "";
            return !String.IsNullOrEmpty(link.InstallerIdentity) && target.StartsWith("3:", StringComparison.Ordinal) ? target.Substring(2) : target;
        }
        public static string Of(LinkInfo link) { return Of(Target(link), link.Arguments); }
        // Null for what is neither the path of a file nor a Store app.
        public static string Of(string target, string arguments)
        {
            string full, store = StoreApp.Of(target, arguments);
            if (store != null) return StoreApp.Target(store).ToUpperInvariant() + "\0";
            try
            {
                full = Environment.ExpandEnvironmentVariables((target ?? "").Trim().Trim('"'));
                if (!Path.IsPathRooted(full)) return null;
                full = Path.GetFullPath(full);
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
            string options = Options(arguments), named = Named(full, options);
            if (named != null) return named.ToUpperInvariant() + "\0";
            return full.ToUpperInvariant() + "\0" + (IsHost(full) || WebApp.IsMatch(options) ? options : "");
        }
        // The program that the options of an updater name, or its own that say the same. Null where they name none.
        public static string Named(string file, string options)
        {
            Match started = Started.Match(options);
            if (!started.Success) return null;
            string named = started.Groups[1].Success ? started.Groups[1].Value : started.Groups[2].Value, name = Path.GetFileName(file);
            return name.Equals("Update.exe", StringComparison.OrdinalIgnoreCase) || name.Equals(named, StringComparison.OrdinalIgnoreCase) ? Path.Combine(Path.GetDirectoryName(file) ?? "", named) : null;
        }
        // The program's file, in capitals, or the Store app as a target names it.
        public static string FileOf(string identity) { return identity.Substring(0, identity.IndexOf('\0')); }
    }

    // Whether Windows can draw the image file of an icon pack in full, as far as its first and last bytes tell without
    // decoding it. It also draws what there is of an image that was cut short, so drawing one does not notice. The tray and
    // the module both ask.
    public static class ArtworkFile
    {
        const string DamagedEnd = " file is damaged or incomplete.";
        static readonly byte[] PngHead = { 137, 80, 78, 71, 13, 10, 26, 10 }, PngEnd = { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 };

        // path: a file, or only its extension.
        public static string Damaged(string path)
        {
            string type = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            return "The " + (type == "WEBP" ? "WebP" : type) + DamagedEnd;
        }
        // Whether a reason for leaving an item out is that its file is damaged, which a new copy of the file repairs.
        public static bool IsDamage(string reason) { return reason != null && reason.EndsWith(DamagedEnd, StringComparison.Ordinal); }
        // Why the file can't be drawn as it should, or null when nothing is known to be wrong with it.
        public static string Problem(string path)
        {
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Whole(file, Path.GetExtension(path)) ? null : Fault(file, path);
        }
        // The same in every case: a file that can't be read says so.
        public static string ProblemOf(string path) { try { return Problem(path); } catch (Exception error) { return error.Message; } }
        // What to call a file that isn't whole. One that is named .ico but holds another kind of image is not damaged, and a new
        // copy of it would be the same.
        public static string Fault(Stream file, string path)
        {
            byte[] head = Bytes(file, 0, 8);
            bool other = Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase) &&
                (Same(head, PngHead) || Same(head, new byte[] { 255, 216, 255 }) || Same(head, new byte[] { 71, 73, 70, 56 }) || Same(head, new byte[] { 66, 77 }));
            return other ? "The file is named .ico but is not an icon file." : Damaged(path);
        }
        public static bool Whole(Stream file, string extension)
        {
            switch (extension.ToLowerInvariant())
            {
                case ".png": return WholePng(file);
                case ".ico": return WholeIco(file);
                case ".svg": return WholeSvg(file);
                default: return file.Length > 0;
            }
        }
        static byte[] Bytes(Stream file, long at, int count)
        {
            if (at < 0 || at >= file.Length) return new byte[0];
            byte[] bytes = new byte[(int)Math.Min(count, file.Length - at)];
            int read = 0, next;
            file.Position = at;
            while (read < bytes.Length && (next = file.Read(bytes, read, bytes.Length - read)) > 0) read += next;
            return bytes;
        }
        static bool Same(byte[] bytes, byte[] expected)
        {
            if (bytes.Length < expected.Length) return false;
            for (int i = 0; i < expected.Length; i++) if (bytes[i] != expected[i]) return false;
            return true;
        }
        static long Number(byte[] bytes, int at) { return BitConverter.ToUInt32(bytes, at); }
        static bool WholePng(Stream file)
        {
            byte[] head = Bytes(file, 0, 8);
            // Windows draws a JPEG, GIF, BMP or TIFF under this name as well. Nothing is known about those here.
            if (!Same(head, PngHead))
                return Same(head, new byte[] { 255, 216, 255 }) || Same(head, new byte[] { 71, 73, 70, 56 }) || Same(head, new byte[] { 66, 77 }) ||
                    Same(head, new byte[] { 73, 73, 42, 0 }) || Same(head, new byte[] { 77, 77, 0, 42 });
            // Some programs write more after the last chunk.
            return Same(Bytes(file, file.Length - PngEnd.Length, PngEnd.Length), PngEnd) || EndsPng(file, head.Length);
        }
        static long Big(byte[] bytes, int at) { return (long)bytes[at] << 24 | (long)bytes[at + 1] << 16 | (long)bytes[at + 2] << 8 | bytes[at + 3]; }
        // Whether the chunks from here lead to the one that ends a PNG, or else hold its whole picture: a file that lacks only
        // what comes after the picture is drawn in full.
        static bool EndsPng(Stream file, long at)
        {
            byte[] header = Bytes(file, at + 8, 13), chunk;
            using (MemoryStream picture = new MemoryStream())
            {
                while ((chunk = Bytes(file, at, 8)).Length == 8)
                {
                    long length = Big(chunk, 0);
                    string kind = Encoding.ASCII.GetString(chunk, 4, 4);
                    if (kind == "IEND") return true;
                    // Of a chunk that is cut short Windows uses what is there only when it is the picture's first one.
                    if (kind == "IDAT" && (picture.Length == 0 || at + 12 + length <= file.Length))
                    {
                        byte[] part = Bytes(file, at + 8, (int)Math.Min(length, Int32.MaxValue));
                        picture.Write(part, 0, part.Length);
                    }
                    at += 12 + length;
                }
                return HoldsPicture(header, picture);
            }
        }
        // Whether the packed data of a PNG fills the picture its header describes: for each row a byte for its filter and the
        // pixels. An interlaced picture comes as seven smaller ones.
        static bool HoldsPicture(byte[] header, MemoryStream packed)
        {
            if (header.Length < 13 || packed.Length < 2) return false;
            // The first column and row of each, and the steps to the next.
            int[][] pictures = header[12] == 0 ? new[] { new[] { 0, 0, 1, 1 } } :
                new[] { new[] { 0, 0, 8, 8 }, new[] { 4, 0, 8, 8 }, new[] { 0, 4, 4, 8 }, new[] { 2, 0, 4, 4 }, new[] { 0, 2, 2, 4 }, new[] { 1, 0, 2, 2 }, new[] { 0, 1, 1, 2 } };
            long width = Big(header, 0), height = Big(header, 4), bits = header[8] * (header[9] == 2 ? 3 : header[9] == 4 ? 2 : header[9] == 6 ? 4 : 1), missing = 0;
            foreach (int[] part in pictures)
            {
                long columns = (width - part[0] + part[2] - 1) / part[2], rows = (height - part[1] + part[3] - 1) / part[3];
                if (columns > 0 && rows > 0) missing += rows * (1 + (columns * bits + 7) / 8);
            }
            // Windows draws none as large as this. Its header is damaged.
            if (missing > 1L << 31) return false;
            byte[] read = new byte[65536];
            int count;
            // Two bytes about the packing come first.
            packed.Position = 2;
            try { using (DeflateStream data = new DeflateStream(packed, CompressionMode.Decompress)) while (missing > 0 && (count = data.Read(read, 0, read.Length)) > 0) missing -= count; }
            catch (InvalidDataException) { return false; }
            return missing <= 0;
        }
        // Every picture the directory names is in the file, as far as the directory says it goes: Windows draws none that is to
        // go on past the end. The picture's own header says how much of it the colors take: some programs, .NET among them,
        // write a wrong size into the directory.
        static bool WholeIco(Stream file)
        {
            byte[] head = Bytes(file, 0, 6);
            int count = Same(head, new byte[] { 0, 0, 1, 0 }) && head.Length == 6 ? head[4] | head[5] << 8 : 0;
            byte[] entries = Bytes(file, 6, 16 * count);
            if (count == 0 || entries.Length < 16 * count) return false;
            Dictionary<long, bool> seen = new Dictionary<long, bool>();
            for (int i = 0; i < count; i++)
            {
                long at = Number(entries, 16 * i + 12);
                if (at + Number(entries, 16 * i + 8) > file.Length) return false;
                if (seen.ContainsKey(at)) continue;
                seen[at] = true;
                byte[] info = Bytes(file, at, 40);
                if (Same(info, PngHead)) { if (EndsPng(file, at + PngHead.Length)) continue; return false; }
                if (info.Length < 40) return false;
                int bits = BitConverter.ToUInt16(info, 14);
                long colors = bits > 8 ? 0 : Number(info, 32) == 0 ? 1L << bits : Number(info, 32);
                if (at + Number(info, 0) + 4 * colors + (Number(info, 4) * bits + 31) / 32 * 4 * (Number(info, 8) / 2) > file.Length) return false;
            }
            return true;
        }
        // The last tag, before any comments, is the one that ends the drawing.
        static bool WholeSvg(Stream file)
        {
            const int Tail = 64 * 1024;
            byte[] head = Bytes(file, 0, 2);
            string text = Encoding.UTF8.GetString(Bytes(file, Math.Max(0, file.Length - Tail), Tail));
            // UTF-16 is left to the renderer.
            if (head.Length == 2 && ((head[0] == 255 && head[1] == 254) || (head[0] == 254 && head[1] == 255))) return true;
            while (true)
            {
                text = text.TrimEnd(' ', '\t', '\r', '\n', '\0');
                string start = text.EndsWith("-->", StringComparison.Ordinal) ? "<!--" : text.EndsWith("?>", StringComparison.Ordinal) ? "<?" : null;
                if (start == null) break;
                int at = text.LastIndexOf(start, StringComparison.Ordinal);
                // A comment longer than what was read says nothing about the drawing before it.
                if (at < 0) return file.Length > Tail;
                text = text.Substring(0, at);
            }
            int tag = text.LastIndexOf('<');
            if (tag < 0 || !text.EndsWith(">", StringComparison.Ordinal)) return false;
            string name = text.Substring(tag + 1).TrimStart('/').Split(' ', '\t', '\r', '\n', '/', '>')[0];
            return name == "svg" || name.EndsWith(":svg", StringComparison.Ordinal);
        }
    }
}
