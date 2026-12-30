using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Octokit;

namespace AemulusModManager.Utilities;

public record UpdateNote(string Version, string Title, DateTime Date, IReadOnlyList<GameBananaItemUpdateChange> Changes, string Text) {
    public string Heading => string.Join("  ", new[] { Version, Regex.IsMatch(Title, $@"^(v|ver|version)?\.?\s*{Regex.Escape(Version)}$", RegexOptions.IgnoreCase) ? "" : Title }.Where(part => part != ""));
    public string When => Date.ToLocalTime().ToString("d MMM yyyy");
    public bool HasChanges => Changes.Count > 0;
    public bool HasText => Text != "" || !HasChanges;
    public string ShownText => HasText && Text == "" ? "No notes for this version." : Text;
}

public static class UpdateNotes {
    private const int PageSize = 50;
    private const int MaxPages = 20;

    private static string VersionOf(GameBananaItemUpdate update) => PackageVersion.Find(update.Version) ?? PackageVersion.Find(Regex.Match(update.Title ?? "", @"\bv(ersion)?\.?\s*\d+(\.\d+)*|\b\d+(\.\d+)+", RegexOptions.IgnoreCase).Value) ?? "";

    public static List<UpdateNote> Convert(IEnumerable<GameBananaItemUpdate>? updates) => (updates ?? []).Select(update => new UpdateNote(VersionOf(update), GameBananaRecord.ConvertHtmlToText(update.Title ?? ""), update.DateAdded,
        (update.Changes ?? []).Select(change => new GameBananaItemUpdateChange { Category = change.Category, Text = GameBananaRecord.ConvertHtmlToText(change.Text ?? "") }).ToList(), GameBananaRecord.ConvertHtmlToText(update.Text ?? ""))).ToList();

    public static string NewestVersion(List<UpdateNote> notes) => notes.Select(note => note.Version).FirstOrDefault(version => version != "") ?? "";

    public static List<UpdateNote> Since(List<UpdateNote> notes, string installedVersion) => FindInstalled(notes, installedVersion) is >= 0 and var index ? notes.Take(index).ToList() : notes;

    private static int FindInstalled(List<UpdateNote> notes, string installedVersion) => PackageVersion.Find(installedVersion) == null ? -1 : notes.FindIndex(note => note.Version != "" && !PackageVersion.IsNewer(note.Version, installedVersion));

    public static async Task<List<UpdateNote>> FromGameBanana(HttpClient client, string type, string id, string installedVersion, CancellationToken cancellation) {
        var notes = new List<UpdateNote>();
        for (var page = 1; page <= MaxPages; page++) {
            var answer = JObject.Parse(await client.GetStringAsync($"https://gamebanana.com/apiv11/{type}/{id}/Updates?_nPage={page}&_nPerpage={PageSize}", cancellation));
            var records = (answer["_aRecords"] as JArray ?? []).Where(record => (bool?)record["_bIsTrashed"] != true).ToList();
            foreach (var record in records) record["_sTitle"] ??= record["_sName"];
            notes.AddRange(Convert(records.Select(record => record.ToObject<GameBananaItemUpdate>()!)));
            if ((bool?)answer["_aMetadata"]?["_bIsComplete"] != false || FindInstalled(notes, installedVersion) >= 0) break;
        }
        return notes;
    }

    public static async Task<List<UpdateNote>> FromGitHub(GitHubClient client, string owner, string repository, string installedVersion) {
        var notes = new List<UpdateNote>();
        for (var page = 1; page <= MaxPages; page++) {
            var releases = await client.Repository.Release.GetAll(owner, repository, new ApiOptions { StartPage = page, PageCount = 1, PageSize = PageSize });
            notes.AddRange(releases.Where(release => !release.Draft && !release.Prerelease).Select(release => new UpdateNote(PackageVersion.Find(release.TagName) ?? "", release.Name is { Length: > 0 } name ? name : release.TagName, (release.PublishedAt ?? release.CreatedAt).UtcDateTime, [], (release.Body ?? "").Trim())));
            if (releases.Count < PageSize || FindInstalled(notes, installedVersion) >= 0) break;
        }
        return notes;
    }
}
