// The apps from the Microsoft Store on this PC, and others that come as a package (StoreApp): what they are called, how they look,
// and which of them a program file belongs to. Start's own list of apps knows all but the last.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    public static class StoreApps
    {
        // Where such an app is, in the place of a folder.
        public const string Place = "Microsoft Store";

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object result);
            [PreserveSig] int GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
        }
        [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumShellItems { [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem item, out uint fetched); }
        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string name, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        static T Item<T>(string name)
        {
            Guid iid = typeof(T).GUID; object item;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out item));
            return (T)item;
        }
        static string Name(IShellItem item, uint kind)
        {
            IntPtr name;
            if (item.GetDisplayName(kind, out name) < 0) return null;
            try { return Marshal.PtrToStringUni(name); }
            finally { Marshal.FreeCoTaskMem(name); }
        }
        // The ID and the name of each, or of this one alone (only), which has to be there. With hundreds of programs on the PC all of them
        // take a second, so it is not for the window's thread.
        public static KeyValuePair<string, string>[] Installed(string only)
        {
            List<KeyValuePair<string, string>> apps = new List<KeyValuePair<string, string>>();
            IShellItem item;
            if (only != null) {
                item = Item<IShellItem>(StoreApp.Target(only));
                try { return new[] { new KeyValuePair<string, string>(only, Name(item, 0) ?? "") }; }
                finally { Marshal.ReleaseComObject(item); }
            }
            IShellItem folder = Item<IShellItem>("shell:AppsFolder");
            Guid all = new Guid("94F60519-2850-4924-AA5A-D15E84868039"), iid = typeof(IEnumShellItems).GUID; // BHID_EnumItems
            object items = null; uint fetched;
            try {
                Marshal.ThrowExceptionForHR(folder.BindToHandler(IntPtr.Zero, ref all, ref iid, out items));
                while (((IEnumShellItems)items).Next(1, out item, out fetched) == 0 && fetched == 1) {
                    // SIGDN_PARENTRELATIVEPARSING, and the name that Start shows. The list also has every other program, by IDs of other forms.
                    try { string id = Name(item, 0x80018001); if (StoreApp.IsId(id)) apps.Add(new KeyValuePair<string, string>(id, Name(item, 0) ?? "")); }
                    finally { Marshal.ReleaseComObject(item); }
                }
            }
            finally { if (items != null) Marshal.ReleaseComObject(items); Marshal.ReleaseComObject(folder); }
            return apps.ToArray();
        }
        // An app's own picture, as Start and the taskbar have it. Windows has them up to 256 pixels wide.
        public static Bitmap Picture(string id, int size)
        {
            IShellItemImageFactory item = Item<IShellItemImageFactory>(StoreApp.Target(id));
            IntPtr handle = IntPtr.Zero;
            try {
                Marshal.ThrowExceptionForHR(item.GetImage(new Size(size, size), 4, out handle)); // SIIGBF_ICONONLY
                using (Bitmap drawn = Image.FromHbitmap(handle)) {
                    if (Image.GetPixelFormatSize(drawn.PixelFormat) != 32) return new Bitmap(drawn);
                    // The pixels have their transparency, which GDI+ takes for nothing.
                    BitmapData pixels = drawn.LockBits(new Rectangle(Point.Empty, drawn.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try { using (Bitmap whole = new Bitmap(pixels.Width, pixels.Height, pixels.Stride, PixelFormat.Format32bppPArgb, pixels.Scan0)) return new Bitmap(whole); }
                    finally { drawn.UnlockBits(pixels); }
                }
            }
            finally { if (handle != IntPtr.Zero) DeleteObject(handle); Marshal.ReleaseComObject(item); }
        }

        // A package's folder is named for the app, the version, the processor, the language and the publisher.
        static readonly Regex PackageFolder = new Regex(@"\A(.+\\WindowsApps\\([a-z0-9.\-]+)_[0-9.]+_[a-z0-9]+_[^_\\]*_([a-z0-9]{13}))\\(.+)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        // Whether a program file is a package's. id: the app that starts it, or null where the package doesn't say which one does.
        public static bool IsPackaged(string file, out string id)
        {
            id = null;
            Match place = PackageFolder.Match(file);
            if (!place.Success) return false;
            string family = place.Groups[2].Value + "_" + place.Groups[3].Value, program = place.Groups[4].Value;
            try {
                XDocument manifest;
                using (XmlReader reader = XmlReader.Create(Path.Combine(place.Groups[1].Value, "AppxManifest.xml"), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) manifest = XDocument.Load(reader);
                XElement[] apps = manifest.Descendants().Where(one => one.Name.LocalName == "Application" && one.Attribute("Id") != null).ToArray();
                // A program beside the app's own one, such as a helper, is still that app where the package has no other.
                XElement app = apps.FirstOrDefault(one => ((string)one.Attribute("Executable") ?? "").Replace('/', '\\').Equals(program, StringComparison.OrdinalIgnoreCase)) ?? (apps.Length == 1 ? apps[0] : null);
                string found = app == null ? null : family + "!" + (string)app.Attribute("Id");
                if (StoreApp.IsId(found)) id = found;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (XmlException) { }
            return true;
        }
    }
}
