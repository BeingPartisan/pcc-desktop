// "Connect Digiicampus": the university's own sign-in page in a small window with its own browser
// profile (<data>\campus-web). PCC never sees the password; once the site sets its sign-in cookie,
// the token is handed to the core (which keeps it encrypted) and the window closes.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Pcc.Core;
using Pcc.Core.Campus;

namespace Pcc.App;

public static class CampusSignIn
{
    static Task<object>? _inProgress;

    public static string ProfileFolder(AppPaths paths) => paths.File("campus-web");

    public static Task<object> Connect(AppPaths paths, CampusService campus, Log log, Window? owner)
    {
        if (campus.Token() is { } t) return Task.FromResult<object>(new { ok = true, expiresAt = t.expiresAt });
        return _inProgress ??= Run(paths, campus, log, owner).ContinueWith(r => { _inProgress = null; return r.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static async Task<object> Run(AppPaths paths, CampusService campus, Log log, Window? owner)
    {
        var done = new TaskCompletionSource<object>();
        var web = new WebView2();
        var win = new Window
        {
            Title = "Sign in to Digiicampus", Width = 540, Height = 760, Content = web,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner is { IsVisible: true } ? owner : null,
        };
        var poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Finish(object result)
        {
            if (done.Task.IsCompleted) return;
            poll.Stop();
            done.TrySetResult(result);
            if (win.IsVisible) win.Close();
        }
        // The site sets the token cookie once sign-in completes.
        async void Check()
        {
            try
            {
                if (web.CoreWebView2 == null) return;
                var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync(CampusService.Origin);
                var c = cookies.FirstOrDefault(x => x.Name == "user");
                if (c != null && campus.AcceptCookie(c.Value) && campus.Token() is { } t) Finish(new { ok = true, expiresAt = t.expiresAt });
            }
            catch { }
        }
        poll.Tick += (_, _) => Check();
        win.Closed += (_, _) => { Finish(new { ok = false, canceled = true }); web.Dispose(); };
        win.Show();
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, ProfileFolder(paths));
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) log.Warn("campus", "sign-in page failed to load: " + e.WebErrorStatus);
                Check();
            };
            web.CoreWebView2.Navigate(CampusService.Origin + "/");
            poll.Start();
        }
        catch (Exception ex)
        {
            log.Error("campus", "sign-in window failed: " + ex.Message);
            Finish(new { ok = false, error = "The sign-in window could not open." });
        }
        return await done.Task;
    }

    /// <summary>Forget the sign-in: the site's own browser profile too (like Electron's clearStorageData).</summary>
    public static void ClearProfile(AppPaths paths, Log log)
    {
        try { if (Directory.Exists(ProfileFolder(paths))) Directory.Delete(ProfileFolder(paths), true); }
        catch (Exception ex) { log.Warn("campus", "could not clear the sign-in profile: " + ex.Message); }
    }
}
