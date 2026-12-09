// Digiicampus timetable, attendance and results, the same as Electron PCC's campus.js.
// PCC never sees the university password: you sign in on the university's own page (a window the
// app opens), and the site's sign-in token (a JWT in a cookie named "user") is kept, encrypted by
// Windows, to call the same feeds the site's own pages use. It lasts about a week; when it runs
// out, the saved timetable is still shown and the dashboard asks for a new sign-in.
// If Digiicampus changes its feed, ToSession / ToEvent / ToAttendance are the places to adjust.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pcc.Core.Campus;

public sealed class SignInRequired : Exception { }

public sealed partial class CampusService
{
    public const string Origin = "https://nls.digiicampus.com";
    const int WeeksAhead = 5;

    readonly HttpClient _http;
    readonly Log _log;
    readonly string _cacheFile;
    readonly Func<string?> _loadToken;
    readonly Action<string?> _saveToken;

    public CampusService(Log log, string cacheFile, Func<string?> loadToken, Action<string?> saveToken, HttpMessageHandler? handler = null)
    {
        _log = log; _cacheFile = cacheFile; _loadToken = loadToken; _saveToken = saveToken;
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(20);
    }

    // --- token ---

    public static JsonObject Claims(string token)
    {
        try
        {
            var part = token.Split('.')[1];
            return JsonNode.Parse(Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(part))) as JsonObject ?? new();
        }
        catch { return new(); }
    }

    /// <summary>(token, expiresAt ms or null) for a signed-in, unexpired session; null otherwise.</summary>
    public (string token, long? expiresAt)? Token()
    {
        var t = _loadToken();
        if (string.IsNullOrEmpty(t) || t.Split('.').Length != 3) return null;
        long? exp = Relay.Json.Num(Claims(t)["exp"], out var e) ? (long)(e * 1000) : null;
        if (exp is { } x && x <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return null;
        return (t, exp);
    }

    /// <summary>From the sign-in window: the cookie's value once the site has set it.</summary>
    public bool AcceptCookie(string rawValue)
    {
        var token = Uri.UnescapeDataString(rawValue ?? "");
        if (token.Split('.').Length != 3) return false;
        _saveToken(token);
        if (Token() == null) { _saveToken(null); return false; }
        _log.Info("campus", "signed in");
        return true;
    }

    public object Status()
    {
        var auth = Token();
        var cache = ReadCache();
        return new { connected = auth != null, expiresAt = auth?.expiresAt, syncedAt = cache?["syncedAt"]?.DeepClone() };
    }

    public JsonObject? ReadCache()
    {
        try { if (File.Exists(_cacheFile)) return JsonNode.Parse(File.ReadAllText(_cacheFile)) as JsonObject; }
        catch (Exception ex) { _log.Error("campus", "could not read the saved timetable: " + ex.Message); }
        return null;
    }

    public object Disconnect()
    {
        _saveToken(null);
        try { if (File.Exists(_cacheFile)) File.Delete(_cacheFile); }
        catch (Exception ex) { _log.Warn("campus", "could not remove the saved timetable: " + ex.Message); }
        _log.Info("campus", "disconnected");
        return new { ok = true };
    }

    // --- feed ---

    async Task<JsonNode?> Api(string pathAndQuery, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Origin + pathAndQuery);
        req.Headers.TryAddWithoutValidation("Auth-Token", token);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var res = await _http.SendAsync(req);
        if ((int)res.StatusCode is 401 or 403) throw new SignInRequired();
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Digiicampus answered {(int)res.StatusCode} for {pathAndQuery.Split('?')[0]}");
        return JsonNode.Parse(await res.Content.ReadAsStringAsync());
    }

    // JavaScript's "truthy", and String(x || '') for feed values.
    static bool Truthy(JsonNode? n) => n switch
    {
        null => false,
        JsonValue v when v.GetValueKind() == JsonValueKind.True => true,
        JsonValue v when v.GetValueKind() == JsonValueKind.False => false,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => Relay.Json.Num(v, out var d) && d != 0,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>() != "",
        _ => true,
    };
    static string Txt(JsonNode? n) => !Truthy(n) ? "" : n!.GetValueKind() == JsonValueKind.String ? n.GetValue<string>()
        : Relay.Json.Num(n, out var d) ? d.ToString(CultureInfo.InvariantCulture) : n.ToJsonString();
    static string Clean(JsonNode? n) => Spaces().Replace(Txt(n), " ").Trim();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    static JsonNode? Or(params JsonNode?[] options) => options.FirstOrDefault(Truthy);
    static JsonNode? C(JsonNode? n) => n?.DeepClone();
    static JsonNode OrNum(JsonNode? n, double fallback) => Truthy(n) ? n!.DeepClone() : JsonValue.Create(fallback)!;
    static JsonNode? NumOrNull(JsonNode? n) => n?.GetValueKind() == JsonValueKind.Number ? n.DeepClone() : null;
    static JsonNode? First(JsonNode? arr) => arr is JsonArray a && a.Count > 0 ? a[0] : null;
    static IEnumerable<JsonNode?> Arr(JsonNode? n) => n as JsonArray ?? new JsonArray();
    static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime MondayOfThisWeek(DateTime now)
    {
        var d = now.Date;
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    }

    /// <summary>One feed lesson -> the compact shape the dashboard uses. Start/end are local "2026-11-11 11:10:00".</summary>
    public static JsonObject? ToSession(JsonNode lesson, Dictionary<string, JsonNode?> courseNames)
    {
        var cls = First(lesson["classList"]) ?? new JsonObject();
        var classId = Or(cls["classId"], First(lesson["classIds"]));
        string start = lesson["start"] is { } st ? Txt(st) : "", end = lesson["end"] is { } en ? Txt(en) : "";
        if (start.Length < 16) return null;
        courseNames.TryGetValue(classId == null ? "undefined" : Txt(classId), out var courseName);
        return new JsonObject
        {
            ["id"] = C(lesson["id"]),
            ["date"] = start[..10], ["start"] = start[11..16], ["end"] = end.Length >= 16 ? end[11..16] : end.Length > 11 ? end[11..] : "",
            ["subject"] = Clean(Or(cls["courseName"], courseName, lesson["courseName"]) ?? "Class"),
            ["code"] = Clean(cls["courseCode"]), ["group"] = Clean(cls["batch"]),
            ["room"] = Clean(Or(lesson["venueDetails"]?["name"], lesson["venue"], lesson["room"])),
            ["teacher"] = string.Join(", ", Arr(lesson["facultyList"]).Select(f => Clean(f?["facultyName"])).Where(x => x != "")),
            ["title"] = Clean(Or(lesson["sessionTitle"], lesson["title"])),
            ["cancelled"] = Truthy(lesson["isCancelled"]), ["substitute"] = Truthy(lesson["substitute"]), ["online"] = Truthy(lesson["online"]),
        };
    }

    /// <summary>A university-calendar entry (holiday, exam period...) -> compact shape.</summary>
    public static JsonObject? ToEvent(JsonNode? ev)
    {
        if (ev == null || !Truthy(ev["starts"])) return null;
        return new JsonObject { ["name"] = Clean(ev["name"]), ["type"] = Clean(ev["type"]).ToLowerInvariant(), ["starts"] = C(ev["starts"]), ["ends"] = C(Or(ev["ends"], ev["starts"])) };
    }

    public static JsonObject? ToAttendance(JsonNode? raw)
    {
        if (raw?["courseAttendance"] is not JsonArray courses) return null;
        return new JsonObject
        {
            ["termId"] = C(raw["termId"]),
            ["present"] = OrNum(raw["totalPresent"], 0), ["absent"] = OrNum(raw["totalAbsent"], 0),
            ["total"] = OrNum(raw["totalClasses"], 0), ["percentage"] = OrNum(raw["percentage"], 0),
            ["courses"] = new JsonArray(courses.Select(c =>
            {
                var comps = Arr(c?["components"]).ToList();
                var sessions = comps.SelectMany(comp => Arr(comp?["attendance"])).ToList();
                return (JsonNode)new JsonObject
                {
                    ["name"] = Clean(c?["courseName"]), ["code"] = Clean(comps.FirstOrDefault()?["courseCode"]),
                    ["credits"] = Truthy(c?["courseCredits"]) ? C(c!["courseCredits"]) : null,
                    ["present"] = OrNum(c?["totalPresent"], 0), ["absent"] = OrNum(c?["totalAbsent"], 0), ["total"] = OrNum(c?["totalClasses"], 0),
                    ["scheduled"] = sessions.Count, ["percentage"] = OrNum(c?["percentage"], 0),
                    ["missed"] = new JsonArray(sessions
                        .Where(s => s != null && Txt(s["status"]) == "ABSENT" && !Truthy(s["doNotConsiderForAttendance"]))
                        .Select(s => { var d = s!["lessonStartTime"] is { } l ? Txt(l) : ""; return d.Length >= 10 ? d[..10] : d; })
                        .Where(d => DateOnlyPattern().IsMatch(d)).OrderBy(d => d, StringComparer.Ordinal).Select(d => (JsonNode)d).ToArray()),
                };
            }).ToArray()),
        };
    }
    [GeneratedRegex(@"^\d{4}-\d\d-\d\d$")] private static partial Regex DateOnlyPattern();

    public static JsonObject ToTermResult(JsonNode raw, JsonNode entry) => new()
    {
        ["examId"] = C(entry["examId"]), ["termId"] = C(entry["termId"]),
        ["name"] = Clean(Or(raw["termName"], entry["termName"], entry["examName"])),
        ["declaredAt"] = C(Or(raw["appliedAt"], entry["appliedAt"])),
        ["sgpa"] = NumOrNull(raw["sgpa"]),
        ["courses"] = new JsonArray(Arr(raw["courses"]).Select(c => (JsonNode)new JsonObject
        {
            ["name"] = Clean(c?["courseName"]), ["code"] = Clean(c?["courseCode"]), ["credits"] = OrNum(c?["courseCredits"], 0),
            ["marks"] = NumOrNull(c?["marks"]), ["grade"] = Clean(c?["grade"]), ["gradePoint"] = NumOrNull(c?["gradePoint"]),
            ["failed"] = Truthy(c?["hasFailed"]),
            ["counts"] = !(c?["considerForSgpaCalculation"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.False),
        }).ToArray()),
    };

    // Declared results don't change, so a term already saved isn't fetched again unless asked.
    async Task<JsonObject> FetchResults(string userId, string token, JsonNode? cached, bool refetchAll)
    {
        var list = await Api($"/api/v2/resultDeclaration/student/terms/{userId}", token) ?? new JsonObject();
        var known = new Dictionary<string, JsonNode>();
        if (!refetchAll && cached?["terms"] is JsonArray ct)
            foreach (var t in ct) if (t != null) known[Txt(t["examId"])] = t;
        var terms = new JsonArray();
        foreach (var entry in Arr(list["terms"]))
        {
            if (entry == null || !Truthy(entry["isRegularDeclared"])) continue;
            if (known.TryGetValue(Txt(entry["examId"]), out var k)) { terms.Add(k.DeepClone()); continue; }
            var raw = await Api($"/api/v2/resultDeclaration/student/term/{Txt(entry["examId"])}/{userId}", token) ?? new JsonObject();
            terms.Add(ToTermResult(raw, entry));
        }
        return new JsonObject { ["cgpa"] = NumOrNull(list["overallCgpa"]), ["totalCredits"] = Truthy(list["totalCredits"]) ? C(list["totalCredits"]) : null, ["terms"] = terms };
    }

    // An optional part (calendar, attendance, results) failing keeps the previous copy; a lapsed sign-in still stops everything.
    async Task<JsonNode?> Optional(string label, JsonNode? fallback, Func<Task<JsonNode?>> work)
    {
        try { return await work(); }
        catch (SignInRequired) { throw; }
        catch (Exception ex) { _log.Warn("campus", $"could not load {label}: {ex.Message}"); return fallback?.DeepClone(); }
    }

    public async Task<object> Sync(JsonElement? options, DateTime? nowOverride = null)
    {
        var auth = Token();
        if (auth == null) return new { ok = false, needsSignIn = true };
        var token = auth.Value.token;
        var userId = Claims(token)["ukid"] is { } u && Truthy(u) ? Txt(u) : "";
        var previous = ReadCache() ?? new JsonObject();
        bool refetch = options is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("refetchResults", out var rf) && rf.ValueKind == JsonValueKind.True;

        var from = MondayOfThisWeek(nowOverride ?? DateTime.Now);
        var to = from.AddDays(WeeksAhead * 7);
        try
        {
            var classes = await Api("/rest/classes/v2/", token);
            var classList = classes as JsonArray ?? new JsonArray();
            var courseNames = new Dictionary<string, JsonNode?>();
            foreach (var c in classList) if (c != null) courseNames[c["classId"] == null ? "undefined" : Txt(c["classId"]) is { Length: > 0 } k ? k : "0"] = Or(c["courseName"], c["className"]);
            var ids = classList.Select(c => c?["classId"]).Where(n => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number).Select(n => Txt(n)).ToList();

            JsonNode? lessons = new JsonArray();
            if (ids.Count > 0)
                lessons = await Api("/rest/classes/v2/lessons?" + string.Join("&", ids.Select(id => "classIds=" + id)) + $"&from={Ymd(from)}+00:00:00&to={Ymd(to)}+00:00:00", token);
            var lessonList = lessons as JsonArray ?? new JsonArray();

            var events = await Optional("the university calendar", new JsonArray(), () => Api("/rest/institutionalCalendar/events", token));

            // The current term is whichever one most of the synced lessons belong to.
            var termCounts = new Dictionary<string, int>();
            foreach (var l in lessonList)
            {
                var termId = Or(l?["termId"], First(l?["classList"])?["termId"]);
                if (termId != null) { var k = Txt(termId); termCounts[k] = termCounts.GetValueOrDefault(k) + 1; }
            }
            var currentTermId = termCounts.OrderByDescending(kv => kv.Value)
                .ThenBy(kv => long.TryParse(kv.Key, out var n) ? n : long.MaxValue).Select(kv => kv.Key).FirstOrDefault();

            var attendance = await Optional("attendance", previous["attendance"], async () =>
                userId == "" || currentTermId == null ? previous["attendance"]?.DeepClone()
                : ToAttendance(await Api($"/api/attendance/student/{userId}/term/{currentTermId}", token)));
            var results = await Optional("results", previous["results"], async () =>
                userId == "" ? previous["results"]?.DeepClone() : await FetchResults(userId, token, previous["results"], refetch));

            string fromStr = Ymd(from), toStr = Ymd(to);
            var sessions = lessonList.Where(l => l != null).Select(l => ToSession(l!, courseNames)).OfType<JsonObject>()
                .OrderBy(s => (string)s["date"]! + (string)s["start"]!, StringComparer.Ordinal).ToList();
            var evs = Arr(events).Select(ToEvent).OfType<JsonObject>()
                .Where(e => string.CompareOrdinal(Txt(e["ends"]), fromStr) >= 0 && string.CompareOrdinal(Txt(e["starts"]), toStr) <= 0).ToList();
            var data = new JsonObject
            {
                ["syncedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["from"] = fromStr, ["to"] = toStr,
                ["sessions"] = new JsonArray(sessions.ToArray<JsonNode>()), ["events"] = new JsonArray(evs.ToArray<JsonNode>()),
                ["attendance"] = attendance, ["results"] = results,
            };
            var tmp = _cacheFile + ".tmp";
            File.WriteAllText(tmp, data.ToJsonString());
            File.Move(tmp, _cacheFile, true);
            _log.Info("campus", $"sync complete: {sessions.Count} session(s), {evs.Count} calendar entr(ies), attendance "
                + (attendance is JsonObject a ? $"for {(a["courses"] as JsonArray)?.Count} course(s)" : "unavailable")
                + ", results " + (results is JsonObject r ? $"for {(r["terms"] as JsonArray)?.Count} term(s)" : "unavailable"));
            return new { ok = true, data };
        }
        catch (SignInRequired)
        {
            _log.Warn("campus", "sync: sign-in required");
            return new { ok = false, needsSignIn = true };
        }
        catch (Exception ex)
        {
            _log.Error("campus", "sync failed: " + ex.Message);
            return new { ok = false, error = ex.Message };
        }
    }
}
