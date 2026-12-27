// The icons that BetterIcon puts into ArtCraft Launcher, and the shortcuts that the Launcher changes with them. The Launcher is a
// stand-in here, which does to shortcuts what the real one does (0.21.3), in a folder of the test.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;
using BetterIcon.Windows;

static class LauncherIconTests
{
    static object Field(LauncherForm form, string name) { return ReapplyTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return ReapplyTests.Call(form, name, arguments); }

    // A start of the Launcher with "Update app shortcuts" on: each shortcut in and under this folder that is named after an app with a
    // picture gets a copy of that. Its bytes change as the Launcher changes them (shortcut_lnk.rs, shortcut_icons.rs).
    static void Start(string pictures, string links)
    {
        foreach (string picture in Directory.GetFiles(pictures, "*.png")) {
            string id = Path.GetFileNameWithoutExtension(picture); byte[] png = File.ReadAllBytes(picture);
            ulong print = 0xcbf29ce484222325; foreach (byte one in png) print = unchecked((print ^ one) * 0x100000001b3);
            string icon = Path.Combine(pictures, id + "-" + print.ToString("x16") + ".ico");
            if (!File.Exists(icon)) File.WriteAllBytes(icon, new byte[] { 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 1, 0, 32, 0 }.Concat(BitConverter.GetBytes(png.Length)).Concat(BitConverter.GetBytes(22)).Concat(png).ToArray());
            foreach (string shortcut in Directory.GetFiles(links, "*.lnk", SearchOption.AllDirectories).Where(file => Path.GetFileNameWithoutExtension(file).Replace(' ', '-').Equals(id, StringComparison.OrdinalIgnoreCase))) {
                byte[] old = File.ReadAllBytes(shortcut), next = WithIcon(old, icon);
                if (next.SequenceEqual(old)) continue;
                string kept = Path.Combine(pictures, "shortcut-backups", id, FileFacts.Digest(Encoding.UTF8.GetBytes(shortcut)).Substring(0, 16)), written = kept + ".written";
                Directory.CreateDirectory(Path.GetDirectoryName(kept));
                if (!File.Exists(kept) || !File.Exists(written) || !File.ReadAllLines(written).Contains(FileFacts.Digest(old))) File.WriteAllBytes(kept, old);
                File.WriteAllText(written, FileFacts.Digest(next));
                // A new file takes the shortcut's place.
                File.WriteAllBytes(shortcut + ".tmp", next); FileFacts.Put(shortcut + ".tmp", shortcut);
            }
        }
    }
    static byte[] WithIcon(byte[] link, string icon)
    {
        uint flags = BitConverter.ToUInt32(link, 20); int at = 76, place = 0;
        if ((flags & 1) != 0) at += 2 + BitConverter.ToUInt16(link, at);
        if ((flags & 2) != 0) at += BitConverter.ToInt32(link, at);
        for (uint bit = 4; bit <= 64; bit <<= 1) { if (bit == 64) place = at; if ((flags & bit) != 0) at += 2 + 2 * BitConverter.ToUInt16(link, at); }
        List<byte> next = link.Take(place).Concat(BitConverter.GetBytes((ushort)icon.Length)).Concat(Encoding.Unicode.GetBytes(icon)).ToList();
        for (int size; link.Length - at >= 8 && (size = BitConverter.ToInt32(link, at)) >= 8; at += size) if (BitConverter.ToUInt32(link, at + 4) != 0xA0000007) next.AddRange(link.Skip(at).Take(size));
        next.AddRange(link.Skip(at));
        byte[] bytes = next.ToArray(); BitConverter.GetBytes((flags | 64) & ~0x4000u).CopyTo(bytes, 20); BitConverter.GetBytes(0).CopyTo(bytes, 56);
        return bytes;
    }
    static bool IsOurs(string picture) { return Encoding.ASCII.GetString(File.ReadAllBytes(picture), 33, 31).Contains("tEXtSoftware\0BetterIcon"); }
    static bool Same(string picture, string icon)
    {
        using (Bitmap one = new Bitmap(picture)) using (Bitmap other = (Bitmap)typeof(LauncherForm).GetMethod("TryThumbnail", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { icon, 256, 0 })) {
            if (one.Size != new Size(256, 256)) return false;
            for (int y = 0; y < 256; y += 5) for (int x = 0; x < 256; x += 5) if (one.GetPixel(x, y) != other.GetPixel(x, y)) return false;
            return true;
        }
    }
    static void Change(LauncherForm form, string action, params object[] arguments)
    {
        if (ShortcutScopeTests.Answer(form, () => (Task)Call(form, action, arguments), dialog => dialog.DialogResult = DialogResult.OK) != 1) throw new Exception(action + " did not ask: " + ((Label)Field(form, "status")).Text);
    }

