// Mail for the Inbox page, the same as Electron PCC's main.js mail part: sign in over IMAP,
// list the last N days, download only the start (48 KB) of messages the dashboard hasn't seen.
// Sorting, course tags and date spotting stay in the dashboard (renderer/js/inbox.js).
// The inbox is opened read-only, so scanning never marks anything as read.
// Settings live in pcc-config.json under "mail"; the app password is stored by the app (encrypted).
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pcc.Core.Mail;

/// <summary>One message's envelope, as the scan needs it.</summary>
public sealed record MailHead(uint Uid, string FromName, string FromAddress, IReadOnlyList<string> To, IReadOnlyList<string> Cc, string ListHeaders);
public sealed record MailStart(uint Uid, MailHead Head, string MessageId, string Subject, DateTimeOffset? Date, bool Seen, string Text);

/// <summary>The mailbox, signed in. MailKit in real life; a pretend one in tests.</summary>
public interface IMailbox : IAsyncDisposable
{
    uint UidValidity { get; }
    Task<IList<uint>> SearchSince(DateTime since);
    Task<IList<MailHead>> Heads(IList<uint> uids);
    Task<IList<MailStart>> Starts(IList<uint> uids, int maxBytes);
}

/// <summary>A failure while signing in or reading, with what the server said.</summary>
public sealed class MailFailure(string kind, string server, string message) : Exception(message)
{
    public string Kind { get; } = kind;       // "auth", "notfound", "connect", "other"
    public string Server { get; } = server;
}

public sealed partial class MailService
{
    public const int DefaultDaysBack = 14;
    const int MaxNewPerScan = 250, FetchMaxBytes = 48 * 1024, TextChars = 2500, DirectMaxRecipients = 5;

    readonly SettingsStore _config;
    readonly Log _log;
    readonly Func<string?> _loadPassword;
    readonly Action<string> _savePassword;
    readonly Func<string, string, string, Task<IMailbox>> _open;   // (host, email, password)
    Task<object>? _scanInFlight;
    readonly object _gate = new();

    public MailService(SettingsStore config, Log log, Func<string?> loadPassword, Action<string> savePassword, Func<string, string, string, Task<IMailbox>> open)
    {
        _config = config; _log = log; _loadPassword = loadPassword; _savePassword = savePassword; _open = open;
    }

    JsonObject Mail() => _config.GetNode("mail") as JsonObject ?? new JsonObject { ["email"] = "", ["imapHost"] = "imap.gmail.com", ["allowedSenders"] = new JsonArray(), ["daysBack"] = DefaultDaysBack };
    static string S(JsonNode? n) => Relay.Json.Str(n);
    static string[] Strings(JsonNode? n) => n is JsonArray a ? a.Select(S).ToArray() : [];
    static int DaysBack(JsonObject m) => Relay.Json.Num(m["daysBack"], out var d) && d > 0 ? (int)d : DefaultDaysBack;
    static string Host(JsonObject m) => S(m["imapHost"]) is { Length: > 0 } h ? h : "imap.gmail.com";

    // One-time move from the old keyword scan's settings (the same as Electron's).
    void MigrateForInbox()
    {
        if (_config.GetNode("mail") is not JsonObject mail || mail["inboxMigrated"]?.GetValueKind() == JsonValueKind.True) return;
        mail["inboxMigrated"] = true;
        mail["daysBack"] = Math.Max(Relay.Json.Num(mail["daysBack"], out var dd) ? (int)dd : 0, DefaultDaysBack);
        var domain = S(mail["email"]).Split('@').ElementAtOrDefault(1);
        var old = Strings(mail["allowedSenders"]).Where(x => x != "").ToArray();
        if (!string.IsNullOrEmpty(domain) && old.Length > 0 && old.All(s => s.Contains('@') && !s.StartsWith('@')))
        {
            mail["legacyImportantSenders"] = new JsonArray(old.Select(x => (JsonNode)x).ToArray());
            mail["allowedSenders"] = new JsonArray("@" + domain);
        }
        _config.Set("mail", mail);
        _log.Info("mail", $"settings updated for the Inbox (last {mail["daysBack"]} days)");
    }

    public object GetConfig()
    {
        MigrateForInbox();
        var m = Mail();
        return new
        {
            email = S(m["email"]), imapHost = Host(m), allowedSenders = Strings(m["allowedSenders"]), daysBack = DaysBack(m),
            hasPassword = !string.IsNullOrEmpty(_loadPassword()), legacyImportantSenders = Strings(m["legacyImportantSenders"]),
        };
    }

