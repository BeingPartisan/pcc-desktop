// window.pcc for the dashboard, injected before PCC's own scripts run. It looks exactly like
// Electron PCC's preload.js to the page: window.pcc.name(...) returns a Promise with the answer,
// and window.pcc.onSomething(callback) registers a listener (returning a function to remove it).
// Messages to and from C# carry { id, name, args } and { id, result } / { event, data }.
namespace Pcc.App.Dashboard;

public static class BridgeScript
{
    public const string Source = """
        (() => {
          const pending = new Map();
          const listeners = Object.create(null);
          let next = 0;
          window.chrome.webview.addEventListener('message', (e) => {
            const d = e.data;
            if (!d) return;
            if (d.id !== undefined && pending.has(d.id)) { const resolve = pending.get(d.id); pending.delete(d.id); resolve(d.result); return; }
            if (d.event) for (const fn of (listeners[d.event] || []).slice()) { try { fn(d.data); } catch (err) { console.error(err); } }
          });
          const call = (name, args) => new Promise((resolve) => {
            const id = ++next;
            pending.set(id, resolve);
            let clean;
            try { clean = JSON.parse(JSON.stringify(args, (k, v) => v === undefined ? null : v)); } catch { clean = []; }
            window.chrome.webview.postMessage({ id, name, args: clean });
          });
          const api = new Proxy(Object.create(null), {
            get(_, name) {
              if (typeof name !== 'string' || name === 'then' || name === 'toJSON') return undefined;
              if (name === 'platform') return 'native';
              if (/^on[A-Z]/.test(name)) return (fn) => {
                (listeners[name] ||= []).push(fn);
                return () => { listeners[name] = (listeners[name] || []).filter((f) => f !== fn); };
              };
              return (...args) => call(name, args);
            },
            has(_, name) { return typeof name === 'string'; },
          });
          Object.defineProperty(window, 'pcc', { value: api, writable: false, configurable: false });
        })();
        """;
}
