// Developer builds: the nightly copies of ArtCraft apps that ArtCraft Launcher installs beside the stable ones.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace BetterIcon.Tray
{
    // ArtCraft Launcher keeps its developer builds under one folder of its own, the root:
    //   installed.json        what it installed: each app's id, its nightly version and the kind of package
    //   apps\<id>\<id>.exe    the program. It has no shortcut, so the search for shortcuts never finds it.
    //   profiles\<id>         the settings the developer build keeps, apart from the stable app's
    // The launcher starts a developer build with "--launch-profile nightly-v1 --profile-root <profiles\id> --".
    // BetterIcon starts it the same way, so it opens with the same settings from either place.
    public static class DeveloperBuilds
    {
        const string Verbatim = @"\\?\";
        const long LargestList = 8L * 1024 * 1024;
        // \z, not $: $ also matches before a last line break.
        static readonly Regex AppId = new Regex(@"^[a-z0-9][a-z0-9._-]{0,63}\z", RegexOptions.CultureInvariant);
        static readonly Regex NightlyVersion = new Regex(@"^\d+\.\d+\.\d+-nightly(?:[.+][0-9A-Za-z.+-]*)?\z", RegexOptions.CultureInvariant);
        static readonly Regex DrivePath = new Regex(@"^[A-Za-z]:\\", RegexOptions.CultureInvariant);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

        public static string DefaultRoot()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return String.IsNullOrEmpty(local) ? null : Path.Combine(local, "ArtCraft Launcher", "pre-release", "v1");
        }
        // A file that is missing, unreadable or not what the launcher writes means no developer builds, never an error.
        static bool Expected(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException ||
                error is InvalidOperationException || error is FormatException || error is System.Security.SecurityException || error is System.ComponentModel.Win32Exception;
        }
        // Changes when the launcher installs, updates or removes a developer build.
        public static string Stamp(string root)
        {
            try {
                if (String.IsNullOrEmpty(root)) return "";
                FileInfo list = new FileInfo(Path.Combine(root, "installed.json"));
                return list.Exists ? list.Length + "|" + list.LastWriteTimeUtc.Ticks : "";
            }
            catch (Exception error) { if (!Expected(error)) throw; return ""; }
        }
        // The developer builds under the root, by app id. Each is an entry the Launcher shows and starts; none has a shortcut.
        public static AppEntry[] Find(string root)
        {
            var found = new List<AppEntry>();
            try {
                if (String.IsNullOrEmpty(root)) return found.ToArray();
                root = Path.GetFullPath(root);
                FileInfo list = new FileInfo(Path.Combine(root, "installed.json"));
                // The launcher's list is a file of its own, never a link to another.
                if (!list.Exists || (list.Attributes & FileAttributes.ReparsePoint) != 0 || list.Length > LargestList) return found.ToArray();
                var json = new JavaScriptSerializer { MaxJsonLength = 2 * (int)LargestList };
                Dictionary<string, object> document;
                // Whatever the reader makes of a file that is not the launcher's, it is not a list of developer builds.
                try { document = json.DeserializeObject(File.ReadAllText(list.FullName)) as Dictionary<string, object>; }
                catch (Exception) { return found.ToArray(); }
                object apps;
                var records = document != null && document.TryGetValue("apps", out apps) ? apps as Dictionary<string, object> : null;
                if (records == null) return found.ToArray();
                foreach (KeyValuePair<string, object> record in records.OrderBy(pair => pair.Key, StringComparer.Ordinal)) {
                    try {
                        AppEntry entry = Entry(root, record.Key, record.Value as Dictionary<string, object>);
                        if (entry != null) found.Add(entry);
                    }
                    catch (Exception error) { if (!Expected(error)) throw; }
                }
            }
            catch (Exception error) { if (!Expected(error)) throw; }
            return found.ToArray();
        }
        static string Text(Dictionary<string, object> record, string name)
        {
            object value;
            return record.TryGetValue(name, out value) ? value as string : null;
        }
        // A folder or a file that is itself there, not a link to somewhere else.
        static bool Own(string path, bool folder)
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) == 0 && ((attributes & FileAttributes.Directory) != 0) == folder;
        }
        // Where a file really is: the path its volume gives for it, without the long-path prefix, or null. It is another
        // path than the one asked for when a folder on the way is a link.
        static string FinalPath(string path)
        {
            // No access to the file's contents is asked for: its name is all that is read.
            using (SafeFileHandle file = CreateFile(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero)) {
                if (file.IsInvalid) return null;
                var name = new StringBuilder(2048);
                uint length = GetFinalPathNameByHandle(file, name, (uint)name.Capacity, 0);
                if (length == 0 || length >= name.Capacity) return null;
                string final = name.ToString();
                return final.StartsWith(Verbatim, StringComparison.Ordinal) ? final.Substring(Verbatim.Length) : final;
            }
        }
        static AppEntry Entry(string root, string id, Dictionary<string, object> record)
        {
            if (record == null || id == null || !AppId.IsMatch(id)) return null;
            string version = Text(record, "version"), recorded = Text(record, "path");
            // Only a nightly the launcher unpacked into its own folder is a developer build.
            if (version == null || version.Length > 128 || !NightlyVersion.IsMatch(version) || Text(record, "kind") != "PortableZip" || recorded == null) return null;
            // An unpacked copy is this account's own. One the launcher marked as installed for the whole computer is not one.
            object elevated;
            if (record.TryGetValue("needs_root", out elevated) && elevated is bool && (bool)elevated) return null;
            string folder = Path.Combine(root, "apps", id), program = Path.Combine(folder, id + ".exe");
            if (!Own(folder, true) || !Own(program, false)) return null;
            // The launcher's record must name that program: a plain path on a drive that ends in apps\<id>\<id>.exe and is
            // the same path, or the path the program's volume gives for it. The launcher writes where a folder really is,
            // so the two differ when this account's folders are reached through a link. Nothing the list names is opened
            // to tell, and only the program in the app's own folder under the root is ever started.
            string place = @"\apps\" + id + @"\" + id + ".exe";
            string named = recorded.StartsWith(Verbatim, StringComparison.Ordinal) ? recorded.Substring(Verbatim.Length) : recorded;
            if (named.Length > 1024 || !DrivePath.IsMatch(named) || !named.EndsWith(place, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetFullPath(named), named, StringComparison.OrdinalIgnoreCase)) return null;
            if (!String.Equals(named, program, StringComparison.OrdinalIgnoreCase) && !String.Equals(named, FinalPath(program), StringComparison.OrdinalIgnoreCase)) return null;
            string letters = new string(id.Where(Char.IsLetterOrDigit).ToArray());
            string application = PackLibrary.Applications.FirstOrDefault(app => String.Equals(app, letters, StringComparison.OrdinalIgnoreCase)) ?? "";
            // The launcher names the profile beside the program it recorded, spelled the same way, long-path prefix included.
            string profile = recorded.Substring(0, recorded.Length - place.Length) + @"\profiles\" + id;
            return new AppEntry {
                Application = application, Name = Title(program, application, id), Target = program,
                Arguments = "--launch-profile nightly-v1 --profile-root " + WorkerClient.Quote(profile) + " --",
                OriginalIconPath = program, Scope = "CurrentUser", DeveloperBuild = true, Version = version
            };
        }
        // The name the program gives itself, such as "PhotoCraft Nightly".
        static string Title(string program, string application, string id)
        {
            string name = null;
            try { name = FileVersionInfo.GetVersionInfo(program).ProductName; }
            catch (Exception error) { if (!Expected(error)) throw; }
            name = name == null ? "" : name.Trim();
            if (name.Length > 0 && name.Length <= 80 && !name.Any(Char.IsControl)) return name;
            return (application == "ArtCraftLauncher" ? "ArtCraft Launcher" : application == "CraftAnything" ? "Craft Anything" : application.Length > 0 ? application : id) + " Nightly";
        }
        static string Program(string target)
        {
            if (String.IsNullOrWhiteSpace(target)) return "";
            try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'))); }
            catch (Exception error) { if (!Expected(error)) throw; return target; }
        }
        // The Launcher's entries: the shortcuts in their order, with each developer build where its name falls among them.
        // A shortcut someone made to a developer build's program gives way to the build's own entry, which starts it the
        // way ArtCraft Launcher does.
        public static AppEntry[] Merge(IEnumerable<AppEntry> shortcuts, IEnumerable<AppEntry> builds)
        {
            AppEntry[] developer = (builds ?? new AppEntry[0]).OrderBy(build => build.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var programs = new HashSet<string>(developer.Select(build => build.Target), StringComparer.OrdinalIgnoreCase);
            List<AppEntry> merged = (shortcuts ?? new AppEntry[0]).Where(app => !programs.Contains(Program(app.Target))).ToList();
            foreach (AppEntry build in developer) {
                // A build of the app that leads the grid stays with it. The others fall by name among the apps after it.
                bool leads = AppOrder.Leads(build.Application);
                int later = merged.FindIndex(app => AppOrder.Leads(app.Application) ? leads && String.Compare(app.Name, build.Name, StringComparison.CurrentCultureIgnoreCase) > 0
                    : leads || String.Compare(app.Name, build.Name, StringComparison.CurrentCultureIgnoreCase) > 0);
                merged.Insert(later < 0 ? merged.Count : later, build);
            }
            return merged.ToArray();
        }
        public static ProcessStartInfo StartInfo(AppEntry build)
        {
            return new ProcessStartInfo(build.Target, build.Arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(build.Target) };
        }
    }

    // The pill that marks a developer build, over the lower right corner of its icon.
    public static class DevTag
    {
        public const string Label = "dev";
        // About a quarter of a 48-pixel icon's height. It grows with the square root of the icon's size, so it stays
        // small on a large icon and readable on a small one.
        public static int Height(int iconSize) { return Math.Max(11, (int)Math.Round(1.9 * Math.Sqrt(Math.Max(1, iconSize)))); }
        static Font LabelFont(int height) { return new Font("Segoe UI", Math.Max(7F, height * 0.70F), FontStyle.Bold, GraphicsUnit.Pixel); }
        // Where the pill goes for an icon drawn in the given square: inside it, against its right and bottom edges.
        public static Rectangle Bounds(Graphics graphics, Rectangle icon, int iconSize)
        {
            int height = Height(iconSize), ring = Ring(height);
            using (Font font = LabelFont(height)) {
                float text = graphics.MeasureString(Label, font, PointF.Empty, StringFormat.GenericTypographic).Width;
                // Never wider than the icon: on the smallest icons the label keeps less room at its sides.
                int width = Math.Min(icon.Width - ring * 2, Math.Max(height * 2, (int)Math.Ceiling(text + height * 0.84F)));
                return new Rectangle(icon.Right - ring - width, icon.Bottom - ring - height, width, height);
            }
        }
        static int Ring(int height) { return Math.Max(1, (int)Math.Round(height * 0.09)); }
        static GraphicsPath Pill(RectangleF area)
        {
            GraphicsPath path = new GraphicsPath();
            float diameter = area.Height;
            path.AddArc(area.Left, area.Top, diameter, diameter, 90, 180);
            path.AddArc(area.Right - diameter, area.Top, diameter, diameter, 270, 180);
            path.CloseFigure();
            return path;
        }
        // The ring is the color behind the icons. It keeps the pill apart from artwork of any color.
        public static void Draw(Graphics graphics, Rectangle icon, int iconSize, Color fill, Color text, Color ring)
        {
            Rectangle pill = Bounds(graphics, icon, iconSize);
            int edge = Ring(pill.Height);
            GraphicsState state = graphics.Save();
            try {
                graphics.SmoothingMode = SmoothingMode.AntiAlias; graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (GraphicsPath outer = Pill(RectangleF.Inflate(pill, edge, edge)))
                using (SolidBrush brush = new SolidBrush(ring)) graphics.FillPath(brush, outer);
                using (GraphicsPath inner = Pill(pill))
                using (SolidBrush brush = new SolidBrush(fill)) graphics.FillPath(brush, inner);
                using (Font font = LabelFont(pill.Height))
                using (SolidBrush brush = new SolidBrush(text))
                using (StringFormat format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                    // The letters have no descenders, so the line's own middle sits a little above theirs.
                    graphics.DrawString(Label, font, brush, new RectangleF(pill.Left, pill.Top - pill.Height * 0.04F, pill.Width, pill.Height), format);
                }
            }
            finally { graphics.Restore(state); }
        }
    }
}