    // Google shows app passwords as four groups of four letters; the spaces are only for reading.
    public static string TidyPassword(string raw)
    {
        var v = (raw ?? "").Trim();
        return SpacedAppPassword().IsMatch(v) ? Regex.Replace(v, @"\s+", "") : v;
    }
    [GeneratedRegex(@"^([a-z]{4}\s+){3}[a-z]{4}$", RegexOptions.IgnoreCase)] private static partial Regex SpacedAppPassword();

    public object SetConfig(JsonElement? input)
    {
        var i = input ?? default;
        JsonNode? N(string n) => i.ValueKind == JsonValueKind.Object && i.TryGetProperty(n, out var v) ? JsonNode.Parse(v.GetRawText()) : null;
        var m = Mail();
        m["email"] = S(N("email")).Trim();
        m["imapHost"] = N("imapHost");
        m["allowedSenders"] = N("allowedSenders");
        m["daysBack"] = N("daysBack");
        _config.Set("mail", m);
        var pw = TidyPassword(S(N("appPassword")));
        if (pw != "") _savePassword(pw);
        _log.Info("mail", pw != "" ? "settings saved (app password updated)" : "settings saved");
        return new { ok = true };
    }

    public object ClearLegacySenders()
    {
        var m = Mail();
        if (m.Remove("legacyImportantSenders")) _config.Set("mail", m);
        return new { ok = true };
    }

