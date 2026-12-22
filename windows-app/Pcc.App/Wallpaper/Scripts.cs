// Small scripts put into the Desktop mode and visualiser pages before their own scripts run.
// They stand in for Electron's desktop-preload.js and visualizer-preload.js (the pages are
// unchanged), and for Chromium's screen-share prompt, which is how audio.js hears the music.
namespace Pcc.App.Wallpaper;

static class Scripts
{
    // window.deskBridge / window.viz: each onX(callback) gets the data of one { ch, data } message.
    static string Bridge(string global, string channels) => $$"""
        (() => {
          if (window !== window.top) return;
          const on = Object.create(null);
          window.chrome.webview.addEventListener('message', (e) => {
            const d = e.data;
            if (!d || typeof d.ch !== 'string') return;
            for (const fn of (on[d.ch] || []).slice()) { try { fn(d.data); } catch (err) { console.error(err); } }
          });
          const reg = (ch) => (fn) => { (on[ch] ||= []).push(fn); };
          const api = {};
          for (const [name, ch] of Object.entries({{channels}})) api[name] = reg(ch);
          Object.defineProperty(window, '{{global}}', { value: Object.freeze(api), writable: false, configurable: false });
        })();
        """;

    public static readonly string DeskBridge = Bridge("deskBridge", """
        { onLayout: 'desk-layout', onState: 'desk-state', onMedia: 'desk-media', onCover: 'desk-cover', onUpdate: 'desk-update',
          onStats: 'desk-stats', onWallpaper: 'desk-wallpaper', onActive: 'desk-active', onPerf: 'desk-perf',
          onBoard: 'desk-board', onPhotos: 'desk-photos', onUsage: 'desk-usage' }
        """);

    public static readonly string LiveBridge = Bridge("lw", """
        { onConfig: 'lw-config', onPlay: 'lw-play', onRelease: 'lw-release' }
        """);

    public static readonly string VizBridge = Bridge("viz", """
        { onConfig: 'viz-config', onCover: 'viz-cover', onMedia: 'viz-media', onListen: 'viz-listen', onActive: 'viz-active', onPerf: 'viz-perf' }
        """);

    // getDisplayMedia, answered without a prompt: a real MediaStream whose sound is what the
    // speakers play (captured in C#, AudioTap) and whose picture is a blank that audio.js stops
    // straight away. The sound arrives in a shared memory ring from C#:
    //   Int32 [0] samples written so far (wraps), [1] their sample rate, [2] ring length; Float32 ring from byte 16.
    // A timer copies what's new to an AudioWorklet, which plays it into the stream at the page's
    // own rate (stretching it if the speakers run at another rate). Nothing is played out loud.
    public const string AudioShim = """
        (() => {
          if (window !== window.top || !navigator.mediaDevices) return;
          let ring = null;   // { head: Int32Array, data: Float32Array }
          window.chrome.webview.addEventListener('sharedbufferreceived', (e) => {
            if (!e.additionalData || !e.additionalData.pcm) return;
            const buf = e.getBuffer();
            ring = { head: new Int32Array(buf, 0, 4), data: new Float32Array(buf, 16, (buf.byteLength - 16) / 4) };
          });
          const WORKLET = `
            class PccFeed extends AudioWorkletProcessor {
              constructor() {
                super();
                this.buf = new Float32Array(65536); this.mask = 65535;
                this.w = 0; this.r = 0; this.rate = sampleRate;
                this.port.onmessage = (e) => {
                  const { rate, s } = e.data;
                  if (rate > 0) this.rate = rate;
                  for (let i = 0; i < s.length; i++) this.buf[(this.w + i) & this.mask] = s[i];
                  this.w += s.length;
                  // Never lag far behind: the pictures should move with what's heard now.
                  if (this.w - this.r > this.rate * 0.12) this.r = this.w - this.rate * 0.04;
                };
              }
              process(inputs, outputs) {
                const out = outputs[0][0];
                if (!out) return true;
                const step = this.rate / sampleRate;
                for (let i = 0; i < out.length; i++) {
                  if (this.w - this.r < 2) { out[i] = 0; continue; }
                  const at = Math.floor(this.r), f = this.r - at;
                  out[i] = this.buf[at & this.mask] * (1 - f) + this.buf[(at + 1) & this.mask] * f;
                  this.r += step;
                }
                return true;
              }
            }
            registerProcessor('pcc-feed', PccFeed);`;
          const workletUrl = URL.createObjectURL(new Blob([WORKLET], { type: 'application/javascript' }));

          navigator.mediaDevices.getDisplayMedia = async function () {
            const ctx = new AudioContext();
            await ctx.audioWorklet.addModule(workletUrl);
            const node = new AudioWorkletNode(ctx, 'pcc-feed', { numberOfInputs: 0, numberOfOutputs: 1, outputChannelCount: [1] });
            const dest = ctx.createMediaStreamDestination();
            node.connect(dest);
            ctx.resume().catch(() => {});
            let seen = null;   // how many samples had been written when this one last looked
            const pump = setInterval(() => {
              if (!ring) return;
              const total = Atomics.load(ring.head, 0), rate = ring.head[1], cap = ring.data.length;
              if (seen === null) { seen = total; return; }
              let n = (total - seen) | 0;
              if (n <= 0) { if (n < 0) seen = total; return; }
              if (n > cap) n = Math.min(cap, 4096);   // fell far behind (the page was asleep): just the newest
              const s = new Float32Array(n);
              let at = (((total - n) % cap) + cap) % cap;
              for (let i = 0; i < n; i++) { s[i] = ring.data[at]; if (++at === cap) at = 0; }
              seen = total;
              node.port.postMessage({ rate, s }, [s.buffer]);
            }, 10);
            const sound = dest.stream.getAudioTracks()[0];
            const stopSound = sound.stop.bind(sound);
            let stopped = false;
            sound.stop = () => {
              stopSound();
              if (stopped) return;
              stopped = true;
              clearInterval(pump);
              ctx.close().catch(() => {});
              window.chrome.webview.postMessage({ audio: 'stop' });
            };
            const canvas = document.createElement('canvas');
            canvas.width = canvas.height = 2;
            const picture = canvas.captureStream(0).getVideoTracks()[0];
            window.chrome.webview.postMessage({ audio: 'start' });
            return new MediaStream([sound, picture]);
          };
        })();
        """;
}