    public static void Run(string root, string source, JavaScriptSerializer json, Action<bool, string> check)
    {
        ReapplyTests.Bench bench = ReapplyTests.Prepare(root, source, "launcher-icons", json, false);
        string folder = Path.Combine(root, "launcher icons", "data"), pictures = Path.Combine(folder, "app-icon-overrides"), film = Path.Combine(bench.Links, "FilmCraft.lnk"), second = Path.Combine(bench.Links, "More", "PhotoCraft.lnk");
        bench.Fixture.LauncherDirectory = folder; byte[] original = File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk"));
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), film); ReapplyTests.Apply(source, bench.Fixture);
        Func<string, string> picture = id => Path.Combine(pictures, id + ".png"); Func<string[]> all = () => Directory.GetFiles(pictures, "*.png").Select(Path.GetFileNameWithoutExtension).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        // A look at the shortcuts, and the pictures that follow it.
        Action<LauncherForm> look = form => {
            int finished = ReapplyTests.ExactEvents(bench.State, "Reapply finished"); Call(form, "ScheduleReconcile", TimeSpan.Zero, true);
            if (!ReapplyTests.WaitFor(() => ReapplyTests.ExactEvents(bench.State, "Reapply finished") > finished && !ReapplyTests.Running(form), 60)) throw new Exception("The check did not finish.");
            ReapplyTests.Pump(2.5); LoadingTests.Wait((Task)Field(form, "givingIcons"));
        };
        Action<LauncherForm> ready = form => { ReapplyTests.WaitFor(() => Field(form, "catalog") != null && !ReapplyTests.Running(form), 90); ReapplyTests.WaitQuiet(form); };
        Action<string> choose = pack => {
            string path = Path.Combine(bench.State, "tray-preferences.json"); Preferences kept = json.Deserialize<Preferences>(File.ReadAllText(path)); kept.Theme = pack; File.WriteAllText(path, json.Serialize(kept));
        };
        Func<LauncherForm, string[]> ofPack = form => ((ThemeEntry)Call(form, "AppliedTheme")).Icons.Select(icon => LauncherIcons.Id(ArtCraftApps.Display(icon.Application))).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        byte[] mine; using (MemoryStream file = new MemoryStream()) using (Bitmap image = new Bitmap(64, 64)) { image.Save(file, System.Drawing.Imaging.ImageFormat.Png); mine = file.ToArray(); }

        ReapplyTests.WithForm(source, bench.Fixture, form => {
            ready(form); look(form); bool none = !Directory.Exists(folder);
            // The Launcher has run by now, with a picture that the user chose for FilmCraft.
            Directory.CreateDirectory(pictures); File.WriteAllText(Path.Combine(folder, "app.ron"), "{}"); File.WriteAllBytes(picture("filmcraft"), mine);
            look(form); string[] given = all(), wanted = ofPack(form);
            check(none && given.SequenceEqual(wanted) && wanted.Length > 10 && wanted.Contains("craft-anything") && given.All(id => IsOurs(picture(id)) == (id != "filmcraft")) && File.ReadAllBytes(picture("filmcraft")).SequenceEqual(mine),
                "Once ArtCraft Launcher has run on this PC, it gets the applied pack's icons for all apps, and keeps the one the user chose there (" + none + "; " + String.Join(" ", given) + "; the pack " + String.Join(" ", wanted) + ")");
            check(Same(picture("photocraft"), ReapplyTests.IconOf(bench.Photo)), "The picture of an app is the icon that its shortcut has, at 256 pixels");
            // The user takes one away in the Launcher (Reset).
            File.Delete(picture("wordcraft")); byte[] before = File.ReadAllBytes(picture("photocraft")); DateTime time = File.GetLastWriteTimeUtc(picture("photocraft")); look(form);
            check(!File.Exists(picture("wordcraft")) && File.GetLastWriteTimeUtc(picture("photocraft")) == time, "A picture that the user took away in the Launcher stays away, and the others are not written again");

            // The Launcher starts, and changes the user's own shortcuts.
            byte[] photo = File.ReadAllBytes(bench.Photo), filmed = File.ReadAllBytes(film); Label status = (Label)Field(form, "status"); ReapplyTests.WaitQuiet(form); status.Text = "";
            Start(pictures, bench.Links); bool changed = !File.ReadAllBytes(bench.Photo).SequenceEqual(photo) && ReapplyTests.IconOf(bench.Photo).StartsWith(pictures, StringComparison.OrdinalIgnoreCase);
            bool back = ReapplyTests.WaitFor(() => File.ReadAllBytes(bench.Photo).SequenceEqual(photo), 40); ReapplyTests.WaitFor(() => !ReapplyTests.Running(form), 60);
            check(changed && back && ReapplyTests.IconOf(film).StartsWith(pictures, StringComparison.OrdinalIgnoreCase) && !status.Text.Contains("PhotoCraft"),
                "A shortcut that the Launcher gave its copy of BetterIcon's picture is as BetterIcon left it again, without a word, and one with the user's own picture stays (" + changed + " " + back + "; " + ReapplyTests.IconOf(film) + "; " + status.Text + ")");
        });

        // Without BetterIcon running the Launcher starts once more. Then another pack is applied right away.
        Start(pictures, bench.Links); choose("Craft-Icons-Zach/Edgework");
        ReapplyTests.WithForm(source, bench.Fixture, form => {
            LoadingTests.Wait(form); byte[] cardboard = File.ReadAllBytes(picture("photocraft"));
            Change(form, "ApplyTheme"); string said = ((Label)Field(form, "status")).Text; bool themed = ReapplyTests.Themed(bench, bench.Photo); look(form);
            check(themed && said.StartsWith("PhotoCraft has Edgework's icon.", StringComparison.Ordinal) && !File.ReadAllBytes(picture("photocraft")).SequenceEqual(cardboard) && Same(picture("photocraft"), ReapplyTests.IconOf(bench.Photo)) &&
                File.Exists(picture("wordcraft")) && File.ReadAllBytes(picture("filmcraft")).SequenceEqual(mine),
                "Another pack goes on a shortcut that the Launcher had changed meanwhile, and into the Launcher, also where the user had taken the last one away (" + said + ")");
            // One more shortcut, which the user made after that, has its own icon until the Launcher starts.
            Directory.CreateDirectory(Path.GetDirectoryName(second)); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), second); ReapplyTests.WaitQuiet(form); look(form);
            bool plain = File.ReadAllBytes(second).SequenceEqual(original); Start(pictures, bench.Links); look(form);
            bool worn = plain && ReapplyTests.Themed(bench, bench.Photo) && ReapplyTests.IconOf(second).StartsWith(pictures, StringComparison.OrdinalIgnoreCase);
            Func<bool> restored = () => File.ReadAllBytes(bench.Photo).SequenceEqual(original) && File.ReadAllBytes(second).SequenceEqual(original);
            Change(form, "RestoreIcons", "PhotoCraft"); look(form); string[] left = all(); bool one = restored();
            check(worn && one && !left.Contains("photocraft") && left.Contains("wordcraft"), "An app that gets its own icon back has no picture in the Launcher any more, nor the Launcher's copy on a shortcut (" + worn + " " + one + "; " + String.Join(" ", left) + ")");
            Change(form, "ApplyTheme"); look(form); bool given = File.Exists(picture("photocraft")); Start(pictures, bench.Links);
            Change(form, "RestoreIcons", new object[] { null }); look(form); Dictionary<string, string> record = json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(bench.State, "launcher-icons.json")));
            check(given && restored() && all().SequenceEqual(new[] { "filmcraft" }) && File.ReadAllBytes(picture("filmcraft")).SequenceEqual(mine) && record.Count == 0,
                "With the original icons BetterIcon's pictures are gone from the Launcher, also right after it changed the shortcuts. The user's own one is there (" + given + "; " + String.Join(" ", all()) + "; " + ReapplyTests.IconOf(bench.Photo) + "; " + ReapplyTests.IconOf(second) + ")");
        });
    }
    // A shortcut that BetterIcon never changed has the Launcher's copy until the picture goes.
    public static void Own(string root, Action<bool, string> check)
    {
        string links = Path.Combine(root, "launcher-own-links"), state = Path.Combine(root, "launcher-own-state"), folder = Path.Combine(root, "launcher own"), pictures = Path.Combine(folder, "app-icon-overrides"), note = Path.Combine(links, "Craft Anything.lnk");
        foreach (string path in new[] { links, state, folder }) Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(folder, "app.ron"), "{}"); File.Copy(Path.Combine(root, "PhotoCraft.lnk"), note); byte[] own = File.ReadAllBytes(note);
        string art = Path.Combine(state, "art.png"); using (Bitmap image = new Bitmap(300, 300)) { using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Teal); image.Save(art); }
        LauncherIcons icons = new LauncherIcons(folder, ShortcutPlaces.Of("CurrentUser", new[] { links }, state)); var pack = new Dictionary<string, string> { { LauncherIcons.Id("Craft Anything"), art } };
        icons.Give(pack); Start(pictures, links); byte[] dressed = File.ReadAllBytes(note); icons.Return(); bool stays = File.ReadAllBytes(note).SequenceEqual(dressed) && !dressed.SequenceEqual(own);
        // Somebody changes it afterwards: it is theirs.
        icons.Give(new Dictionary<string, string>()); bool back = File.ReadAllBytes(note).SequenceEqual(own) && Directory.GetFiles(pictures, "*.png").Length == 0;
        icons.Give(pack); Start(pictures, links); ShellLink.SetIcon(note, art); byte[] theirs = File.ReadAllBytes(note); icons.Give(new Dictionary<string, string>());
        check(stays && back && File.ReadAllBytes(note).SequenceEqual(theirs), "A shortcut that BetterIcon never changed keeps the Launcher's copy, gets its own icon back as the picture goes, and stays as somebody made it since (" + stays + " " + back + ")");
        // The Launcher's folder was emptied: the pictures come again. A record that can't be read costs nothing.
        icons.Give(pack); Directory.Delete(pictures, true); icons.Give(pack); bool again = Directory.GetFiles(pictures, "*.png").Length == 1;
        File.WriteAllText(Path.Combine(state, "launcher-icons.json"), "{"); icons.Give(new Dictionary<string, string>(pack) { { "photocraft", Path.Combine(state, "missing.png") } });
        check(again && Directory.GetFiles(pictures).Select(Path.GetFileName).SequenceEqual(new[] { "craft-anything.png" }) && File.ReadAllText(Path.Combine(state, "launcher-icons.json")).Contains("craft-anything"),
            "Pictures come again once the Launcher's folder was emptied, a damaged record is made again, and an icon that isn't there gives none");
    }
}