    // Mail servers answer a refused sign-in with little more than "Command failed".
    public static string Explain(MailFailure e, string host)
    {
        bool gmail = Regex.IsMatch(host ?? "", "gmail|google", RegexOptions.IgnoreCase);
        var server = e.Server.Trim();
        switch (e.Kind)
        {
            case "auth":
                if (Regex.IsMatch(server, "application-specific password", RegexOptions.IgnoreCase))
                    return "Sign-in refused: this account needs an app password, not your normal password. Create one at myaccount.google.com/apppasswords and paste it here.";
                if (gmail)
                    return "Sign-in refused by Gmail. Check the email address, and use a 16-letter app password (not your normal password) from myaccount.google.com/apppasswords. That page only works once 2-Step Verification is on. If it says the setting is not available, a college or work account may have it switched off by its administrator.";
                return $"Sign-in refused by {host}{(server != "" ? " (\"" + server + "\")" : "")}. Check the email address and password. Many providers need a separate app password for mail apps.";
            case "notfound": return $"Could not find the mail server \"{host}\". Check the IMAP server name and your internet connection.";
            case "connect": return $"Could not connect to {host}. Check your internet connection; some networks block mail apps.";
            default: return $"Could not read mail: {e.Message}{(server != "" ? " (" + server + ")" : "")}";
        }
    }

    public async Task<object> TestLogin()
    {
        var m = Mail();
        var password = _loadPassword();
        if (S(m["email"]) == "" || string.IsNullOrEmpty(password)) return new { ok = false, error = "Add your email address and app password first." };
        try
        {
            await using var box = await _open(Host(m), S(m["email"]), password);
            _log.Info("mail", "sign-in check passed");
            return new { ok = true };
        }
        catch (MailFailure e)
        {
            _log.Error("mail", $"sign-in check failed ({e.Kind}) {e.Server}");
            return new { ok = false, error = Explain(e, Host(m)) };
        }
    }

    /// <summary>One scan at a time: a second request while one runs gets the same answer.</summary>
    public Task<object> Scan(JsonElement? knownKeys)
    {
        var known = knownKeys is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).ToHashSet() : new HashSet<string>();
        lock (_gate)
        {
            if (_scanInFlight != null) return _scanInFlight;
            var t = RunScan(known);
            _scanInFlight = t;
            t.ContinueWith(_ => { lock (_gate) _scanInFlight = null; });
            return t;
        }
    }

    async Task<object> RunScan(HashSet<string> known)
    {
        MigrateForInbox();
        var mail = Mail();
        var password = _loadPassword();
        var email = S(mail["email"]);
        if (email == "" || string.IsNullOrEmpty(password))
        {
            _log.Warn("mail", "scan skipped: not set up");
            return new { error = "Mail is not set up. Add your email and app password in Settings.", notConfigured = true, messages = Array.Empty<object>() };
        }
        int daysBack = DaysBack(mail);
        _log.Info("mail", $"scan started (last {daysBack} days)");
        try
        {
            await using var box = await _open(Host(mail), email, password);
            var r = await ScanBox(box, known, Strings(mail["allowedSenders"]), email, daysBack, DateTime.Now);
            _log.Info("mail", $"scan complete: {r.messages.Count} new of {r.present.Count} in the last {daysBack} days{(r.more ? " (more next time)" : "")}");
            return new { messages = r.messages, present = r.present, audiences = r.audiences, more = r.more };
        }
        catch (MailFailure e)
        {
            _log.Error("mail", $"scan failed ({e.Kind}) {e.Server}");
            return new { error = Explain(e, Host(mail)), messages = Array.Empty<object>() };
        }
    }

    public static async Task<(List<object> messages, List<string> present, Dictionary<string, string> audiences, bool more)> ScanBox(
        IMailbox box, HashSet<string> known, string[] allowedSenders, string myEmail, int daysBack, DateTime now)
    {
        string KeyOf(uint uid) => $"{box.UidValidity}:{uid}";
        var allowed = allowedSenders.Select(a => a.ToLowerInvariant()).Where(a => a != "").ToArray();
        var uids = await box.SearchSince(now.AddDays(-daysBack));
        var present = new List<string>();
        var audiences = new Dictionary<string, string>();
        var wanted = new List<uint>();
        if (uids.Count > 0)
            foreach (var h in await box.Heads(uids))
            {
                var fromText = $"{h.FromName} <{h.FromAddress}>".ToLowerInvariant();
                if (allowed.Length > 0 && !allowed.Any(a => fromText.Contains(a))) continue;
                present.Add(KeyOf(h.Uid));
                audiences[KeyOf(h.Uid)] = Audience(h, myEmail);
                if (!known.Contains(KeyOf(h.Uid))) wanted.Add(h.Uid);
            }
        var batch = wanted.OrderByDescending(u => u).Take(MaxNewPerScan).ToList();
        var messages = new List<object>();
        if (batch.Count > 0)
            foreach (var m in await box.Starts(batch, FetchMaxBytes))
            {
                var body = Regex.Replace(m.Text ?? "", @"\s+", " ").Trim();
                messages.Add(new
                {
                    key = KeyOf(m.Uid), messageId = m.MessageId, fromName = m.Head.FromName, fromAddress = m.Head.FromAddress.ToLowerInvariant(),
                    subject = string.IsNullOrEmpty(m.Subject) ? "(no subject)" : m.Subject,
                    date = (m.Date ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
                    text = body.Length > TextChars ? body[..TextChars] : body,
                    seen = m.Seen,
                    audience = audiences.GetValueOrDefault(KeyOf(m.Uid), "list"),
                });
            }
        return (messages, present, audiences, wanted.Count > batch.Count);
    }

    // Gmail ignores dots and anything after "+" before the @.
    public static string SameInbox(string address)
    {
        var parts = (address ?? "").ToLowerInvariant().Trim().Split('@');
        if (parts.Length < 2 || parts[1] == "") return "";
        string local = parts[0].Split('+')[0], domain = parts[1];
        if (domain == "googlemail.com") domain = "gmail.com";
        if (domain == "gmail.com") local = local.Replace(".", "");
        return $"{local}@{domain}";
    }

    /// <summary>'direct', 'cc', 'group' or 'list': who the mail was addressed to, from your side.</summary>
    public static string Audience(MailHead h, string myAddress)
    {
        var me = SameInbox(myAddress);
        var to = h.To.Select(SameInbox).ToList();
        var cc = h.Cc.Select(SameInbox).ToList();
        var hd = h.ListHeaders.ToLowerInvariant();
        bool fromList = Regex.IsMatch(hd, @"^list-id:", RegexOptions.Multiline) || Regex.IsMatch(hd, @"^list-unsubscribe:", RegexOptions.Multiline)
            || Regex.IsMatch(hd, @"^precedence:\s*(bulk|list)", RegexOptions.Multiline);
        if (me == "" || fromList) return "list";
        if (to.Contains(me)) return to.Count + cc.Count <= DirectMaxRecipients ? "direct" : "group";
        if (cc.Contains(me)) return "cc";
        return "list";
    }

    /// <summary>Readable text from an HTML-only email.</summary>
    public static string HtmlToText(string html)
    {
        var s = Regex.Replace(html ?? "", @"<(script|style|head)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>|</p>|</div>|</li>|</tr>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<[^>]+>", " ");
        return WebUtility.HtmlDecode(s);
    }
}

