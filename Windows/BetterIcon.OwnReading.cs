// What only has to be read of the shortcuts, this program reads itself, without a PowerShell process. The worker's module has the same
// reader (BetterIcon.Plan.cs), and reads everything again right before it writes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterIcon.Windows;

namespace BetterIcon.Tray
{
    static class OwnReading
    {
        static string[] Some(string[] folders) { return folders == null || folders.Length == 0 ? null : folders; }
        static ShortcutReader Reader(WorkerRequest request)
        {
            return new ShortcutReader(ArtCraftApps.Known, () => String.IsNullOrEmpty(request.InstallerBusyFile) ? ShortcutReader.Installing() : File.Exists(request.InstallerBusyFile));
        }
        static ShortcutPlaces User(WorkerRequest request) { return ShortcutPlaces.Of("CurrentUser", Some(request.ShortcutDirectory), request.StateDirectory); }
        static ShortcutPlaces Shared(WorkerRequest request) { return ShortcutPlaces.Of("AllUsers", null, request.StateDirectory); }
        // The apps as a Catalog lists them, and the shortcuts of apps whose program is there.
        public static AppEntry[] Apps(WorkerRequest request) { return Reader(request).Apps(User(request), Shared(request)).ToArray(); }
        public static string[] Working(WorkerRequest request) { return Reader(request).Working(User(request), Shared(request)); }
        // What an Apply or a Restore would do, or null for a request that is the worker's.
        public static WorkerReply Answer(WorkerRequest request)
        {
            KnownApps apps = ArtCraftApps.Known;
            bool plan = request.Action == "Preview" && request.PackFolder != null, both = request.Scope == "Both";
            if (!plan && request.Action != "RestorePreview") return null;
            // One app, several of them, or all (null). A name of nobody's is the worker's to refuse, and never widened to all.
            string[] only = request.Applications ?? (request.Application == null ? null : new[] { request.Application });
            if (only != null && (only.Length == 0 || (plan && only.Length > 1) || only.Any(app => !apps.IsOwn(app) && !apps.IsCustom(app)))) return null;
            string[] links = Some(request.ShortcutDirectory), sharedLinks = Some(request.SharedShortcutDirectory);
            var places = new List<ShortcutPlaces> { ShortcutPlaces.Of(both ? "CurrentUser" : request.Scope ?? "CurrentUser", links, request.StateDirectory) };
            // A fixture's request names its folders, also those that stand for the shared ones: it never reaches this PC's.
            bool fixture = links != null || !String.IsNullOrEmpty(request.StateDirectory);
            if (both && (!fixture || (!String.IsNullOrEmpty(request.SharedStateDirectory) && (sharedLinks != null || !plan)))) places.Add(ShortcutPlaces.Of("AllUsers", sharedLinks, request.SharedStateDirectory));
            ShortcutReader reader = Reader(request);
            var rows = new List<PlanItem>(); var results = new List<ResultItem>(); var records = new List<string>();
            foreach (ShortcutPlaces place in places) {
                string scope = both ? place.Scope : null;
                if (plan) {
                    // The worker's name of a personal pack.
                    string theme = request.Theme.StartsWith("User/", StringComparison.Ordinal) ? request.Theme.Substring(5) : request.Theme;
                    foreach (PlanItem row in reader.Plan(theme, request.PackFolder, place, only == null ? null : only[0])) { row.Scope = scope; rows.Add(row); }
                    continue;
                }
                records.Add(place.RecordsHash);
                try { foreach (ResultItem row in reader.Restore(place, only)) { row.Scope = scope; results.Add(row); } }
                // In a question about both places, records that can't be read cost only their own one, which is then one row.
                catch (InvalidDataException error) { if (!both) throw; results.Add(new ResultItem { Shortcut = "", Status = "Unreadable", Message = error.Message, Scope = scope }); }
            }
            return new WorkerReply { Success = true, InPlace = plan && both && only == null && ShortcutReader.InPlace(rows), Plan = rows.ToArray(), Results = results.ToArray(), StateHash = records.FirstOrDefault(), SharedStateHash = records.Skip(1).FirstOrDefault() };
        }
    }
}