/// <summary>The real mailbox, through MailKit. Read-only.</summary>
public sealed class ImapMailbox : IMailbox
{
    readonly MailKit.Net.Imap.ImapClient _client = new();
    MailKit.IMailFolder _inbox = null!;
    public uint UidValidity => _inbox.UidValidity;

    public static async Task<IMailbox> Open(string host, string email, string password)
    {
        var box = new ImapMailbox();
        try
        {
            box._client.Timeout = 30000;
            await box._client.ConnectAsync(host, 993, MailKit.Security.SecureSocketOptions.SslOnConnect);
            await box._client.AuthenticateAsync(email, password);
            box._inbox = box._client.Inbox;
            await box._inbox.OpenAsync(MailKit.FolderAccess.ReadOnly);
            return box;
        }
        catch (Exception ex)
        {
            await box.DisposeAsync();
            throw Wrap(ex);
        }
    }

    static MailFailure Wrap(Exception ex) => ex switch
    {
        MailFailure f => f,
        MailKit.Security.AuthenticationException a => new MailFailure("auth", a.Message, a.Message),
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData } s => new MailFailure("notfound", "", s.Message),
        SocketException or TimeoutException or IOException or OperationCanceledException => new MailFailure("connect", "", ex.Message),
        MailKit.Net.Imap.ImapCommandException c => new MailFailure("other", c.ResponseText ?? "", c.Message),
        _ => new MailFailure("other", "", ex.Message),
    };

    public async Task<IList<uint>> SearchSince(DateTime since)
    {
        try { return (await _inbox.SearchAsync(MailKit.Search.SearchQuery.DeliveredAfter(since.Date))).Select(u => u.Id).ToList(); }
        catch (Exception ex) { throw Wrap(ex); }
    }

    static MailHead Head(MailKit.IMessageSummary m)
    {
        var from = m.Envelope?.From.Mailboxes.FirstOrDefault();
        var list = m.Headers == null ? "" : string.Join("\n", m.Headers.Select(h => $"{h.Field}: {h.Value}"));
        return new MailHead(m.UniqueId.Id, from?.Name ?? "", from?.Address ?? "",
            m.Envelope?.To.Mailboxes.Select(x => x.Address).ToList() ?? new(), m.Envelope?.Cc.Mailboxes.Select(x => x.Address).ToList() ?? new(), list);
    }

    public async Task<IList<MailHead>> Heads(IList<uint> uids)
    {
        try
        {
            var req = new MailKit.FetchRequest(MailKit.MessageSummaryItems.Envelope | MailKit.MessageSummaryItems.UniqueId)
            { Headers = new MailKit.HeaderSet(["LIST-ID", "LIST-UNSUBSCRIBE", "PRECEDENCE"]) };
            var list = await _inbox.FetchAsync(uids.Select(u => new MailKit.UniqueId(u)).ToList(), req);
            return list.Select(Head).ToList();
        }
        catch (Exception ex) { throw Wrap(ex); }
    }

    public async Task<IList<MailStart>> Starts(IList<uint> uids, int maxBytes)
    {
        try
        {
            var req = new MailKit.FetchRequest(MailKit.MessageSummaryItems.Envelope | MailKit.MessageSummaryItems.UniqueId | MailKit.MessageSummaryItems.Flags);
            var sums = await _inbox.FetchAsync(uids.Select(u => new MailKit.UniqueId(u)).ToList(), req);
            var result = new List<MailStart>();
            foreach (var s in sums)
            {
                string text = "";
                try
                {
                    // Headers plus the opening of the body, never attachments (BODY.PEEK, so nothing is marked read).
                    using var stream = await _inbox.GetStreamAsync(s.UniqueId, 0, maxBytes);
                    var msg = await MimeKit.MimeMessage.LoadAsync(stream);
                    text = msg.TextBody ?? (msg.HtmlBody != null ? MailService.HtmlToText(msg.HtmlBody) : "");
                }
                catch { }   // a message cut off mid-way can fail to parse; its subject is still useful
                var id = s.Envelope?.MessageId ?? "";
                result.Add(new MailStart(s.UniqueId.Id, Head(s), id == "" ? "" : $"<{id}>", s.Envelope?.Subject ?? "", s.Envelope?.Date,
                    s.Flags is { } f && f.HasFlag(MailKit.MessageFlags.Seen), text));
            }
            return result;
        }
        catch (Exception ex) { throw Wrap(ex); }
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_client.IsConnected) await _client.DisconnectAsync(true); } catch { }
        _client.Dispose();
    }
}
