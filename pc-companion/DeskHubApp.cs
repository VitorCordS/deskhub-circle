// DeskHub.exe v2.7.0 — Native Windows Companion & 4-Tab Dark UI (Universal: Mini 1.8", Pro Touch 2.4", Circle v1.0)
// Integracoes Oficiais:
//   - Spotify Web API (OAuth2 PKCE + Letras Sincronizadas LRCLIB + Controle Remoto)
//   - Discord Local RPC (discord-ipc-0: Call, Servidor, Status Mic/Fone, Avatares Reais RGB565)
//   - Steam Web API (Horas Totais, Conquistas %, Jogos Steam + 30+ PC Games)
//   - Windows Core Audio Master Volume HUD + Notificacoes + CPU/RAM/GPU + Pomodoro + Gato

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.VisualBasic.Devices;
using Microsoft.Win32;

namespace DeskHubApp
{
    static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            bool createdNew;
            _mutex = new Mutex(true, "Global\\DeskHubNativeAppMutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("DeskHub ja esta rodando na bandeja do Windows (perto do relogio).", "DeskHub v2.7", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startMinimized = false;
            foreach (string a in args)
            {
                if (a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) || a.Equals("-m", StringComparison.OrdinalIgnoreCase))
                    startMinimized = true;
            }

            try
            {
                Application.Run(new DeskHubContext(startMinimized));
            }
            finally
            {
                try { _mutex.ReleaseMutex(); } catch { }
                _mutex.Dispose();
            }
        }
    }

    // ======================== Configuracao Local ========================
    public class AppConfig
    {
        public string espUrl = "http://192.168.15.12";
        public string musicDisplayMode = "full";
        public bool enableNotifications = true;
        public bool enableActivity = true;
        public bool enableSysStats = true;
        public bool enableTouchCommands = true;
        public bool enableVolumeHud = true;
        public bool enableSpotifyApi = true;
        public int notifyDurationMs = 5500;

        // Discord Official Local RPC
        public string discordClientId = "";
        public string discordClientSecret = "";
        public string discordAccessToken = "";
        public string discordRefreshToken = "";

        // Spotify Official Web API (OAuth2 PKCE)
        public string spotifyClientId = "";
        public string spotifyAccessToken = "";
        public string spotifyRefreshToken = "";
        public long spotifyExpiresUtc = 0;

        // Steam Official Web API
        public string steamApiKey = "";
        public string steamId = "";

        public List<string> ignoreApps = new List<string>
        {
            "antigravity", "screensketch", "snippingtool",
            "shellexperiencehost", "systemsettings",
            "windows.systemtoast.securityandmaintenance", "microsoft.windows.explorer"
        };
    }

    // ======================== Win32 Hotkeys + Media Keys ========================
    public class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const int WM_HOTKEY = 0x0312;
        public event Action<int> HotkeyPressed;

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public static void TapKey(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        public static void SendCtrlShiftKey(byte vk)
        {
            keybd_event(0x11, 0, 0, UIntPtr.Zero);
            keybd_event(0x10, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(0x10, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(0x11, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && HotkeyPressed != null)
                HotkeyPressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        public void Dispose() { DestroyHandle(); }
    }

    // ======================== Windows Core Audio Master Volume (COM Nativo) ========================
    static class WindowsVolumeReader
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int f1(); int f2(); int f3(); int f4(); int f5(); int f6(); int f7(); int f8(); int f9();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            int f11(); int f12(); int f13(); int f14();
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        public static bool TryGetMasterVolume(out int levelPct, out bool muted)
        {
            levelPct = 0;
            muted = false;
            try
            {
                var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IMMDevice dev;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object obj;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                var ep = (IAudioEndpointVolume)obj;
                float scalar;
                bool isM;
                ep.GetMasterVolumeLevelScalar(out scalar);
                ep.GetMute(out isM);
                levelPct = Math.Max(0, Math.Min(100, (int)Math.Round(scalar * 100.0f)));
                muted = isM;
                Marshal.ReleaseComObject(ep);
                Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(enumerator);
                return true;
            }
            catch { return false; }
        }
    }

    // ======================== Spotify Official Web API (OAuth2 PKCE + LRCLIB) ========================
    public class SpotifyTrackData
    {
        public bool Active;
        public bool Playing;
        public string Title = "";
        public string Artist = "";
        public int PositionSec;
        public int DurationSec;
        public string CoverUrl = "";
        public string CoverHash = "";
        public byte[] CoverRgb565;
        public string LyricCurrent = "";
        public string LyricNext = "";
    }

    public class SpotifyApiClient
    {
        public const string RedirectUri = "http://127.0.0.1:53698/callback";
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly HttpClient _http = new HttpClient();

        private string _cachedCoverUrl = "";
        private int _cachedCoverSize = 0;
        private string _cachedCoverHash = "";
        private byte[] _cachedCoverBytes = null;

        private string _lrcKey = "";
        private List<KeyValuePair<double, string>> _lrcLines = new List<KeyValuePair<double, string>>();
        public string LastStatus = "Nao configurado";

        public SpotifyApiClient()
        {
            _http.Timeout = TimeSpan.FromSeconds(6);
        }

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").Replace("=", "");
        }

        public bool AuthorizeInteractive(AppConfig cfg, Action saveCfg)
        {
            if (string.IsNullOrWhiteSpace(cfg.spotifyClientId)) { LastStatus = "Informe o Client ID do Spotify."; return false; }

            byte[] rand = new byte[48];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(rand);
            string verifier = Base64Url(rand);
            string challenge;
            using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            string scope = Uri.EscapeDataString("user-read-currently-playing user-read-playback-state user-modify-playback-state");
            string authUrl = string.Format(
                "https://accounts.spotify.com/authorize?client_id={0}&response_type=code&redirect_uri={1}&code_challenge_method=S256&code_challenge={2}&scope={3}",
                Uri.EscapeDataString(cfg.spotifyClientId.Trim()),
                Uri.EscapeDataString(RedirectUri),
                challenge,
                scope);

            HttpListener listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:53698/callback/");
            try
            {
                listener.Start();
                Process.Start(authUrl);
                LastStatus = "Aguardando aprovacao no navegador...";

                var ctxTask = listener.GetContextAsync();
                if (!ctxTask.Wait(90000))
                {
                    LastStatus = "Tempo esgotado aguardando autorizacao.";
                    return false;
                }

                var ctx = ctxTask.Result;
                string code = ctx.Request.QueryString["code"];
                string err = ctx.Request.QueryString["error"];

                string html = (!string.IsNullOrEmpty(code))
                    ? "<html><body style='background:#12151d;color:#1ed760;font-family:Segoe UI;text-align:center;padding:40px'><h2>Spotify conectado ao DeskHub!</h2><p style='color:#ccc'>Pode fechar esta aba.</p></body></html>"
                    : "<html><body style='background:#12151d;color:#ff4455;font-family:Segoe UI;text-align:center;padding:40px'><h2>Autorizacao cancelada.</h2></body></html>";
                byte[] buf = Encoding.UTF8.GetBytes(html);
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = buf.Length;
                ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                ctx.Response.OutputStream.Close();

                if (string.IsNullOrEmpty(code))
                {
                    LastStatus = "Autorizacao recusada: " + err;
                    return false;
                }

                var form = new Dictionary<string, string>();
                form["client_id"] = cfg.spotifyClientId.Trim();
                form["grant_type"] = "authorization_code";
                form["code"] = code;
                form["redirect_uri"] = RedirectUri;
                form["code_verifier"] = verifier;

                var resp = _http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form)).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode)
                {
                    LastStatus = "Erro ao trocar token (HTTP " + (int)resp.StatusCode + ").";
                    return false;
                }
                string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var d = _json.Deserialize<Dictionary<string, object>>(body);
                if (d != null && d.ContainsKey("access_token"))
                {
                    cfg.spotifyAccessToken = Convert.ToString(d["access_token"]);
                    if (d.ContainsKey("refresh_token")) cfg.spotifyRefreshToken = Convert.ToString(d["refresh_token"]);
                    int expIn = d.ContainsKey("expires_in") ? Convert.ToInt32(d["expires_in"]) : 3600;
                    cfg.spotifyExpiresUtc = DateTime.UtcNow.AddSeconds(expIn - 90).Ticks;
                    saveCfg();
                    LastStatus = "Spotify conectado com sucesso!";
                    return true;
                }
                LastStatus = "Resposta invalida do Spotify.";
                return false;
            }
            catch (Exception ex)
            {
                LastStatus = "Erro: " + ex.Message;
                return false;
            }
            finally
            {
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private bool EnsureValidToken(AppConfig cfg, Action saveCfg)
        {
            if (string.IsNullOrWhiteSpace(cfg.spotifyClientId) || string.IsNullOrWhiteSpace(cfg.spotifyAccessToken))
                return false;

            if (DateTime.UtcNow.Ticks < cfg.spotifyExpiresUtc) return true;
            if (string.IsNullOrWhiteSpace(cfg.spotifyRefreshToken)) return false;

            try
            {
                var form = new Dictionary<string, string>();
                form["client_id"] = cfg.spotifyClientId.Trim();
                form["grant_type"] = "refresh_token";
                form["refresh_token"] = cfg.spotifyRefreshToken;
                var resp = _http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form)).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) return false;
                var d = _json.Deserialize<Dictionary<string, object>>(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (d != null && d.ContainsKey("access_token"))
                {
                    cfg.spotifyAccessToken = Convert.ToString(d["access_token"]);
                    if (d.ContainsKey("refresh_token")) cfg.spotifyRefreshToken = Convert.ToString(d["refresh_token"]);
                    int expIn = d.ContainsKey("expires_in") ? Convert.ToInt32(d["expires_in"]) : 3600;
                    cfg.spotifyExpiresUtc = DateTime.UtcNow.AddSeconds(expIn - 90).Ticks;
                    saveCfg();
                    return true;
                }
            }
            catch { }
            return false;
        }

        public bool ControlPlayback(AppConfig cfg, Action saveCfg, string cmd, bool currentlyPlaying)
        {
            if (!EnsureValidToken(cfg, saveCfg)) return false;
            try
            {
                HttpMethod method = HttpMethod.Post;
                string url = "";
                if (cmd == "media_next") url = "https://api.spotify.com/v1/me/player/next";
                else if (cmd == "media_prev") url = "https://api.spotify.com/v1/me/player/previous";
                else if (cmd == "media_playpause")
                {
                    method = HttpMethod.Put;
                    url = currentlyPlaying ? "https://api.spotify.com/v1/me/player/pause" : "https://api.spotify.com/v1/me/player/play";
                }
                else return false;

                var req = new HttpRequestMessage(method, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.spotifyAccessToken);
                var resp = _http.SendAsync(req).GetAwaiter().GetResult();
                return resp.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        private void EnsureLyrics(string title, string artist, int durSec)
        {
            string key = title + "|" + artist;
            if (_lrcKey == key) return;
            _lrcKey = key;
            _lrcLines = new List<KeyValuePair<double, string>>();
            try
            {
                string cleanT = Regex.Replace(title, @"\([^)]*\)|\[[^\]]*\]", "").Trim();
                string mainA = Regex.Split(artist, @",|&|\bfeat\.?\b", RegexOptions.IgnoreCase)[0].Trim();
                string url = string.Format("https://lrclib.net/api/get?track_name={0}&artist_name={1}&duration={2}",
                    Uri.EscapeDataString(cleanT), Uri.EscapeDataString(mainA), durSec);
                var resp = _http.GetAsync(url).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) return;
                var d = _json.Deserialize<Dictionary<string, object>>(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (d == null || !d.ContainsKey("syncedLyrics") || d["syncedLyrics"] == null) return;
                string lrc = Convert.ToString(d["syncedLyrics"]);
                Regex rx = new Regex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]");
                foreach (string rawLine in lrc.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    MatchCollection mc = rx.Matches(rawLine);
                    string text = DeskHubContext.ToAsciiSafe(rx.Replace(rawLine, "").Trim());
                    if (mc.Count > 0 && !string.IsNullOrEmpty(text))
                    {
                        foreach (Match m in mc)
                        {
                            double sec = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
                            if (m.Groups[3].Success) sec += int.Parse(m.Groups[3].Value.PadRight(3, '0').Substring(0, 3)) / 1000.0;
                            _lrcLines.Add(new KeyValuePair<double, string>(sec, text));
                        }
                    }
                }
                _lrcLines.Sort(delegate(KeyValuePair<double, string> a, KeyValuePair<double, string> b) { return a.Key.CompareTo(b.Key); });
            }
            catch { }
        }

        private void GetLyricPair(double posSec, out string cur, out string nxt)
        {
            cur = ""; nxt = "";
            if (_lrcLines.Count == 0) return;
            double p = posSec + 0.45;
            int idx = -1;
            for (int i = 0; i < _lrcLines.Count; i++)
            {
                if (_lrcLines[i].Key <= p) idx = i;
                else break;
            }
            if (idx < 0) { nxt = _lrcLines[0].Value; return; }
            cur = _lrcLines[idx].Value;
            if (idx + 1 < _lrcLines.Count) nxt = _lrcLines[idx + 1].Value;
        }

        public SpotifyTrackData PollCurrentlyPlaying(AppConfig cfg, Action saveCfg, int coverSize)
        {
            if (!cfg.enableSpotifyApi || !EnsureValidToken(cfg, saveCfg)) return null;
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/me/player/currently-playing");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.spotifyAccessToken);
                var resp = _http.SendAsync(req).GetAwaiter().GetResult();
                if ((int)resp.StatusCode == 204 || !resp.IsSuccessStatusCode)
                {
                    LastStatus = "Conectado (nada tocando)";
                    return null;
                }
                string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var d = _json.Deserialize<Dictionary<string, object>>(body);
                if (d == null || !d.ContainsKey("item") || d["item"] == null) return null;
                var item = d["item"] as Dictionary<string, object>;
                if (item == null) return null;

                bool isPlaying = d.ContainsKey("is_playing") && Convert.ToBoolean(d["is_playing"]);
                int posMs = (d.ContainsKey("progress_ms") && d["progress_ms"] != null) ? Convert.ToInt32(d["progress_ms"]) : 0;
                int durMs = item.ContainsKey("duration_ms") ? Convert.ToInt32(item["duration_ms"]) : 0;
                string title = item.ContainsKey("name") ? Convert.ToString(item["name"]) : "Sem titulo";

                var artists = new List<string>();
                var aList = item.ContainsKey("artists") ? item["artists"] as ArrayList : null;
                if (aList != null)
                {
                    foreach (object ao in aList)
                    {
                        var ad = ao as Dictionary<string, object>;
                        if (ad != null && ad.ContainsKey("name")) artists.Add(Convert.ToString(ad["name"]));
                    }
                }
                string artist = (artists.Count > 0) ? string.Join(", ", artists.ToArray()) : "Spotify";

                string coverUrl = "";
                var album = item.ContainsKey("album") ? item["album"] as Dictionary<string, object> : null;
                var imgs = (album != null && album.ContainsKey("images")) ? album["images"] as ArrayList : null;
                if (imgs != null && imgs.Count > 0)
                {
                    // Pega imagem media (~300x300) se houver, ou primeira disponivel
                    int pick = (imgs.Count >= 2) ? 1 : 0;
                    var imgObj = imgs[pick] as Dictionary<string, object>;
                    if (imgObj != null && imgObj.ContainsKey("url")) coverUrl = Convert.ToString(imgObj["url"]);
                }

                if (!string.IsNullOrEmpty(coverUrl) && (coverUrl != _cachedCoverUrl || coverSize != _cachedCoverSize || _cachedCoverBytes == null))
                {
                    try
                    {
                        byte[] rawImg = _http.GetByteArrayAsync(coverUrl).GetAwaiter().GetResult();
                        using (var ms = new MemoryStream(rawImg))
                        using (var bmp = new Bitmap(ms))
                        {
                            _cachedCoverBytes = DeskHubContext.ResizeCropToRgb565(bmp, coverSize, false);
                            _cachedCoverUrl = coverUrl;
                            _cachedCoverSize = coverSize;
                            using (var md5 = MD5.Create())
                            {
                                byte[] hb = md5.ComputeHash(Encoding.UTF8.GetBytes(coverUrl + "|" + coverSize));
                                StringBuilder hx = new StringBuilder("sp_");
                                for (int i = 0; i < 4; i++) hx.Append(hb[i].ToString("x2"));
                                _cachedCoverHash = hx.ToString();
                            }
                        }
                    }
                    catch { _cachedCoverBytes = null; _cachedCoverHash = ""; }
                }

                EnsureLyrics(title, artist, durMs / 1000);
                string lc, ln;
                GetLyricPair(posMs / 1000.0, out lc, out ln);

                LastStatus = (isPlaying ? "Tocando: " : "Pausado: ") + title + " - " + artist;
                return new SpotifyTrackData
                {
                    Active = true,
                    Playing = isPlaying,
                    Title = title,
                    Artist = artist,
                    PositionSec = posMs / 1000,
                    DurationSec = durMs / 1000,
                    CoverUrl = coverUrl,
                    CoverHash = _cachedCoverHash,
                    CoverRgb565 = _cachedCoverBytes,
                    LyricCurrent = lc,
                    LyricNext = ln
                };
            }
            catch { return null; }
        }
    }

    // ======================== Steam Official Web API (Horas + Conquistas + Perfil) ========================
    public class SteamGameExtra
    {
        public int TotalHours;
        public int AchUnlocked;
        public int AchTotal;
    }

    public class SteamApiClient
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly HttpClient _http = new HttpClient();
        private readonly Dictionary<int, SteamGameExtra> _cache = new Dictionary<int, SteamGameExtra>();
        public string LastStatus = "Opcional (mostra horas + conquistas)";

        public SteamApiClient() { _http.Timeout = TimeSpan.FromSeconds(5); }

        public string TestConnection(AppConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(cfg.steamApiKey) || string.IsNullOrWhiteSpace(cfg.steamId))
            {
                LastStatus = "Informe Steam API Key e SteamID64.";
                return LastStatus;
            }
            try
            {
                string url = string.Format("https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v0002/?key={0}&steamids={1}",
                    Uri.EscapeDataString(cfg.steamApiKey.Trim()), Uri.EscapeDataString(cfg.steamId.Trim()));
                var resp = _http.GetAsync(url).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) { LastStatus = "Erro Steam HTTP " + (int)resp.StatusCode; return LastStatus; }
                var d = _json.Deserialize<Dictionary<string, object>>(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                var rObj = (d != null && d.ContainsKey("response")) ? d["response"] as Dictionary<string, object> : null;
                var players = (rObj != null && rObj.ContainsKey("players")) ? rObj["players"] as ArrayList : null;
                if (players != null && players.Count > 0)
                {
                    var p = players[0] as Dictionary<string, object>;
                    string name = (p != null && p.ContainsKey("personaname")) ? Convert.ToString(p["personaname"]) : "OK";
                    LastStatus = "Steam conectado: " + name;
                    return LastStatus;
                }
                LastStatus = "SteamID64 nao encontrado.";
                return LastStatus;
            }
            catch (Exception ex) { LastStatus = "Erro: " + ex.Message; return LastStatus; }
        }

        public SteamGameExtra GetExtraForApp(AppConfig cfg, int appId)
        {
            if (appId <= 0 || string.IsNullOrWhiteSpace(cfg.steamApiKey) || string.IsNullOrWhiteSpace(cfg.steamId))
                return null;
            SteamGameExtra cached;
            if (_cache.TryGetValue(appId, out cached)) return cached;

            var extra = new SteamGameExtra();
            try
            {
                // 1. Horas totais jogadas (GetOwnedGames filtrado pelo appId)
                string gUrl = string.Format(
                    "https://api.steampowered.com/IPlayerService/GetOwnedGames/v0001/?key={0}&steamid={1}&format=json&include_played_free_games=1&appids_filter[0]={2}",
                    Uri.EscapeDataString(cfg.steamApiKey.Trim()), Uri.EscapeDataString(cfg.steamId.Trim()), appId);
                var gResp = _http.GetAsync(gUrl).GetAwaiter().GetResult();
                if (gResp.IsSuccessStatusCode)
                {
                    var gd = _json.Deserialize<Dictionary<string, object>>(gResp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    var rObj = (gd != null && gd.ContainsKey("response")) ? gd["response"] as Dictionary<string, object> : null;
                    var games = (rObj != null && rObj.ContainsKey("games")) ? rObj["games"] as ArrayList : null;
                    if (games != null && games.Count > 0)
                    {
                        var g0 = games[0] as Dictionary<string, object>;
                        if (g0 != null && g0.ContainsKey("playtime_forever"))
                            extra.TotalHours = Convert.ToInt32(g0["playtime_forever"]) / 60;
                    }
                }
            }
            catch { }

            try
            {
                // 2. Conquistas desbloqueadas / totais
                string aUrl = string.Format(
                    "https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v0001/?appid={0}&key={1}&steamid={2}",
                    appId, Uri.EscapeDataString(cfg.steamApiKey.Trim()), Uri.EscapeDataString(cfg.steamId.Trim()));
                var aResp = _http.GetAsync(aUrl).GetAwaiter().GetResult();
                if (aResp.IsSuccessStatusCode)
                {
                    var ad = _json.Deserialize<Dictionary<string, object>>(aResp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    var ps = (ad != null && ad.ContainsKey("playerstats")) ? ad["playerstats"] as Dictionary<string, object> : null;
                    var achs = (ps != null && ps.ContainsKey("achievements")) ? ps["achievements"] as ArrayList : null;
                    if (achs != null)
                    {
                        extra.AchTotal = achs.Count;
                        int unl = 0;
                        foreach (object ao in achs)
                        {
                            var a = ao as Dictionary<string, object>;
                            if (a != null && a.ContainsKey("achieved") && Convert.ToInt32(a["achieved"]) == 1) unl++;
                        }
                        extra.AchUnlocked = unl;
                    }
                }
            }
            catch { }

            _cache[appId] = extra;
            return extra;
        }
    }

    // ======================== Discord Official Local RPC ========================
    public class DiscordMemberInfo
    {
        public string Id, Name, Avatar;
        public bool Muted, Deafened, Speaking;
    }

    public class DiscordCallData
    {
        public bool Active, FromRpc, Muted, Deafened, Cam;
        public string Channel = "Canal de Voz", Server = "Discord", MembersText = "", AvatarHash = "";
        public int Elapsed, MemberCount, AvatarW, AvatarH;
        public byte[] AvatarRgb565;
    }

    public class DiscordRpcClient : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PeekNamedPipe(IntPtr hNamedPipe, IntPtr lpBuffer, uint nBufferSize,
            IntPtr lpBytesRead, out uint lpTotalBytesAvail, IntPtr lpBytesLeftThisMessage);

        private NamedPipeClientStream _pipe;
        private int _nonce = 1;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly Dictionary<string, string> _guildCache = new Dictionary<string, string>();
        private readonly Dictionary<string, Bitmap> _avatarCache = new Dictionary<string, Bitmap>();
        private readonly HashSet<string> _speakingUsers = new HashSet<string>();
        private string _subscribedChannel = "";
        private DateTime _lastTry = DateTime.MinValue;
        private DateTime? _callStart = null;
        private string _lastStripHash = "";
        private byte[] _lastStripBytes = null;

        public bool IsAuthenticated { get; private set; }
        public bool IsConnected { get { return _pipe != null && _pipe.IsConnected; } }

        public bool ConnectPipe()
        {
            ClosePipe();
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.None);
                    p.Connect(250);
                    _pipe = p;
                    return true;
                }
                catch { }
            }
            return false;
        }

        public void ClosePipe()
        {
            IsAuthenticated = false;
            _subscribedChannel = "";
            if (_pipe != null) { try { _pipe.Close(); _pipe.Dispose(); } catch { } _pipe = null; }
        }

        private uint AvailableBytes()
        {
            if (!IsConnected) return 0;
            try
            {
                uint avail = 0;
                if (PeekNamedPipe(_pipe.SafePipeHandle.DangerousGetHandle(), IntPtr.Zero, 0, IntPtr.Zero, out avail, IntPtr.Zero)) return avail;
            }
            catch { }
            return 0;
        }

        private bool SendFrame(int opcode, string payload)
        {
            if (!IsConnected) return false;
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(payload);
                byte[] hdr = new byte[8];
                BitConverter.GetBytes(opcode).CopyTo(hdr, 0);
                BitConverter.GetBytes(data.Length).CopyTo(hdr, 4);
                _pipe.Write(hdr, 0, 8);
                _pipe.Write(data, 0, data.Length);
                _pipe.Flush();
                return true;
            }
            catch { ClosePipe(); return false; }
        }

        private bool ReadExact(byte[] buf, int count)
        {
            int off = 0;
            while (off < count) { int n = _pipe.Read(buf, off, count - off); if (n <= 0) return false; off += n; }
            return true;
        }

        private string ReadFrame(int timeoutMs)
        {
            if (!IsConnected) return null;
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                while (AvailableBytes() < 8) { if (sw.ElapsedMilliseconds >= timeoutMs) return null; Thread.Sleep(15); }
                byte[] hdr = new byte[8];
                if (!ReadExact(hdr, 8)) { ClosePipe(); return null; }
                int op = BitConverter.ToInt32(hdr, 0);
                int len = BitConverter.ToInt32(hdr, 4);
                if (len <= 0 || len > 524288) { ClosePipe(); return null; }
                byte[] body = new byte[len];
                if (!ReadExact(body, len)) { ClosePipe(); return null; }
                if (op == 2) { ClosePipe(); return null; }
                return Encoding.UTF8.GetString(body);
            }
            catch { ClosePipe(); return null; }
        }

        private void HandleEvent(Dictionary<string, object> msg)
        {
            if (msg == null || !msg.ContainsKey("evt") || msg["evt"] == null) return;
            string evt = Convert.ToString(msg["evt"]);
            var data = msg.ContainsKey("data") ? msg["data"] as Dictionary<string, object> : null;
            if (data == null || !data.ContainsKey("user_id")) return;
            string uid = Convert.ToString(data["user_id"]);
            if (evt == "SPEAKING_START") _speakingUsers.Add(uid);
            else if (evt == "SPEAKING_STOP") _speakingUsers.Remove(uid);
        }

        private Dictionary<string, object> SendCmd(string cmd, Dictionary<string, object> args, string evtName, int timeoutMs)
        {
            if (!IsConnected) return null;
            string nonce = "dh_" + (_nonce++).ToString();
            var req = new Dictionary<string, object>();
            req["cmd"] = cmd; req["args"] = args ?? new Dictionary<string, object>(); req["nonce"] = nonce;
            if (!string.IsNullOrEmpty(evtName)) req["evt"] = evtName;
            if (!SendFrame(1, _json.Serialize(req))) return null;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                string raw = ReadFrame(150);
                if (raw == null) continue;
                try
                {
                    var obj = _json.Deserialize<Dictionary<string, object>>(raw);
                    if (obj != null && obj.ContainsKey("nonce") && Convert.ToString(obj["nonce"]) == nonce) return obj;
                    HandleEvent(obj);
                }
                catch { }
            }
            return null;
        }

        private Dictionary<string, object> PostOAuth(Dictionary<string, string> form)
        {
            try
            {
                using (var hc = new HttpClient())
                {
                    hc.Timeout = TimeSpan.FromSeconds(8);
                    var resp = hc.PostAsync("https://discord.com/api/oauth2/token", new FormUrlEncodedContent(form)).GetAwaiter().GetResult();
                    if (!resp.IsSuccessStatusCode) return null;
                    return _json.Deserialize<Dictionary<string, object>>(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                }
            }
            catch { return null; }
        }

        public bool EnsureConnected(AppConfig cfg, Action saveCfg, bool interactive)
        {
            if (string.IsNullOrWhiteSpace(cfg.discordClientId) || string.IsNullOrWhiteSpace(cfg.discordClientSecret)) return false;
            if (IsConnected && IsAuthenticated)
            {
                while (AvailableBytes() >= 8)
                {
                    string raw = ReadFrame(80);
                    if (raw == null) break;
                    try { HandleEvent(_json.Deserialize<Dictionary<string, object>>(raw)); } catch { }
                }
                return true;
            }
            if (!interactive && (DateTime.UtcNow - _lastTry).TotalSeconds < 12) return false;
            _lastTry = DateTime.UtcNow;
            if (!ConnectPipe()) return false;

            var hs = new Dictionary<string, object>();
            hs["v"] = 1; hs["client_id"] = cfg.discordClientId.Trim();
            if (!SendFrame(0, _json.Serialize(hs)) || ReadFrame(1500) == null) { ClosePipe(); return false; }

            if (!string.IsNullOrWhiteSpace(cfg.discordAccessToken))
            {
                var aArgs = new Dictionary<string, object>(); aArgs["access_token"] = cfg.discordAccessToken;
                var aResp = SendCmd("AUTHENTICATE", aArgs, null, 2000);
                if (aResp != null && Convert.ToString(aResp.ContainsKey("evt") ? aResp["evt"] : "") != "ERROR") { IsAuthenticated = true; return true; }
            }

            if (!string.IsNullOrWhiteSpace(cfg.discordRefreshToken))
            {
                var form = new Dictionary<string, string>();
                form["client_id"] = cfg.discordClientId.Trim(); form["client_secret"] = cfg.discordClientSecret.Trim();
                form["grant_type"] = "refresh_token"; form["refresh_token"] = cfg.discordRefreshToken;
                var tok = PostOAuth(form);
                if (tok != null && tok.ContainsKey("access_token"))
                {
                    cfg.discordAccessToken = Convert.ToString(tok["access_token"]);
                    if (tok.ContainsKey("refresh_token")) cfg.discordRefreshToken = Convert.ToString(tok["refresh_token"]);
                    saveCfg();
                    var aArgs = new Dictionary<string, object>(); aArgs["access_token"] = cfg.discordAccessToken;
                    var aResp = SendCmd("AUTHENTICATE", aArgs, null, 2000);
                    if (aResp != null && Convert.ToString(aResp.ContainsKey("evt") ? aResp["evt"] : "") != "ERROR") { IsAuthenticated = true; return true; }
                }
            }

            if (interactive)
            {
                var authArgs = new Dictionary<string, object>();
                authArgs["client_id"] = cfg.discordClientId.Trim();
                authArgs["scopes"] = new string[] { "rpc", "rpc.voice.read", "rpc.voice.write" };
                var authResp = SendCmd("AUTHORIZE", authArgs, null, 45000);
                var data = (authResp != null && authResp.ContainsKey("data")) ? authResp["data"] as Dictionary<string, object> : null;
                if (data != null && data.ContainsKey("code"))
                {
                    var form = new Dictionary<string, string>();
                    form["client_id"] = cfg.discordClientId.Trim(); form["client_secret"] = cfg.discordClientSecret.Trim();
                    form["grant_type"] = "authorization_code"; form["code"] = Convert.ToString(data["code"]); form["redirect_uri"] = "http://127.0.0.1";
                    var tok = PostOAuth(form);
                    if (tok != null && tok.ContainsKey("access_token"))
                    {
                        cfg.discordAccessToken = Convert.ToString(tok["access_token"]);
                        if (tok.ContainsKey("refresh_token")) cfg.discordRefreshToken = Convert.ToString(tok["refresh_token"]);
                        saveCfg();
                        var aArgs = new Dictionary<string, object>(); aArgs["access_token"] = cfg.discordAccessToken;
                        var aResp = SendCmd("AUTHENTICATE", aArgs, null, 2000);
                        if (aResp != null && Convert.ToString(aResp.ContainsKey("evt") ? aResp["evt"] : "") != "ERROR") { IsAuthenticated = true; return true; }
                    }
                }
            }
            ClosePipe();
            return false;
        }

        public bool ToggleVoice(AppConfig cfg, Action saveCfg, bool isMute)
        {
            if (!EnsureConnected(cfg, saveCfg, false)) return false;
            var cur = SendCmd("GET_VOICE_SETTINGS", new Dictionary<string, object>(), null, 1200);
            var data = (cur != null && cur.ContainsKey("data")) ? cur["data"] as Dictionary<string, object> : null;
            if (data == null) return false;
            var setArgs = new Dictionary<string, object>();
            if (isMute) setArgs["mute"] = !(data.ContainsKey("mute") && Convert.ToBoolean(data["mute"]));
            else setArgs["deaf"] = !(data.ContainsKey("deaf") && Convert.ToBoolean(data["deaf"]));
            SendCmd("SET_VOICE_SETTINGS", setArgs, null, 1200);
            return true;
        }

        private Bitmap GetAvatar(string uid, string avHash)
        {
            string key = uid + "|" + avHash;
            Bitmap cached;
            if (_avatarCache.TryGetValue(key, out cached)) return cached;
            string url;
            if (!string.IsNullOrEmpty(avHash)) url = string.Format("https://cdn.discordapp.com/avatars/{0}/{1}.png?size=64", uid, avHash);
            else { ulong idNum = 0; ulong.TryParse(uid, out idNum); url = string.Format("https://cdn.discordapp.com/embed/avatars/{0}.png", idNum % 5); }
            try
            {
                using (var hc = new HttpClient())
                {
                    hc.Timeout = TimeSpan.FromSeconds(4);
                    byte[] bytes = hc.GetByteArrayAsync(url).GetAwaiter().GetResult();
                    if (bytes != null && bytes.Length > 64)
                    {
                        using (var ms = new MemoryStream(bytes))
                        using (var bmp = new Bitmap(ms)) { Bitmap c = new Bitmap(bmp); _avatarCache[key] = c; return c; }
                    }
                }
            }
            catch { }
            return null;
        }

        private byte[] BuildAvatarStrip(List<DiscordMemberInfo> members, int w, int h, out string hashOut)
        {
            hashOut = "";
            if (members == null || members.Count == 0) return null;
            int n = Math.Min(members.Count, (w >= 190) ? 5 : 4);
            StringBuilder sig = new StringBuilder(); sig.Append(w).Append("x").Append(h);
            for (int i = 0; i < n; i++)
                sig.Append("|").Append(members[i].Id).Append("_").Append(members[i].Avatar).Append(members[i].Speaking ? "1" : "0").Append(members[i].Muted ? "1" : "0");
            using (var md5 = MD5.Create())
            {
                byte[] hb = md5.ComputeHash(Encoding.UTF8.GetBytes(sig.ToString()));
                StringBuilder hex = new StringBuilder("dc_"); for (int i = 0; i < 5; i++) hex.Append(hb[i].ToString("x2"));
                hashOut = hex.ToString();
            }
            if (hashOut == _lastStripHash && _lastStripBytes != null) return _lastStripBytes;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.Clear(Color.Black);
                    int avSize = h - 6, gap = 6, startX = (w - (n * avSize + (n - 1) * gap)) / 2, y0 = 3;
                    for (int i = 0; i < n; i++)
                    {
                        var m = members[i]; int x = startX + i * (avSize + gap);
                        Bitmap av = GetAvatar(m.Id, m.Avatar);
                        using (var path = new GraphicsPath())
                        {
                            path.AddEllipse(x + 2, y0 + 2, avSize - 4, avSize - 4);
                            GraphicsState st = g.Save(); g.SetClip(path);
                            if (av != null) g.DrawImage(av, x + 2, y0 + 2, avSize - 4, avSize - 4);
                            else
                            {
                                using (var br = new SolidBrush(Color.FromArgb(88, 101, 242))) g.FillRectangle(br, x, y0, avSize, avSize);
                                string init = (!string.IsNullOrEmpty(m.Name)) ? m.Name.Substring(0, 1).ToUpper() : "?";
                                using (var fnt = new Font("Segoe UI", (float)(avSize * 0.36), FontStyle.Bold))
                                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                                    g.DrawString(init, fnt, Brushes.White, new RectangleF(x, y0, avSize, avSize), sf);
                            }
                            g.Restore(st);
                        }
                        Color ring = m.Speaking ? Color.FromArgb(30, 215, 96) : ((m.Muted || m.Deafened) ? Color.FromArgb(239, 68, 68) : Color.FromArgb(88, 101, 242));
                        using (var pen = new Pen(ring, m.Speaking ? 2.4f : 1.6f)) g.DrawEllipse(pen, x + 1, y0 + 1, avSize - 2, avSize - 2);
                        if (m.Muted || m.Deafened)
                        {
                            int bx = x + avSize - 9, by = y0 + avSize - 9;
                            g.FillEllipse(Brushes.Black, bx - 1, by - 1, 10, 10);
                            using (var br = new SolidBrush(Color.FromArgb(239, 68, 68))) g.FillEllipse(br, bx, by, 8, 8);
                            g.DrawLine(Pens.White, bx + 2, by + 2, bx + 6, by + 6);
                        }
                    }
                }
                byte[] rgb = DeskHubContext.BitmapToRgb565Raw(bmp);
                _lastStripHash = hashOut; _lastStripBytes = rgb;
                return rgb;
            }
        }

        public DiscordCallData PollCall(AppConfig cfg, Action saveCfg, int stripW, int stripH)
        {
            Process[] procs = Process.GetProcessesByName("Discord");
            if (procs.Length == 0) procs = Process.GetProcessesByName("Vesktop");
            if (procs.Length == 0) { _callStart = null; ClosePipe(); return null; }

            if (EnsureConnected(cfg, saveCfg, false))
            {
                var vcResp = SendCmd("GET_SELECTED_VOICE_CHANNEL", new Dictionary<string, object>(), null, 1200);
                var data = (vcResp != null && vcResp.ContainsKey("data")) ? vcResp["data"] as Dictionary<string, object> : null;
                if (data != null && data.ContainsKey("id") && data["id"] != null)
                {
                    string chId = Convert.ToString(data["id"]);
                    string chName = data.ContainsKey("name") ? Convert.ToString(data["name"]) : "Canal de Voz";
                    string guildId = (data.ContainsKey("guild_id") && data["guild_id"] != null) ? Convert.ToString(data["guild_id"]) : "";

                    if (_subscribedChannel != chId)
                    {
                        _speakingUsers.Clear();
                        var sub = new Dictionary<string, object>(); sub["channel_id"] = chId;
                        SendCmd("SUBSCRIBE", sub, "SPEAKING_START", 800);
                        SendCmd("SUBSCRIBE", sub, "SPEAKING_STOP", 800);
                        _subscribedChannel = chId;
                    }

                    string srvName = "Chamada Privada";
                    if (!string.IsNullOrEmpty(guildId))
                    {
                        if (!_guildCache.ContainsKey(guildId))
                        {
                            var gArgs = new Dictionary<string, object>(); gArgs["guild_id"] = guildId;
                            var gResp = SendCmd("GET_GUILD", gArgs, null, 1200);
                            var gData = (gResp != null && gResp.ContainsKey("data")) ? gResp["data"] as Dictionary<string, object> : null;
                            if (gData != null && gData.ContainsKey("name")) _guildCache[guildId] = Convert.ToString(gData["name"]);
                        }
                        srvName = _guildCache.ContainsKey(guildId) ? _guildCache[guildId] : "Servidor Discord";
                    }

                    bool myMuted = false, myDeaf = false;
                    var vsResp = SendCmd("GET_VOICE_SETTINGS", new Dictionary<string, object>(), null, 1000);
                    var vsData = (vsResp != null && vsResp.ContainsKey("data")) ? vsResp["data"] as Dictionary<string, object> : null;
                    if (vsData != null)
                    {
                        if (vsData.ContainsKey("mute")) myMuted = Convert.ToBoolean(vsData["mute"]);
                        if (vsData.ContainsKey("deaf")) myDeaf = Convert.ToBoolean(vsData["deaf"]);
                    }

                    var members = new List<DiscordMemberInfo>();
                    var allNames = new List<string>();
                    var speakNames = new List<string>();
                    var vStates = data.ContainsKey("voice_states") ? data["voice_states"] as ArrayList : null;
                    if (vStates != null)
                    {
                        foreach (object item in vStates)
                        {
                            var st = item as Dictionary<string, object>; if (st == null || !st.ContainsKey("user")) continue;
                            var u = st["user"] as Dictionary<string, object>; if (u == null) continue;
                            string uid = Convert.ToString(u["id"]);
                            string nick = (st.ContainsKey("nick") && st["nick"] != null) ? Convert.ToString(st["nick"]) : "";
                            string gName = (u.ContainsKey("global_name") && u["global_name"] != null) ? Convert.ToString(u["global_name"]) : "";
                            string uName = (u.ContainsKey("username") && u["username"] != null) ? Convert.ToString(u["username"]) : "User";
                            string bestName = !string.IsNullOrEmpty(nick) ? nick : (!string.IsNullOrEmpty(gName) ? gName : uName);
                            string av = (u.ContainsKey("avatar") && u["avatar"] != null) ? Convert.ToString(u["avatar"]) : "";
                            bool uMuted = false, uDeaf = false;
                            var vso = st.ContainsKey("voice_state") ? st["voice_state"] as Dictionary<string, object> : null;
                            if (vso != null)
                            {
                                uMuted = (vso.ContainsKey("self_mute") && Convert.ToBoolean(vso["self_mute"])) || (vso.ContainsKey("mute") && Convert.ToBoolean(vso["mute"]));
                                uDeaf = (vso.ContainsKey("self_deaf") && Convert.ToBoolean(vso["self_deaf"])) || (vso.ContainsKey("deaf") && Convert.ToBoolean(vso["deaf"]));
                            }
                            bool spk = _speakingUsers.Contains(uid);
                            members.Add(new DiscordMemberInfo { Id = uid, Name = bestName, Avatar = av, Muted = uMuted, Deafened = uDeaf, Speaking = spk });
                            string safeN = DeskHubContext.ToAsciiSafe(bestName);
                            allNames.Add(safeN); if (spk) speakNames.Add(safeN);
                        }
                    }

                    if (!_callStart.HasValue) _callStart = DateTime.UtcNow;
                    string avHash;
                    byte[] strip = BuildAvatarStrip(members, stripW, stripH, out avHash);
                    return new DiscordCallData
                    {
                        Active = true, FromRpc = true, Channel = DeskHubContext.ToAsciiSafe(chName), Server = DeskHubContext.ToAsciiSafe(srvName),
                        Muted = myMuted, Deafened = myDeaf, Cam = DeskHubContext.IsCapabilityActive("webcam", "Discord"),
                        Elapsed = (int)(DateTime.UtcNow - _callStart.Value).TotalSeconds, MemberCount = members.Count,
                        MembersText = (speakNames.Count > 0) ? ("Falando: " + string.Join(", ", speakNames.ToArray())) : string.Join(", ", allNames.ToArray()),
                        AvatarHash = avHash, AvatarW = stripW, AvatarH = stripH, AvatarRgb565 = strip
                    };
                }
                _callStart = null; _subscribedChannel = ""; return null;
            }

            if (DeskHubContext.IsCapabilityActive("microphone", "Discord"))
            {
                if (!_callStart.HasValue) _callStart = DateTime.UtcNow;
                return new DiscordCallData { Active = true, FromRpc = false, Channel = "Canal de Voz", Server = "Ative Discord RPC", Elapsed = (int)(DateTime.UtcNow - _callStart.Value).TotalSeconds, MembersText = "Abra DeskHub -> Aba Discord" };
            }
            _callStart = null; return null;
        }

        public void Dispose()
        {
            ClosePipe();
            foreach (var bmp in _avatarCache.Values) { try { bmp.Dispose(); } catch { } }
            _avatarCache.Clear();
        }
    }

    // ======================== Nucleo em Bandeja (DeskHubContext v2.7.0) ========================
    public class DeskHubContext : ApplicationContext
    {
        public readonly string BaseDir, ConfigPath;
        public AppConfig Config;
        public readonly DiscordRpcClient DiscordRpc = new DiscordRpcClient();
        public readonly SpotifyApiClient SpotifyApi = new SpotifyApiClient();
        public readonly SteamApiClient SteamApi = new SteamApiClient();

        public int DetectedCoverSize = 82, DetectedAvatarW = 152, DetectedAvatarH = 38;
        public string DetectedDeviceInfo = "Aguardando ESP...";
        public bool DetectedOnline = false;
        public string DetectedModelLabel = "DeskHub";
        public string DetectedVersion = "";
        public string DetectedRes = "160x128";
        public string DetectedSsid = "";
        public long DetectedPingMs = 0;
        public int LastCpu = 0, LastRam = 0, LastGpu = 0, LastGpuTemp = 0;

        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly HttpClient _http = new HttpClient();
        private readonly PerformanceCounter _cpuCounter;
        private readonly ComputerInfo _compInfo = new ComputerInfo();
        private readonly bool _hasNvidiaSmi;
        private readonly string _pythonExe, _toastPy;
        private long _lastToastTime = 0;

        private NotifyIcon _tray;
        private HotkeyWindow _hkWin;
        private System.Windows.Forms.Timer _timer;
        private ConfigForm _configForm;
        private DateTime _lastHotkeyAt = DateTime.MinValue;
        private int _tickCount = 0, _busy = 0;

        private bool _spotifyWasActive = false, _spotifyIsPlaying = false;
        private int _lastVolLevel = -1;
        private bool _lastVolMuted = false;

        private bool _lastHadDiscord = false, _lastHadGame = false;
        private int _currentSteamAppId = 0;
        private string _gameKey = "", _gameTitle = "", _gamePlatform = "", _gameHash = "";
        private byte[] _gameRgb565 = null;
        private DateTime _gameStart = DateTime.UtcNow;

        private static readonly string[,] KnownPcGames = new string[,]
        {
            { "VALORANT-Win64-Shipping", "VALORANT", "Riot Games" }, { "League of Legends", "League of Legends", "Riot Games" },
            { "FortniteClient-Win64-Shipping", "Fortnite", "Epic Games" }, { "RobloxPlayerBeta", "Roblox", "Roblox" },
            { "FiveM_GTAProcess", "FiveM (GTA RP)", "FiveM" }, { "FiveM", "FiveM (GTA RP)", "FiveM" },
            { "GTA5", "Grand Theft Auto V", "Rockstar" }, { "Minecraft.Windows", "Minecraft Bedrock", "PC Game" },
            { "GenshinImpact", "Genshin Impact", "HoYoverse" }, { "StarRail", "Honkai: Star Rail", "HoYoverse" },
            { "RocketLeague", "Rocket League", "Epic Games" }, { "r5apex", "Apex Legends", "EA / PC" },
            { "Overwatch", "Overwatch 2", "Battle.net" }, { "cod", "Call of Duty", "PC Game" },
            { "Cyberpunk2077", "Cyberpunk 2077", "PC Game" }, { "eldenring", "Elden Ring", "PC Game" },
            { "FC25", "EA SPORTS FC 25", "EA App" }, { "FC24", "EA SPORTS FC 24", "EA App" },
            { "EscapeFromTarkov", "Escape from Tarkov", "PC Game" }, { "DeadByDaylight-Win64-Shipping", "Dead by Daylight", "PC Game" },
            { "RainbowSix", "Rainbow Six Siege", "Ubisoft" }, { "cs2", "Counter-Strike 2", "Steam" },
            { "dota2", "Dota 2", "Steam" }, { "Terraria", "Terraria", "PC Game" },
            { "Stardew Valley", "Stardew Valley", "PC Game" }, { "hollow_knight", "Hollow Knight", "PC Game" },
            { "Wow", "World of Warcraft", "Battle.net" }, { "Diablo IV", "Diablo IV", "Battle.net" },
            { "osu!", "osu!", "PC Game" }, { "factorio", "Factorio", "PC Game" }
        };

        public DeskHubContext(bool startMinimized)
        {
            BaseDir = AppDomain.CurrentDomain.BaseDirectory;
            string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskHub");
            try { Directory.CreateDirectory(appDataDir); } catch { }
            ConfigPath = Path.Combine(appDataDir, "config.json");
            // Migra config.json legado da pasta do exe se existir
            string legacyCfg = Path.Combine(BaseDir, "config.json");
            if (!File.Exists(ConfigPath) && File.Exists(legacyCfg))
            {
                try { File.Copy(legacyCfg, ConfigPath, false); } catch { }
            }
            _toastPy = Path.Combine(BaseDir, "read_toasts.py");
            _http.Timeout = TimeSpan.FromMilliseconds(2200);

            LoadConfig();

            _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            try { _cpuCounter.NextValue(); } catch { }
            _hasNvidiaSmi = FindInPath("nvidia-smi.exe") != null;
            _pythonExe = LocatePython();
            InitToastCursor();

            int initVol; bool initMut;
            if (WindowsVolumeReader.TryGetMasterVolume(out initVol, out initMut)) { _lastVolLevel = initVol; _lastVolMuted = initMut; }

            BuildTray();
            RegisterGlobalHotkeys();

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 450;
            _timer.Tick += OnTick;
            _timer.Start();

            Task.Run(delegate { ProbeEspDevice(); });

            if (!startMinimized) OpenConfigWindow();
            else _tray.ShowBalloonTip(2200, "DeskHub Studio v2.8", "Rodando na bandeja! Duplo clique para abrir o DeskHub Studio.", ToolTipIcon.Info);
        }

        public static Icon CreateAppIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                    using (var br = new SolidBrush(Color.FromArgb(0, 188, 255))) g.FillEllipse(br, 2, 2, 28, 28);
                    using (var br = new SolidBrush(Color.FromArgb(16, 20, 30))) g.FillRectangle(br, 7, 8, 18, 12);
                    g.FillRectangle(Brushes.LimeGreen, 9, 14, 4, 4);
                    g.FillRectangle(Brushes.Gold, 14, 11, 4, 7);
                    g.FillRectangle(Brushes.White, 19, 12, 4, 6);
                    g.FillRectangle(Brushes.White, 12, 22, 8, 2);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void BuildTray()
        {
            _tray = new NotifyIcon { Icon = CreateAppIcon(), Text = "DeskHub Studio v2.8 — PC Smart Display", Visible = true };
            _tray.DoubleClick += delegate { OpenConfigWindow(); };

            var menu = new ContextMenuStrip();
            var title = menu.Items.Add("DeskHub Studio v2.8 (Mini · Pro Touch · Circle)"); title.Enabled = false;
            menu.Items.Add("-");
            menu.Items.Add("Abrir DeskHub Studio...", null, delegate { OpenConfigWindow(); });
            menu.Items.Add("Configurar Wi-Fi do Display (/wifi)...", null, delegate { try { Process.Start(Config.espUrl + "/wifi"); } catch { } });
            menu.Items.Add("-");

            var viewMenu = new ToolStripMenuItem("Trocar Tela do Visor");
            viewMenu.DropDownItems.Add("Proxima Tela (Ctrl+Alt+T)", null, delegate { FireView("next"); });
            viewMenu.DropDownItems.Add("Automatico (Musica > Discord > Jogo)", null, delegate { FireView("auto"); });
            viewMenu.DropDownItems.Add("Monitor de PC (Ctrl+Alt+P)", null, delegate { FireView("toggle_sys"); });
            viewMenu.DropDownItems.Add("Timer Pomodoro (25m/5m)", null, delegate { FireView("pomodoro"); });
            viewMenu.DropDownItems.Add("Relogio + Clima + Gato", null, delegate { FireView("clock"); });
            viewMenu.DropDownItems.Add("Galeria SD (v3.0)", null, delegate { FireView("gallery"); });
            viewMenu.DropDownItems.Add("Calibrar Touch (v3.0)", null, delegate { FireView("calibrate"); });
            menu.Items.Add(viewMenu);

            var catMenu = new ToolStripMenuItem("Interagir com o Gato");
            catMenu.DropDownItems.Add("Carinho (Ctrl+Alt+C)", null, delegate { FireCat("pet"); });
            catMenu.DropDownItems.Add("Peixinho (v3.0)", null, delegate { FireCat("eat"); });
            catMenu.DropDownItems.Add("Miau (Ctrl+Alt+M)", null, delegate { FireCat("call"); });
            catMenu.DropDownItems.Add("Bolinha (Ctrl+Alt+B)", null, delegate { FireCat("play"); });
            catMenu.DropDownItems.Add("Borboleta", null, delegate { FireCat("butterfly"); });
            catMenu.DropDownItems.Add("Dormir", null, delegate { FireCat("sleep"); });
            menu.Items.Add(catMenu);

            menu.Items.Add("-");
            menu.Items.Add("Sair", null, delegate { ExitApp(); });
            _tray.ContextMenuStrip = menu;
        }

        public void OpenConfigWindow()
        {
            if (_configForm == null || _configForm.IsDisposed) _configForm = new ConfigForm(this);
            _configForm.RefreshFromState();
            _configForm.Show();
            _configForm.WindowState = FormWindowState.Normal;
            _configForm.BringToFront();
            _configForm.Activate();
        }

        private void RegisterGlobalHotkeys()
        {
            _hkWin = new HotkeyWindow();
            uint mods = 0x4003;
            HotkeyWindow.RegisterHotKey(_hkWin.Handle, 1, mods, (uint)Keys.C);
            HotkeyWindow.RegisterHotKey(_hkWin.Handle, 2, mods, (uint)Keys.M);
            HotkeyWindow.RegisterHotKey(_hkWin.Handle, 3, mods, (uint)Keys.B);
            HotkeyWindow.RegisterHotKey(_hkWin.Handle, 4, mods, (uint)Keys.P);
            HotkeyWindow.RegisterHotKey(_hkWin.Handle, 5, mods, (uint)Keys.T);
            _hkWin.HotkeyPressed += delegate(int id)
            {
                if ((DateTime.UtcNow - _lastHotkeyAt).TotalMilliseconds < 420) return;
                _lastHotkeyAt = DateTime.UtcNow;
                if (id == 1) FireCat("pet");
                else if (id == 2) FireCat("call");
                else if (id == 3) FireCat("play");
                else if (id == 4) FireView("toggle_sys");
                else if (id == 5) FireView("next");
            };
        }

        public void LoadConfig()
        {
            Config = new AppConfig();
            if (!File.Exists(ConfigPath)) { SaveConfig(); return; }
            try
            {
                var d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigPath, Encoding.UTF8));
                if (d == null) return;
                if (d.ContainsKey("espUrl") && d["espUrl"] != null) Config.espUrl = Convert.ToString(d["espUrl"]).Trim().TrimEnd('/');
                if (d.ContainsKey("musicDisplayMode") && d["musicDisplayMode"] != null) Config.musicDisplayMode = Convert.ToString(d["musicDisplayMode"]);
                if (d.ContainsKey("enableNotifications")) Config.enableNotifications = Convert.ToBoolean(d["enableNotifications"]);
                if (d.ContainsKey("enableActivity")) Config.enableActivity = Convert.ToBoolean(d["enableActivity"]);
                if (d.ContainsKey("enableSysStats")) Config.enableSysStats = Convert.ToBoolean(d["enableSysStats"]);
                if (d.ContainsKey("enableTouchCommands")) Config.enableTouchCommands = Convert.ToBoolean(d["enableTouchCommands"]);
                if (d.ContainsKey("enableVolumeHud")) Config.enableVolumeHud = Convert.ToBoolean(d["enableVolumeHud"]);
                if (d.ContainsKey("enableSpotifyApi")) Config.enableSpotifyApi = Convert.ToBoolean(d["enableSpotifyApi"]);
                if (d.ContainsKey("notifyDurationMs")) Config.notifyDurationMs = Convert.ToInt32(d["notifyDurationMs"]);
                if (d.ContainsKey("discordClientId") && d["discordClientId"] != null) Config.discordClientId = Convert.ToString(d["discordClientId"]);
                if (d.ContainsKey("discordClientSecret") && d["discordClientSecret"] != null) Config.discordClientSecret = Convert.ToString(d["discordClientSecret"]);
                if (d.ContainsKey("discordAccessToken") && d["discordAccessToken"] != null) Config.discordAccessToken = Convert.ToString(d["discordAccessToken"]);
                if (d.ContainsKey("discordRefreshToken") && d["discordRefreshToken"] != null) Config.discordRefreshToken = Convert.ToString(d["discordRefreshToken"]);
                if (d.ContainsKey("spotifyClientId") && d["spotifyClientId"] != null) Config.spotifyClientId = Convert.ToString(d["spotifyClientId"]);
                if (d.ContainsKey("spotifyAccessToken") && d["spotifyAccessToken"] != null) Config.spotifyAccessToken = Convert.ToString(d["spotifyAccessToken"]);
                if (d.ContainsKey("spotifyRefreshToken") && d["spotifyRefreshToken"] != null) Config.spotifyRefreshToken = Convert.ToString(d["spotifyRefreshToken"]);
                if (d.ContainsKey("spotifyExpiresUtc")) Config.spotifyExpiresUtc = Convert.ToInt64(d["spotifyExpiresUtc"]);
                if (d.ContainsKey("steamApiKey") && d["steamApiKey"] != null) Config.steamApiKey = Convert.ToString(d["steamApiKey"]);
                if (d.ContainsKey("steamId") && d["steamId"] != null) Config.steamId = Convert.ToString(d["steamId"]);
            }
            catch { }
        }

        public void SaveConfig()
        {
            try
            {
                string clean = (Config.espUrl ?? "").Trim().TrimEnd('/');
                if (!string.IsNullOrEmpty(clean) && !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    clean = "http://" + clean;
                Config.espUrl = clean;
                File.WriteAllText(ConfigPath, _json.Serialize(Config), Encoding.UTF8);
            }
            catch { }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                    return key != null && !string.IsNullOrWhiteSpace(Convert.ToString(key.GetValue("DeskHub", "")));
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable) key.SetValue("DeskHub", string.Format("\"{0}\" --minimized", Application.ExecutablePath));
                    else key.DeleteValue("DeskHub", false);
                }
            }
            catch { }
        }

        public string ProbeEspDevice()
        {
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                var resp = _http.GetAsync(Config.espUrl + "/ping").GetAwaiter().GetResult();
                sw.Stop();
                if (!resp.IsSuccessStatusCode) { DetectedOnline = false; DetectedDeviceInfo = "Erro HTTP " + (int)resp.StatusCode; return DetectedDeviceInfo; }
                var d = _json.Deserialize<Dictionary<string, object>>(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                string dev = (d != null && d.ContainsKey("device")) ? Convert.ToString(d["device"]) : "deskhub";
                string ver = (d != null && d.ContainsKey("version")) ? Convert.ToString(d["version"]) : "?";
                string res = (d != null && d.ContainsKey("res")) ? Convert.ToString(d["res"]) : "160x128";
                string ssid = (d != null && d.ContainsKey("ssid")) ? Convert.ToString(d["ssid"]) : "";

                if (dev.IndexOf("circle", StringComparison.OrdinalIgnoreCase) >= 0 || dev.IndexOf("round", StringComparison.OrdinalIgnoreCase) >= 0 || res == "240x240")
                    DetectedModelLabel = "DeskHub Circle (1.28\")";
                else if (dev.IndexOf("touch", StringComparison.OrdinalIgnoreCase) >= 0 || dev.IndexOf("v3", StringComparison.OrdinalIgnoreCase) >= 0 || res == "320x240")
                    DetectedModelLabel = "DeskHub Pro Touch (2.4\")";
                else
                    DetectedModelLabel = "DeskHub Mini (1.8\")";

                if (res.IndexOf("320", StringComparison.OrdinalIgnoreCase) >= 0 || res.IndexOf("240", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    DetectedCoverSize = 100; DetectedAvatarW = 200; DetectedAvatarH = 48;
                }
                else
                {
                    DetectedCoverSize = 82; DetectedAvatarW = 152; DetectedAvatarH = 38;
                }
                DetectedOnline = true; DetectedVersion = ver; DetectedRes = res; DetectedSsid = ssid; DetectedPingMs = sw.ElapsedMilliseconds;
                DetectedDeviceInfo = string.Format("Online · {0} v{1} ({2}) · {3}ms", DetectedModelLabel, ver, res, sw.ElapsedMilliseconds);
                return DetectedDeviceInfo;
            }
            catch { DetectedOnline = false; DetectedDeviceInfo = "ESP offline ou IP incorreto"; return DetectedDeviceInfo; }
        }

        public string DiscoverEspOnLan()
        {
            string foundUrl = null;
            using (var scanHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(550) })
            {
                // 1. Tenta hostnames mDNS rapidos
                string[] hosts = new string[] { Config.espUrl, "http://deskhub.local", "http://deskhub-touch.local", "http://deskhub-circle.local", "http://ytm-display.local" };
                foreach (var h in hosts)
                {
                    if (string.IsNullOrEmpty(h)) continue;
                    try
                    {
                        var r = scanHttp.GetAsync(h.TrimEnd('/') + "/ping").GetAwaiter().GetResult();
                        if (r.IsSuccessStatusCode)
                        {
                            string body = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                            if (body.Contains("deskhub")) { foundUrl = h.TrimEnd('/'); break; }
                        }
                    }
                    catch { }
                }

                // 2. Varredura paralela na sub-rede local /24
                if (foundUrl == null)
                {
                    string prefix = null;
                    try
                    {
                        foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                        {
                            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                            {
                                string s = ip.ToString();
                                if (s.StartsWith("192.168.") || s.StartsWith("10.") || s.StartsWith("172."))
                                {
                                    int lastDot = s.LastIndexOf('.');
                                    if (lastDot > 0) { prefix = s.Substring(0, lastDot + 1); break; }
                                }
                            }
                        }
                    }
                    catch { }

                    if (prefix != null)
                    {
                        object lockObj = new object();
                        var tasks = new List<Task>();
                        for (int i = 1; i <= 254; i++)
                        {
                            string cand = "http://" + prefix + i;
                            tasks.Add(Task.Run(delegate
                            {
                                if (foundUrl != null) return;
                                try
                                {
                                    var r = scanHttp.GetAsync(cand + "/ping").GetAwaiter().GetResult();
                                    if (r.IsSuccessStatusCode)
                                    {
                                        string body = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                                        if (body.Contains("deskhub")) lock (lockObj) { if (foundUrl == null) foundUrl = cand; }
                                    }
                                }
                                catch { }
                            }));
                        }
                        try { Task.WaitAll(tasks.ToArray(), 3200); } catch { }
                    }
                }
            }

            if (foundUrl != null)
            {
                Config.espUrl = foundUrl;
                SaveConfig();
                return ProbeEspDevice();
            }
            return "Nenhum DeskHub encontrado na rede local.";
        }

        public void FireWifiPortal() { Task.Run(delegate { try { _http.PostAsync(Config.espUrl + "/wifi/portal", null).GetAwaiter().GetResult(); } catch { } }); }

        public void FireView(string mode) { Task.Run(delegate { try { _http.PostAsync(Config.espUrl + "/view?mode=" + mode, null).GetAwaiter().GetResult(); } catch { } }); }
        public void FireCat(string action) { Task.Run(delegate { try { _http.PostAsync(Config.espUrl + "/cat?action=" + action, null).GetAwaiter().GetResult(); } catch { } }); }
        public void FirePomodoro(string action) { Task.Run(delegate { try { _http.PostAsync(Config.espUrl + "/pomodoro?action=" + action, null).GetAwaiter().GetResult(); } catch { } }); }

        private string PostEspJson(string path, Dictionary<string, object> obj)
        {
            try
            {
                var content = new StringContent(_json.Serialize(obj), Encoding.UTF8, "application/json");
                var resp = _http.PostAsync(Config.espUrl + path, content).GetAwaiter().GetResult();
                if (resp.IsSuccessStatusCode)
                {
                    string txt = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    ProcessResponseCommands(txt);
                    return txt;
                }
            }
            catch { }
            return null;
        }

        private void SendEspCover(byte[] rgb565, int w, int h, string hash)
        {
            if (rgb565 == null || rgb565.Length == 0) return;
            try
            {
                using (var mp = new MultipartFormDataContent())
                {
                    var bc = new ByteArrayContent(rgb565);
                    bc.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
                    mp.Add(bc, "cover", "cover.rgb565");
                    _http.PostAsync(string.Format("{0}/cover?w={1}&h={2}&hash={3}", Config.espUrl, w, h, hash), mp).GetAwaiter().GetResult();
                }
            }
            catch { }
        }

        private void ProcessResponseCommands(string jsonTxt)
        {
            if (!Config.enableTouchCommands || string.IsNullOrEmpty(jsonTxt) || jsonTxt.IndexOf("commands") < 0) return;
            try
            {
                var obj = _json.Deserialize<Dictionary<string, object>>(jsonTxt);
                var cmds = (obj != null && obj.ContainsKey("commands")) ? obj["commands"] as ArrayList : null;
                if (cmds == null) return;
                foreach (object c in cmds)
                {
                    string cmd = Convert.ToString(c);
                    if (cmd == "media_playpause" || cmd == "media_next" || cmd == "media_prev")
                    {
                        bool handled = _spotifyWasActive && SpotifyApi.ControlPlayback(Config, SaveConfig, cmd, _spotifyIsPlaying);
                        if (!handled)
                        {
                            if (cmd == "media_playpause") HotkeyWindow.TapKey(0xB3);
                            else if (cmd == "media_next") HotkeyWindow.TapKey(0xB0);
                            else if (cmd == "media_prev") HotkeyWindow.TapKey(0xB1);
                        }
                    }
                    else if (cmd == "discord_mute") { if (!DiscordRpc.ToggleVoice(Config, SaveConfig, true)) HotkeyWindow.SendCtrlShiftKey(0x4D); }
                    else if (cmd == "discord_deafen") { if (!DiscordRpc.ToggleVoice(Config, SaveConfig, false)) HotkeyWindow.SendCtrlShiftKey(0x44); }
                }
            }
            catch { }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            int tc = ++_tickCount;
            Task.Run(delegate
            {
                try
                {
                    if (Config.enableTouchCommands) PollTouchCommands();
                    if (Config.enableVolumeHud) PollMasterVolume();
                    if (tc % 4 == 0)
                    {
                        if (Config.enableSysStats) PollSysStats();
                        if (Config.enableNotifications) PollToasts();
                        if (Config.enableSpotifyApi) PollSpotifyApi();
                    }
                    if (tc % 8 == 2)
                    {
                        if (Config.enableActivity) PollActivity();
                    }
                    if (tc % 120 == 1) ProbeEspDevice();
                }
                catch { }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }

        private void PollTouchCommands()
        {
            try
            {
                var resp = _http.GetAsync(Config.espUrl + "/commands").GetAwaiter().GetResult();
                if (resp.IsSuccessStatusCode) ProcessResponseCommands(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
            catch { }
        }

        private void PollMasterVolume()
        {
            int vol; bool mut;
            if (!WindowsVolumeReader.TryGetMasterVolume(out vol, out mut)) return;
            if (_lastVolLevel >= 0 && (Math.Abs(vol - _lastVolLevel) >= 2 || mut != _lastVolMuted))
            {
                var obj = new Dictionary<string, object>();
                obj["level"] = vol;
                obj["muted"] = mut;
                PostEspJson("/volume", obj);
            }
            _lastVolLevel = vol;
            _lastVolMuted = mut;
        }

        private void PollSpotifyApi()
        {
            var sp = SpotifyApi.PollCurrentlyPlaying(Config, SaveConfig, DetectedCoverSize);
            if (sp != null && sp.Active && sp.Playing)
            {
                _spotifyWasActive = true;
                _spotifyIsPlaying = sp.Playing;
                var obj = new Dictionary<string, object>();
                obj["source"] = "spotify";
                obj["active"] = true;
                obj["playing"] = sp.Playing;
                obj["title"] = sp.Title;
                obj["artist"] = sp.Artist;
                obj["titleAscii"] = ToAsciiSafe(sp.Title);
                obj["artistAscii"] = ToAsciiSafe(sp.Artist);
                obj["lyricLine"] = sp.LyricCurrent;
                obj["lyricNext"] = sp.LyricNext;
                obj["position"] = sp.PositionSec;
                obj["duration"] = sp.DurationSec;
                obj["coverHash"] = sp.CoverHash;
                obj["coverSize"] = DetectedCoverSize;
                obj["displayMode"] = string.IsNullOrEmpty(Config.musicDisplayMode) ? "full" : Config.musicDisplayMode;

                string respTxt = PostEspJson("/track", obj);
                if (!string.IsNullOrEmpty(respTxt) && sp.CoverRgb565 != null)
                {
                    try
                    {
                        var r = _json.Deserialize<Dictionary<string, object>>(respTxt);
                        if (r != null && r.ContainsKey("needCover") && Convert.ToBoolean(r["needCover"]))
                            SendEspCover(sp.CoverRgb565, DetectedCoverSize, DetectedCoverSize, sp.CoverHash);
                    }
                    catch { }
                }
            }
            else if (_spotifyWasActive)
            {
                // Spotify pausou ou fechou: envia inactive UMA vez para liberar p/ YTM, Discord ou Jogo!
                _spotifyWasActive = false;
                _spotifyIsPlaying = false;
                var off = new Dictionary<string, object>();
                off["source"] = "spotify"; off["active"] = false; off["playing"] = false;
                off["displayMode"] = string.IsNullOrEmpty(Config.musicDisplayMode) ? "full" : Config.musicDisplayMode;
                PostEspJson("/track", off);
            }
        }

        private void PollSysStats()
        {
            try
            {
                int cpu = (int)Math.Round(_cpuCounter.NextValue());
                double tot = _compInfo.TotalPhysicalMemory, avail = _compInfo.AvailablePhysicalMemory;
                int ram = (tot > 0) ? (int)Math.Round(((tot - avail) / tot) * 100.0) : 0;
                int gpu = 0, gpuTemp = 0;
                if (_hasNvidiaSmi)
                {
                    string smi = RunProcessCapture("nvidia-smi", "--query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits", 1500);
                    if (!string.IsNullOrEmpty(smi))
                    {
                        Match m = Regex.Match(smi, @"(\d+)\s*,\s*(\d+)");
                        if (m.Success) { gpu = int.Parse(m.Groups[1].Value); gpuTemp = int.Parse(m.Groups[2].Value); }
                    }
                }
                LastCpu = Math.Max(0, Math.Min(100, cpu));
                LastRam = Math.Max(0, Math.Min(100, ram));
                LastGpu = Math.Max(0, Math.Min(100, gpu));
                LastGpuTemp = gpuTemp;
                var obj = new Dictionary<string, object>();
                obj["cpu"] = LastCpu;
                obj["ram"] = LastRam;
                obj["gpu"] = LastGpu;
                obj["gpuTemp"] = LastGpuTemp;
                PostEspJson("/sysstats", obj);
            }
            catch { }
        }

        private void PollActivity()
        {
            var dc = DiscordRpc.PollCall(Config, SaveConfig, DetectedAvatarW, DetectedAvatarH);
            bool hasDc = (dc != null && dc.Active);
            bool hasGm = PollGameState();
            if (!hasDc && !hasGm && !_lastHadDiscord && !_lastHadGame) return;

            var dMap = new Dictionary<string, object>();
            if (hasDc)
            {
                dMap["active"] = true; dMap["channel"] = dc.Channel; dMap["server"] = dc.Server;
                dMap["muted"] = dc.Muted; dMap["deafened"] = dc.Deafened; dMap["cam"] = dc.Cam;
                dMap["elapsed"] = dc.Elapsed; dMap["memberCount"] = dc.MemberCount; dMap["membersText"] = dc.MembersText;
                dMap["avatarHash"] = dc.AvatarHash; dMap["avatarW"] = dc.AvatarW; dMap["avatarH"] = dc.AvatarH;
            }
            else dMap["active"] = false;

            var gMap = new Dictionary<string, object>();
            if (hasGm)
            {
                SteamGameExtra stEx = (_currentSteamAppId > 0) ? SteamApi.GetExtraForApp(Config, _currentSteamAppId) : null;
                gMap["active"] = true;
                gMap["title"] = ToAsciiSafe(_gameTitle);
                gMap["platform"] = ToAsciiSafe(_gamePlatform);
                gMap["elapsed"] = (int)(DateTime.UtcNow - _gameStart).TotalSeconds;
                gMap["coverHash"] = (_gameRgb565 != null) ? _gameHash : "";
                gMap["coverSize"] = DetectedCoverSize;
                gMap["totalHours"] = (stEx != null) ? stEx.TotalHours : 0;
                gMap["achUnlocked"] = (stEx != null) ? stEx.AchUnlocked : 0;
                gMap["achTotal"] = (stEx != null) ? stEx.AchTotal : 0;
            }
            else gMap["active"] = false;

            var payload = new Dictionary<string, object>();
            payload["discord"] = dMap; payload["game"] = gMap;

            string respTxt = PostEspJson("/activity", payload);
            _lastHadDiscord = hasDc; _lastHadGame = hasGm;

            if (!string.IsNullOrEmpty(respTxt))
            {
                try
                {
                    var r = _json.Deserialize<Dictionary<string, object>>(respTxt);
                    if (hasDc && dc.AvatarRgb565 != null && r.ContainsKey("needDiscordAvatars") && Convert.ToBoolean(r["needDiscordAvatars"]))
                        SendEspCover(dc.AvatarRgb565, dc.AvatarW, dc.AvatarH, dc.AvatarHash);
                    else if (hasGm && _gameRgb565 != null && r.ContainsKey("needCover") && Convert.ToBoolean(r["needCover"]))
                        SendEspCover(_gameRgb565, DetectedCoverSize, DetectedCoverSize, _gameHash);
                }
                catch { }
            }
        }

        private bool PollGameState()
        {
            _currentSteamAppId = 0;
            try
            {
                using (var rk = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", false))
                {
                    if (rk != null)
                    {
                        int appId = Convert.ToInt32(rk.GetValue("RunningAppID", 0));
                        if (appId > 0)
                        {
                            _currentSteamAppId = appId;
                            string key = "steam_" + appId + "_" + DetectedCoverSize;
                            if (_gameKey != key)
                            {
                                string steamPath = Convert.ToString(rk.GetValue("SteamPath", "")).Replace('/', '\\');
                                _gameTitle = GetSteamGameName(appId, steamPath);
                                _gamePlatform = "Steam"; _gameHash = "steam_" + appId;
                                _gameRgb565 = LoadSteamCover(appId, steamPath, DetectedCoverSize);
                                _gameStart = DateTime.UtcNow; _gameKey = key;
                            }
                            return true;
                        }
                    }
                }
            }
            catch { }

            try
            {
                Process[] all = Process.GetProcesses();
                for (int i = 0; i < KnownPcGames.GetLength(0); i++)
                {
                    string procName = KnownPcGames[i, 0];
                    foreach (Process p in all)
                    {
                        if (string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase))
                        {
                            string clean = Regex.Replace(procName.ToLower(), "[^a-z0-9]", "");
                            string key = "game_" + clean + "_" + DetectedCoverSize;
                            if (_gameKey != key)
                            {
                                _gameTitle = KnownPcGames[i, 1]; _gamePlatform = KnownPcGames[i, 2]; _gameHash = "game_" + clean;
                                string exePath = ""; try { exePath = p.MainModule.FileName; } catch { }
                                _gameRgb565 = ExtractExeIconRgb565(exePath, DetectedCoverSize);
                                _gameStart = DateTime.UtcNow; _gameKey = key;
                            }
                            return true;
                        }
                    }
                }
            }
            catch { }
            _gameKey = ""; return false;
        }

        private string GetSteamGameName(int appId, string steamPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(steamPath))
                {
                    var libs = new List<string> { steamPath };
                    string vdf = Path.Combine(steamPath, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf))
                        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                            libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                    foreach (string lib in libs)
                    {
                        string acf = Path.Combine(lib, string.Format(@"steamapps\appmanifest_{0}.acf", appId));
                        if (File.Exists(acf))
                        {
                            Match nm = Regex.Match(File.ReadAllText(acf, Encoding.UTF8), "\"name\"\\s+\"([^\"]+)\"");
                            if (nm.Success) return nm.Groups[1].Value;
                        }
                    }
                }
            }
            catch { }
            return "Steam Game #" + appId;
        }

        private byte[] LoadSteamCover(int appId, string steamPath, int size)
        {
            if (!string.IsNullOrEmpty(steamPath))
            {
                string cacheDir = Path.Combine(steamPath, @"appcache\librarycache");
                string[] files = new string[] { Path.Combine(cacheDir, appId + "_library_600x900.jpg"), Path.Combine(cacheDir, appId + "_header.jpg"), Path.Combine(cacheDir, appId + @"\library_600x900.jpg") };
                foreach (string f in files)
                {
                    if (File.Exists(f))
                    {
                        try { using (var ms = new MemoryStream(File.ReadAllBytes(f))) using (var bmp = new Bitmap(ms)) return ResizeCropToRgb565(bmp, size, false); } catch { }
                    }
                }
            }
            string[] urls = new string[] { string.Format("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{0}/library_600x900.jpg", appId), string.Format("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{0}/header.jpg", appId) };
            using (var dl = new HttpClient())
            {
                dl.Timeout = TimeSpan.FromSeconds(4);
                foreach (string u in urls)
                {
                    try { byte[] data = dl.GetByteArrayAsync(u).GetAwaiter().GetResult(); if (data != null && data.Length > 100) using (var ms = new MemoryStream(data)) using (var bmp = new Bitmap(ms)) return ResizeCropToRgb565(bmp, size, false); } catch { }
                }
            }
            return null;
        }

        private byte[] ExtractExeIconRgb565(string exePath, int size)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;
            try { using (Icon ico = Icon.ExtractAssociatedIcon(exePath)) { if (ico == null) return null; using (Bitmap bmp = ico.ToBitmap()) return ResizeCropToRgb565(bmp, size, true); } } catch { return null; }
        }

        public static byte[] ResizeCropToRgb565(Bitmap src, int size, bool padMode)
        {
            using (var dst = new Bitmap(size, size, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.SmoothingMode = SmoothingMode.HighQuality;
                    if (padMode) { g.Clear(Color.FromArgb(14, 20, 32)); int pad = size / 7; g.DrawImage(src, new Rectangle(pad, pad, size - pad * 2, size - pad * 2)); }
                    else { g.Clear(Color.Black); int minDim = Math.Min(src.Width, src.Height); g.DrawImage(src, new Rectangle(0, 0, size, size), new Rectangle((src.Width - minDim) / 2, (src.Height - minDim) / 2, minDim, minDim), GraphicsUnit.Pixel); }
                }
                return BitmapToRgb565Raw(dst);
            }
        }

        public static byte[] BitmapToRgb565Raw(Bitmap bmp)
        {
            byte[] outBytes = new byte[bmp.Width * bmp.Height * 2]; int idx = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    int rgb = ((c.R & 0xF8) << 8) | ((c.G & 0xFC) << 3) | (c.B >> 3);
                    outBytes[idx++] = (byte)((rgb >> 8) & 0xFF); outBytes[idx++] = (byte)(rgb & 0xFF);
                }
            return outBytes;
        }

        private void InitToastCursor()
        {
            if (string.IsNullOrEmpty(_pythonExe) || !File.Exists(_toastPy)) return;
            try { string raw = RunProcessCapture(_pythonExe, string.Format("\"{0}\" 0", _toastPy), 2000); if (!string.IsNullOrEmpty(raw)) { var d = _json.Deserialize<Dictionary<string, object>>(raw); if (d != null && d.ContainsKey("latestTime")) _lastToastTime = Convert.ToInt64(d["latestTime"]); } } catch { }
        }

        private void PollToasts()
        {
            if (string.IsNullOrEmpty(_pythonExe) || !File.Exists(_toastPy)) return;
            try
            {
                string raw = RunProcessCapture(_pythonExe, string.Format("\"{0}\" {1}", _toastPy, _lastToastTime), 2000);
                if (string.IsNullOrEmpty(raw) || raw.Trim() == "[]") return;
                var list = _json.Deserialize<ArrayList>(raw); if (list == null) return;
                foreach (object item in list)
                {
                    var d = item as Dictionary<string, object>; if (d == null) continue;
                    long arr = d.ContainsKey("arrivalTime") ? Convert.ToInt64(d["arrivalTime"]) : 0; if (arr > _lastToastTime) _lastToastTime = arr;
                    string appId = (d.ContainsKey("appId") ? Convert.ToString(d["appId"]) : "").ToLower();
                    bool ignored = false; foreach (string ig in Config.ignoreApps) if (!string.IsNullOrEmpty(ig) && appId.Contains(ig.ToLower())) { ignored = true; break; }
                    if (ignored) continue;
                    string key = "windows", name = "Windows";
                    if (appId.Contains("discord") || appId.Contains("vesktop")) { key = "discord"; name = "Discord"; }
                    else if (appId.Contains("steam")) { key = "steam"; name = "Steam"; }
                    else if (appId.Contains("whatsapp")) { key = "whatsapp"; name = "WhatsApp"; }
                    var nObj = new Dictionary<string, object>();
                    nObj["app"] = key; nObj["appName"] = name;
                    nObj["title"] = ToAsciiSafe(d.ContainsKey("title") ? Convert.ToString(d["title"]) : "");
                    nObj["body"] = ToAsciiSafe(d.ContainsKey("body") ? Convert.ToString(d["body"]) : "");
                    nObj["durationMs"] = Config.notifyDurationMs;
                    PostEspJson("/notify", nObj);
                }
            }
            catch { }
        }

        public static bool IsCapabilityActive(string capName, string filter)
        {
            string[] roots = new string[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + capName + @"\NonPackaged", @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + capName };
            foreach (string r in roots)
            {
                try
                {
                    using (var rk = Registry.CurrentUser.OpenSubKey(r, false))
                    {
                        if (rk == null) continue;
                        foreach (string sub in rk.GetSubKeyNames())
                        {
                            if (sub.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            using (var sk = rk.OpenSubKey(sub, false))
                            {
                                if (sk == null) continue;
                                if (Convert.ToInt64(sk.GetValue("LastUsedTimeStart", 0L)) > 0 && Convert.ToInt64(sk.GetValue("LastUsedTimeStop", 0L)) == 0) return true;
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }

        public static string ToAsciiSafe(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char ch in text.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    if (ch >= 32 && ch <= 126) sb.Append(ch);
                    else if (ch == '\u2013' || ch == '\u2014') sb.Append('-');
                    else if (ch == '\u2018' || ch == '\u2019') sb.Append('\'');
                }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static string FindInPath(string exe)
        {
            foreach (string p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string full = Path.Combine(p.Trim(), exe); if (File.Exists(full)) return full; } catch { }
            }
            return null;
        }

        private static string LocatePython()
        {
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Arduino15\packages\esp8266\tools\python3\3.7.2-post1\python3.exe");
            if (File.Exists(local)) return local;
            string p1 = FindInPath("python.exe");
            return (p1 != null && p1.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0) ? p1 : null;
        }

        private static string RunProcessCapture(string exe, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(timeoutMs); return o; }
            }
            catch { return null; }
        }

        public void ExitApp()
        {
            _timer.Stop();
            for (int i = 1; i <= 5; i++) HotkeyWindow.UnregisterHotKey(_hkWin.Handle, i);
            _hkWin.Dispose(); _tray.Visible = false; _tray.Dispose();
            DiscordRpc.Dispose(); _http.Dispose();
            if (_configForm != null && !_configForm.IsDisposed) _configForm.Close();
            ExitThread();
        }
    }

    // ======================== Componentes Visuais Studio (GDI+ Anti-Alias) ========================
    internal class StudioCard : Panel
    {
        public Color BorderColor = Color.FromArgb(40, 48, 68);
        public int Radius = 10;
        public StudioCard() { DoubleBuffered = true; BackColor = Color.FromArgb(22, 26, 37); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(BorderColor, 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    internal class LiveGaugeCard : Panel
    {
        public string Title = "CPU";
        public int Percent = 0;
        public string RightBadge = "";
        public Color Accent = Color.FromArgb(0, 200, 255);
        public LiveGaugeCard() { DoubleBuffered = true; BackColor = Color.FromArgb(22, 26, 37); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color barCol = (Percent >= 85) ? Color.FromArgb(255, 65, 90) : ((Percent >= 60) ? Color.FromArgb(245, 180, 40) : Accent);
            using (var pen = new Pen(Color.FromArgb(42, 50, 72), 1f)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            using (var fT = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var brM = new SolidBrush(Color.FromArgb(148, 160, 184)))
                g.DrawString(Title, fT, brM, 12, 10);
            if (!string.IsNullOrEmpty(RightBadge))
            {
                using (var fB = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (var brB = new SolidBrush(Color.FromArgb(255, 200, 70)))
                {
                    SizeF sz = g.MeasureString(RightBadge, fB);
                    g.DrawString(RightBadge, fB, brB, Width - sz.Width - 10, 10);
                }
            }
            string pctText = Percent + "%";
            using (var fV = new Font("Segoe UI", 17f, FontStyle.Bold))
            using (var brV = new SolidBrush(Color.White))
                g.DrawString(pctText, fV, brV, 11, 28);
            int bx = 12, by = Height - 18, bw = Width - 24, bh = 7;
            using (var brBg = new SolidBrush(Color.FromArgb(38, 45, 62))) g.FillRectangle(brBg, bx, by, bw, bh);
            int fw = Math.Max(0, Math.Min(bw, (int)Math.Round(bw * (Percent / 100.0))));
            if (fw > 0) using (var brFill = new SolidBrush(barCol)) g.FillRectangle(brFill, bx, by, fw, bh);
        }
    }

    // ======================== Janela Comercial Sidebar Studio UI (DeskHub Studio v2.8.0) ========================
    public class ConfigForm : Form
    {
        private readonly DeskHubContext _ctx;
        private TextBox _txtIp, _txtSpId, _txtDcId, _txtDcSecret, _txtSteamKey, _txtSteamId;
        private ComboBox _cmbMusicMode;
        private Label _lblEspStatus, _lblSpStatus, _lblDcStatus, _lblSteamStatus;
        private Label _lblSideStatus, _lblSideModel, _lblHwTitle, _lblHwSub, _lblFooterToast;
        private Panel _sideDot;
        private CheckBox _chkAutoStart, _chkNotif, _chkSys, _chkAct, _chkTouch, _chkVol, _chkSpEnable;
        private LiveGaugeCard _gCpu, _gRam, _gGpu;
        private System.Windows.Forms.Timer _uiTimer;

        private readonly Panel[] _pages = new Panel[6];
        private readonly Button[] _navBtns = new Button[6];
        private readonly Panel[] _navPills = new Panel[6];
        private int _activePage = 0;

        private readonly Color BG      = Color.FromArgb(14, 17, 24);
        private readonly Color SIDE    = Color.FromArgb(10, 13, 19);
        private readonly Color CARD    = Color.FromArgb(22, 26, 37);
        private readonly Color INPUT   = Color.FromArgb(13, 16, 23);
        private readonly Color BORDER  = Color.FromArgb(42, 50, 70);
        private readonly Color CYAN    = Color.FromArgb(0, 200, 255);
        private readonly Color DISCORD = Color.FromArgb(88, 101, 242);
        private readonly Color STEAM   = Color.FromArgb(27, 152, 224);
        private readonly Color GREEN   = Color.FromArgb(30, 215, 96);
        private readonly Color MUTED   = Color.FromArgb(146, 158, 182);

        public ConfigForm(DeskHubContext ctx)
        {
            _ctx = ctx;
            DoubleBuffered = true;
            Text = "DeskHub Studio v2.8 — Central de Controle (Mini · Pro Touch · Circle)";
            Icon = DeskHubContext.CreateAppIcon();
            ClientSize = new Size(760, 540);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BG; ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            };

            BuildUI();
            RefreshFromState();
            SwitchPage(0);

            _uiTimer = new System.Windows.Forms.Timer { Interval = 900 };
            _uiTimer.Tick += delegate { if (Visible) UpdateLiveTelemetryUi(); };
            _uiTimer.Start();
        }

        private StudioCard MakeCard(Control parent, int x, int y, int w, int h, string title, Color titleCol)
        {
            var p = new StudioCard { Left = x, Top = y, Width = w, Height = h, BackColor = CARD, BorderColor = BORDER };
            if (!string.IsNullOrEmpty(title))
                p.Controls.Add(new Label { Text = title, Left = 14, Top = 10, Width = w - 28, Height = 18, ForeColor = titleCol, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) });
            parent.Controls.Add(p);
            return p;
        }

        private Button MakeBtn(string text, int x, int y, int w, int h, Color bg, Color fg, EventHandler onClick)
        {
            var b = new Button { Text = text, Left = x, Top = y, Width = w, Height = h, BackColor = bg, ForeColor = fg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = (bg == CARD || bg == INPUT || bg == BG) ? BORDER : bg;
            b.Click += onClick;
            return b;
        }

        private void ShowToast(string msg, Color col)
        {
            _lblFooterToast.Text = msg;
            _lblFooterToast.ForeColor = col;
        }

        private void SwitchPage(int idx)
        {
            _activePage = idx;
            for (int i = 0; i < _pages.Length; i++)
            {
                bool on = (i == idx);
                _pages[i].Visible = on;
                _navBtns[i].BackColor = on ? Color.FromArgb(22, 28, 42) : SIDE;
                _navBtns[i].ForeColor = on ? Color.White : MUTED;
                _navPills[i].Visible = on;
            }
        }

        private void BuildUI()
        {
            // ==================== SIDEBAR ESQUERDA (182px) ====================
            var side = new Panel { Left = 0, Top = 0, Width = 182, Height = 540, BackColor = SIDE };
            side.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(30, 36, 52), 1f))
                    e.Graphics.DrawLine(pen, 181, 0, 181, 540);
            };
            Controls.Add(side);

            // Logo vetorial GDI+ no topo da sidebar
            var logoBox = new Panel { Left = 14, Top = 16, Width = 38, Height = 38, BackColor = SIDE };
            logoBox.Paint += delegate(object s, PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new LinearGradientBrush(new Rectangle(2, 2, 34, 34), CYAN, Color.FromArgb(255, 46, 76), 45f))
                using (var pen = new Pen(br, 2.8f))
                    g.DrawEllipse(pen, 3, 3, 31, 31);
                Point[] tri = new Point[] { new Point(15, 11), new Point(15, 26), new Point(27, 18) };
                g.FillPolygon(Brushes.White, tri);
            };
            side.Controls.Add(logoBox);
            side.Controls.Add(new Label { Text = "DeskHub", Left = 58, Top = 16, Width = 114, Height = 22, Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = Color.White });
            side.Controls.Add(new Label { Text = "STUDIO  v2.8", Left = 60, Top = 39, Width = 110, Height = 16, Font = new Font("Segoe UI", 7.8f, FontStyle.Bold), ForeColor = CYAN });

            string[] navLabels = new string[] {
                "  Dashboard", "  Display & Wi-Fi", "  Spotify API",
                "  Discord RPC", "  Steam API", "  Sistema"
            };
            for (int i = 0; i < 6; i++)
            {
                int pageIdx = i;
                int y = 76 + i * 42;
                var pill = new Panel { Left = 0, Top = y + 7, Width = 4, Height = 24, BackColor = CYAN, Visible = false };
                side.Controls.Add(pill);
                _navPills[i] = pill;

                var btn = new Button
                {
                    Text = navLabels[i], Left = 8, Top = y, Width = 166, Height = 38,
                    TextAlign = ContentAlignment.MiddleLeft, FlatStyle = FlatStyle.Flat,
                    BackColor = SIDE, ForeColor = MUTED, Cursor = Cursors.Hand,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
                };
                btn.FlatAppearance.BorderSize = 0;
                btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(18, 23, 34);
                btn.Click += delegate { SwitchPage(pageIdx); };
                side.Controls.Add(btn);
                _navBtns[i] = btn;
            }

            // Card de status no rodape da Sidebar
            var sideCard = new StudioCard { Left = 10, Top = 456, Width = 162, Height = 72, BackColor = Color.FromArgb(16, 20, 30), BorderColor = Color.FromArgb(34, 42, 60) };
            _sideDot = new Panel { Left = 10, Top = 14, Width = 10, Height = 10, BackColor = Color.Orange };
            _sideDot.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(sideCard.BackColor);
                using (var br = new SolidBrush(_sideDot.BackColor)) e.Graphics.FillEllipse(br, 1, 1, 8, 8);
            };
            sideCard.Controls.Add(_sideDot);
            _lblSideStatus = new Label { Text = "Conectando...", Left = 24, Top = 11, Width = 132, Height = 17, ForeColor = Color.White, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
            _lblSideModel  = new Label { Text = "Mini · Pro · Circle", Left = 10, Top = 32, Width = 144, Height = 32, ForeColor = MUTED, Font = new Font("Segoe UI", 7.8f) };
            sideCard.Controls.Add(_lblSideStatus);
            sideCard.Controls.Add(_lblSideModel);
            side.Controls.Add(sideCard);

            // ==================== AREA DE CONTEUDO (x=182..760, y=0..486) ====================
            for (int i = 0; i < 6; i++)
            {
                _pages[i] = new Panel { Left = 182, Top = 0, Width = 578, Height = 486, BackColor = BG, Visible = false };
                Controls.Add(_pages[i]);
            }

            // -------------------- PAGINA 0: DASHBOARD --------------------
            var p0 = _pages[0];
            p0.Controls.Add(new Label { Text = "Dashboard Ao Vivo", Left = 18, Top = 14, Width = 340, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });

            var cHw = MakeCard(p0, 18, 48, 542, 92, "DISPLAY CONECTADO", CYAN);
            _lblHwTitle = new Label { Text = "Detectando DeskHub na rede...", Left = 14, Top = 30, Width = 310, Height = 22, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Color.White };
            _lblHwSub   = new Label { Text = "IP: —   ·   Wi-Fi: —", Left = 14, Top = 54, Width = 330, Height = 20, ForeColor = MUTED, Font = new Font("Segoe UI", 8.5f) };
            cHw.Controls.Add(_lblHwTitle);
            cHw.Controls.Add(_lblHwSub);
            cHw.Controls.Add(MakeBtn("Testar", 342, 26, 92, 28, CYAN, Color.Black, delegate
            {
                SaveFields(); _ctx.SaveConfig(); ShowToast("Testando conexao...", CYAN);
                Task.Run(delegate { string r = _ctx.ProbeEspDevice(); BeginInvoke(new Action(delegate { UpdateLiveTelemetryUi(); ShowToast(r, _ctx.DetectedOnline ? GREEN : Color.Salmon); })); });
            }));
            cHw.Controls.Add(MakeBtn("Wi-Fi ESP", 440, 26, 90, 28, INPUT, GREEN, delegate
            {
                SaveFields(); _ctx.SaveConfig();
                try { Process.Start(_ctx.Config.espUrl + "/wifi"); } catch { }
            }));
            cHw.Controls.Add(MakeBtn("Auto-Descobrir na Rede", 342, 58, 188, 24, INPUT, CYAN, delegate
            {
                ShowToast("Escaneando rede local...", CYAN);
                Task.Run(delegate
                {
                    string r = _ctx.DiscoverEspOnLan();
                    BeginInvoke(new Action(delegate { _txtIp.Text = _ctx.Config.espUrl; UpdateLiveTelemetryUi(); ShowToast(r, _ctx.DetectedOnline ? GREEN : Color.Salmon); }));
                });
            }));

            // 3 Gauges ao vivo (CPU / RAM / GPU)
            _gCpu = new LiveGaugeCard { Left = 18,  Top = 152, Width = 174, Height = 90, Title = "CPU", Accent = CYAN };
            _gRam = new LiveGaugeCard { Left = 202, Top = 152, Width = 174, Height = 90, Title = "MEMORIA RAM", Accent = Color.FromArgb(165, 130, 255) };
            _gGpu = new LiveGaugeCard { Left = 386, Top = 152, Width = 174, Height = 90, Title = "GPU", Accent = GREEN };
            p0.Controls.AddRange(new Control[] { _gCpu, _gRam, _gGpu });

            var cQuick = MakeCard(p0, 18, 254, 542, 114, "CONTROLE RAPIDO DE TELAS & POMODORO", CYAN);
            cQuick.Controls.Add(MakeBtn("Auto (Prior.)", 14, 34, 100, 32, INPUT, CYAN, delegate { _ctx.FireView("auto"); ShowToast("Modo AUTO ativado.", CYAN); }));
            cQuick.Controls.Add(MakeBtn("Proxima Tela", 120, 34, 100, 32, INPUT, Color.White, delegate { _ctx.FireView("next"); }));
            cQuick.Controls.Add(MakeBtn("Monitor PC", 226, 34, 98, 32, INPUT, GREEN, delegate { _ctx.FireView("toggle_sys"); }));
            cQuick.Controls.Add(MakeBtn("Relogio + Gato", 330, 34, 104, 32, INPUT, Color.Gold, delegate { _ctx.FireView("clock"); }));
            cQuick.Controls.Add(MakeBtn("Pomodoro", 440, 34, 88, 32, INPUT, Color.Orange, delegate { _ctx.FireView("pomodoro"); }));

            cQuick.Controls.Add(MakeBtn("Pomo Iniciar / Pausar", 14, 74, 166, 28, INPUT, Color.Orange, delegate { _ctx.FirePomodoro("toggle"); }));
            cQuick.Controls.Add(MakeBtn("Pomo Resetar", 186, 74, 114, 28, INPUT, MUTED, delegate { _ctx.FirePomodoro("reset"); }));
            cQuick.Controls.Add(MakeBtn("Pomo 25m / 5m", 306, 74, 114, 28, INPUT, Color.Gold, delegate { _ctx.FirePomodoro("mode"); }));
            cQuick.Controls.Add(MakeBtn("Galeria SD", 426, 74, 102, 28, INPUT, CYAN, delegate { _ctx.FireView("gallery"); }));

            var cCat = MakeCard(p0, 18, 380, 542, 90, "INTERAGIR COM O GATO (TELA DE DESCANSO)", Color.HotPink);
            cCat.Controls.Add(MakeBtn("Carinho", 14, 38, 82, 34, INPUT, Color.HotPink, delegate { _ctx.FireCat("pet"); }));
            cCat.Controls.Add(MakeBtn("Peixe", 102, 38, 76, 34, INPUT, Color.Gold, delegate { _ctx.FireCat("eat"); }));
            cCat.Controls.Add(MakeBtn("Miau", 184, 38, 76, 34, INPUT, Color.White, delegate { _ctx.FireCat("call"); }));
            cCat.Controls.Add(MakeBtn("Bolinha", 266, 38, 84, 34, INPUT, Color.Salmon, delegate { _ctx.FireCat("play"); }));
            cCat.Controls.Add(MakeBtn("Borboleta", 356, 38, 88, 34, INPUT, CYAN, delegate { _ctx.FireCat("butterfly"); }));
            cCat.Controls.Add(MakeBtn("Dormir", 450, 38, 78, 34, INPUT, Color.FromArgb(160, 170, 255), delegate { _ctx.FireCat("sleep"); }));

            // -------------------- PAGINA 1: DISPLAY & WI-FI --------------------
            var p1 = _pages[1];
            p1.Controls.Add(new Label { Text = "Display & Conexao Wi-Fi", Left = 18, Top = 14, Width = 360, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });

            var cw1 = MakeCard(p1, 18, 48, 542, 166, "CONEXAO E WI-FI SEM CODIGO (MINI / PRO TOUCH / CIRCLE)", CYAN);
            cw1.Controls.Add(new Label { Text = "Endereco IP do DeskHub:", Left = 14, Top = 36, Width = 150, ForeColor = MUTED });
            _txtIp = new TextBox { Left = 168, Top = 33, Width = 248, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cw1.Controls.Add(_txtIp);
            cw1.Controls.Add(MakeBtn("Testar IP", 424, 32, 104, 26, CYAN, Color.Black, delegate
            {
                SaveFields(); _ctx.SaveConfig(); _lblEspStatus.Text = "Testando...";
                Task.Run(delegate { string r = _ctx.ProbeEspDevice(); BeginInvoke(new Action(delegate { _lblEspStatus.Text = r; UpdateLiveTelemetryUi(); })); });
            }));
            _lblEspStatus = new Label { Text = "Aguardando...", Left = 14, Top = 68, Width = 514, Height = 20, ForeColor = GREEN };
            cw1.Controls.Add(_lblEspStatus);

            cw1.Controls.Add(MakeBtn("Auto-Descobrir ESP na Rede", 14, 98, 174, 32, INPUT, CYAN, delegate
            {
                _lblEspStatus.Text = "Procurando DeskHub na rede local...";
                Task.Run(delegate
                {
                    string r = _ctx.DiscoverEspOnLan();
                    BeginInvoke(new Action(delegate { _txtIp.Text = _ctx.Config.espUrl; _lblEspStatus.Text = r; UpdateLiveTelemetryUi(); }));
                });
            }));
            cw1.Controls.Add(MakeBtn("Abrir Painel Wi-Fi (/wifi)", 196, 98, 172, 32, GREEN, Color.Black, delegate
            {
                SaveFields(); _ctx.SaveConfig();
                try { Process.Start(_ctx.Config.espUrl + "/wifi"); } catch { }
            }));
            cw1.Controls.Add(MakeBtn("Ativar Portal Setup AP", 376, 98, 152, 32, INPUT, Color.Orange, delegate
            {
                if (MessageBox.Show("Isso colocara o DeskHub em modo Ponto de Acesso (DeskHub-Setup / 192.168.4.1) para trocar o Wi-Fi pelo celular.\n\nDeseja continuar?", "DeskHub Wi-Fi Portal", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    _ctx.FireWifiPortal();
                    ShowToast("Portal Setup AP solicitado no ESP!", Color.Orange);
                }
            }));
            cw1.Controls.Add(new Label { Text = "Dica: no DeskHub Pro Touch (2.4\") voce tambem pode escolher a rede e digitar a senha direto na tela Touch!", Left = 14, Top = 138, Width = 514, Height = 18, ForeColor = MUTED, Font = new Font("Segoe UI", 8f) });

            var cw2 = MakeCard(p1, 18, 226, 542, 118, "LAYOUT DE MUSICA (SPOTIFY API & YOUTUBE MUSIC)", CYAN);
            cw2.Controls.Add(new Label { Text = "Estilo visual da musica:", Left = 14, Top = 38, Width = 150, ForeColor = MUTED });
            _cmbMusicMode = new ComboBox { Left = 168, Top = 35, Width = 360, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = INPUT, ForeColor = Color.White };
            _cmbMusicMode.Items.AddRange(new object[] {
                "full - 1. Layout completo (capa + titulo + artista)",
                "spin - 2. Spin girando + anel circular de progresso",
                "vinyl - 3. Vinil grafico girando + faixa",
                "art - 4. Capa em destaque + barra minimalista",
                "eq - 5. Equalizador de audio animado",
                "lyrics - 6. Letras sincronizadas (LRCLIB)"
            });
            cw2.Controls.Add(_cmbMusicMode);
            cw2.Controls.Add(new Label { Text = "Dica: no DeskHub Pro Touch, toque na capa da musica para alternar os 6 modos instantaneamente!", Left = 14, Top = 74, Width = 514, Height = 30, ForeColor = MUTED, Font = new Font("Segoe UI", 8.2f) });

            var cw3 = MakeCard(p1, 18, 356, 542, 112, "FUNCOES EXCLUSIVAS DESKHUB PRO TOUCH (2.4\" + SD)", Color.FromArgb(160, 170, 255));
            cw3.Controls.Add(MakeBtn("Abrir Wi-Fi Touch na Tela", 14, 38, 168, 36, INPUT, GREEN, delegate { _ctx.FireView("wifi"); ShowToast("Tela Wi-Fi Touch aberta no ESP!", GREEN); }));
            cw3.Controls.Add(MakeBtn("Galeria de Wallpapers SD", 190, 38, 168, 36, INPUT, CYAN, delegate { _ctx.FireView("gallery"); }));
            cw3.Controls.Add(MakeBtn("Calibrar Touch (2 Cantos)", 366, 38, 162, 36, INPUT, Color.FromArgb(160, 170, 255), delegate { _ctx.FireView("calibrate"); }));
            cw3.Controls.Add(new Label { Text = "Envie imagens 320x240 (.raw) para /wallpapers/ no cartao SD usando Converter_Wallpaper_SD.ps1.", Left = 14, Top = 84, Width = 514, ForeColor = MUTED, Font = new Font("Segoe UI", 8f) });

            // -------------------- PAGINA 2: SPOTIFY API --------------------
            var p2 = _pages[2];
            p2.Controls.Add(new Label { Text = "Spotify Official Web API (PKCE)", Left = 18, Top = 14, Width = 440, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });
            var cs = MakeCard(p2, 18, 48, 542, 420, "CONECTAR SPOTIFY DESKTOP, CELULAR, TV E WEB", GREEN);
            cs.Controls.Add(new Label {
                Text = "Captura a musica tocando em QUALQUER aparelho na sua conta Spotify (PC, Celular, TV),\ncom capa oficial em HD, letras sincronizadas (LRCLIB) e controle remoto pelo Touch!\n\nPasso a passo (30 segundos, sem Client Secret — usa OAuth2 PKCE):\n  1) Clique em 'Abrir Spotify Dashboard' e crie um app gratis ('Create app')\n  2) Em Redirect URIs, adicione exatamente:  http://127.0.0.1:53698/callback\n  3) Marque 'Web API', salve, copie o Client ID abaixo e clique em Autorizar!",
                Left = 14, Top = 36, Width = 514, Height = 134, ForeColor = Color.LightGray, Font = new Font("Segoe UI", 8.8f)
            });
            cs.Controls.Add(MakeBtn("Abrir Spotify Dashboard", 14, 178, 248, 34, GREEN, Color.Black, delegate { Process.Start("https://developer.spotify.com/dashboard"); }));
            cs.Controls.Add(MakeBtn("Copiar Redirect URI", 274, 178, 254, 34, INPUT, CYAN, delegate { Clipboard.SetText(SpotifyApiClient.RedirectUri); _lblSpStatus.Text = "Redirect URI copiada para a area de transferencia!"; _lblSpStatus.ForeColor = CYAN; }));

            cs.Controls.Add(new Label { Text = "Spotify Client ID:", Left = 14, Top = 232, Width = 120, ForeColor = MUTED });
            _txtSpId = new TextBox { Left = 138, Top = 229, Width = 390, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cs.Controls.Add(_txtSpId);

            cs.Controls.Add(MakeBtn("Autorizar Spotify Agora (PKCE)", 138, 272, 260, 38, GREEN, Color.Black, delegate
            {
                SaveFields(); _ctx.SaveConfig();
                _lblSpStatus.Text = "Abrindo navegador para autorizar..."; _lblSpStatus.ForeColor = CYAN;
                Task.Run(delegate
                {
                    bool ok = _ctx.SpotifyApi.AuthorizeInteractive(_ctx.Config, _ctx.SaveConfig);
                    BeginInvoke(new Action(delegate { _lblSpStatus.Text = _ctx.SpotifyApi.LastStatus; _lblSpStatus.ForeColor = ok ? GREEN : Color.Salmon; }));
                });
            }));
            _lblSpStatus = new Label { Text = "Status: Nao configurado", Left = 14, Top = 328, Width = 514, Height = 72, ForeColor = MUTED };
            cs.Controls.Add(_lblSpStatus);

            // -------------------- PAGINA 3: DISCORD RPC --------------------
            var p3 = _pages[3];
            p3.Controls.Add(new Label { Text = "Discord Official Local RPC", Left = 18, Top = 14, Width = 440, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });
            var cd = MakeCard(p3, 18, 48, 542, 420, "CALL DE VOZ + NOME DO SERVIDOR + FONE/MIC + AVATARES REAIS", DISCORD);
            cd.Controls.Add(new Label {
                Text = "Mostra na tela do DeskHub (mesmo com o Discord minimizado na bandeja):\n  • Nome exato da Call de voz e do Servidor\n  • Icones vetoriais de Microfone Mutado e Fone Ensurdecido\n  • Avatares REAIS das pessoas na call com anel verde piscando em quem fala!\n\nPasso a passo:\n  1) Abra Discord Developers -> New Application (ex: DeskHub)\n  2) Em OAuth2 -> Redirects, adicione:  http://127.0.0.1\n  3) Cole o Client ID e Client Secret abaixo e clique em Autorizar no Discord!",
                Left = 14, Top = 36, Width = 514, Height = 146, ForeColor = Color.LightGray, Font = new Font("Segoe UI", 8.8f)
            });
            cd.Controls.Add(MakeBtn("Abrir Discord Developers", 14, 188, 250, 34, DISCORD, Color.White, delegate { Process.Start("https://discord.com/developers/applications"); }));
            cd.Controls.Add(MakeBtn("Copiar http://127.0.0.1", 274, 188, 254, 34, INPUT, CYAN, delegate { Clipboard.SetText("http://127.0.0.1"); _lblDcStatus.Text = "Redirect http://127.0.0.1 copiada!"; _lblDcStatus.ForeColor = CYAN; }));

            cd.Controls.Add(new Label { Text = "Client ID:", Left = 14, Top = 240, Width = 110, ForeColor = MUTED });
            _txtDcId = new TextBox { Left = 128, Top = 237, Width = 400, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cd.Controls.Add(_txtDcId);

            cd.Controls.Add(new Label { Text = "Client Secret:", Left = 14, Top = 274, Width = 110, ForeColor = MUTED });
            _txtDcSecret = new TextBox { Left = 128, Top = 271, Width = 400, UseSystemPasswordChar = true, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cd.Controls.Add(_txtDcSecret);

            cd.Controls.Add(MakeBtn("Autorizar no Discord", 128, 310, 260, 38, GREEN, Color.Black, delegate
            {
                SaveFields(); _ctx.Config.discordAccessToken = ""; _ctx.Config.discordRefreshToken = ""; _ctx.SaveConfig();
                _lblDcStatus.Text = "Aguardando voce clicar 'Autorizar' no aplicativo do Discord..."; _lblDcStatus.ForeColor = CYAN;
                Task.Run(delegate
                {
                    bool ok = _ctx.DiscordRpc.EnsureConnected(_ctx.Config, _ctx.SaveConfig, true);
                    BeginInvoke(new Action(delegate { _lblDcStatus.Text = ok ? "Discord conectado! Call, fone e avatares reais ativos!" : "Falha: confira Discord aberto, ID/Secret e Redirect http://127.0.0.1"; _lblDcStatus.ForeColor = ok ? GREEN : Color.Salmon; }));
                });
            }));
            _lblDcStatus = new Label { Text = "Status: Aguardando configuracao", Left = 14, Top = 362, Width = 514, Height = 46, ForeColor = MUTED };
            cd.Controls.Add(_lblDcStatus);

            // -------------------- PAGINA 4: STEAM API --------------------
            var p4 = _pages[4];
            p4.Controls.Add(new Label { Text = "Steam Official Web API", Left = 18, Top = 14, Width = 440, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });
            var cst = MakeCard(p4, 18, 48, 542, 420, "HORAS TOTAIS JOGADAS + BARRA DE CONQUISTAS (%)", STEAM);
            cst.Controls.Add(new Label {
                Text = "Enriquece automaticamente a tela Gamer do DeskHub (Mini, Pro Touch e Circle):\n  • Total oficial de horas jogadas no jogo aberto (ex: 142h)\n  • Conquistas desbloqueadas e barra grafica de progresso (ex: 24/45 · 53%)\n\nPasso a passo:\n  1) Gere sua chave gratis em steamcommunity.com/dev/apikey (dominio: localhost)\n  2) Copie seu SteamID64 (17 digitos, ex: 7656119...) no perfil Steam\n  3) Cole abaixo e clique em Testar Steam! (Detalhes de jogos precisam estar Publicos)",
                Left = 14, Top = 36, Width = 514, Height = 146, ForeColor = Color.LightGray, Font = new Font("Segoe UI", 8.8f)
            });
            cst.Controls.Add(MakeBtn("Obter Steam API Key", 14, 188, 250, 34, STEAM, Color.White, delegate { Process.Start("https://steamcommunity.com/dev/apikey"); }));
            cst.Controls.Add(MakeBtn("Descobrir meu SteamID64", 274, 188, 254, 34, INPUT, CYAN, delegate { Process.Start("https://steamdb.info/calculator/"); }));

            cst.Controls.Add(new Label { Text = "Steam API Key:", Left = 14, Top = 240, Width = 110, ForeColor = MUTED });
            _txtSteamKey = new TextBox { Left = 128, Top = 237, Width = 400, UseSystemPasswordChar = true, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cst.Controls.Add(_txtSteamKey);

            cst.Controls.Add(new Label { Text = "SteamID64:", Left = 14, Top = 274, Width = 110, ForeColor = MUTED });
            _txtSteamId = new TextBox { Left = 128, Top = 271, Width = 400, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            cst.Controls.Add(_txtSteamId);

            cst.Controls.Add(MakeBtn("Salvar e Testar Steam", 128, 310, 260, 38, STEAM, Color.White, delegate
            {
                SaveFields(); _ctx.SaveConfig(); _lblSteamStatus.Text = "Testando Steam Web API..."; _lblSteamStatus.ForeColor = CYAN;
                Task.Run(delegate
                {
                    string res = _ctx.SteamApi.TestConnection(_ctx.Config);
                    BeginInvoke(new Action(delegate { _lblSteamStatus.Text = res; _lblSteamStatus.ForeColor = res.StartsWith("Steam conectado") ? GREEN : Color.Salmon; }));
                });
            }));
            _lblSteamStatus = new Label { Text = "Status: Opcional", Left = 14, Top = 362, Width = 514, Height = 46, ForeColor = MUTED };
            cst.Controls.Add(_lblSteamStatus);

            // -------------------- PAGINA 5: SISTEMA & SOBRE --------------------
            var p5 = _pages[5];
            p5.Controls.Add(new Label { Text = "Sistema, Recursos & Atalhos", Left = 18, Top = 14, Width = 440, Height = 26, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.White });

            var cSys1 = MakeCard(p5, 18, 48, 542, 148, "MODULOS & INICIALIZACAO DO WINDOWS", CYAN);
            _chkAutoStart = new CheckBox { Text = "Iniciar DeskHub Studio automaticamente junto com o Windows (bandeja)", Left = 14, Top = 34, Width = 500, ForeColor = Color.White, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            _chkAutoStart.CheckedChanged += delegate { DeskHubContext.SetAutoStart(_chkAutoStart.Checked); };
            _chkNotif    = new CheckBox { Text = "Notificacoes do Windows", Left = 14,  Top = 68, Width = 175, ForeColor = Color.White };
            _chkSys      = new CheckBox { Text = "Monitor CPU/RAM/GPU",     Left = 196, Top = 68, Width = 165, ForeColor = Color.White };
            _chkVol      = new CheckBox { Text = "Volume HUD (1.8s)",       Left = 368, Top = 68, Width = 158, ForeColor = Color.White };
            _chkAct      = new CheckBox { Text = "Discord & Jogos PC",      Left = 14,  Top = 98, Width = 175, ForeColor = Color.White };
            _chkTouch    = new CheckBox { Text = "Comandos Touch (v3)",     Left = 196, Top = 98, Width = 165, ForeColor = Color.White };
            _chkSpEnable = new CheckBox { Text = "Spotify Official API",    Left = 368, Top = 98, Width = 158, ForeColor = GREEN };
            cSys1.Controls.AddRange(new Control[] { _chkAutoStart, _chkNotif, _chkSys, _chkVol, _chkAct, _chkTouch, _chkSpEnable });

            var cSys2 = MakeCard(p5, 18, 208, 542, 122, "ATALHOS GLOBAIS DE TECLADO (FUNCIONAM EM JOGOS!)", Color.Gold);
            cSys2.Controls.Add(new Label {
                Text = "  Ctrl + Alt + T   ->  Trocar para a proxima tela do DeskHub\n  Ctrl + Alt + P   ->  Alternar Monitor de PC (CPU / RAM / GPU)\n  Ctrl + Alt + C   ->  Fazer carinho no gato (tela de descanso)\n  Ctrl + Alt + M   ->  Chamar o gato (Miau!)   |   Ctrl + Alt + B  ->  Jogar bolinha",
                Left = 14, Top = 34, Width = 514, Height = 78, ForeColor = Color.LightGray, Font = new Font("Consolas", 8.8f)
            });

            var cSys3 = MakeCard(p5, 18, 342, 542, 126, "DESKHUB STUDIO v2.8.0 — ARQUIVOS & INSTALACAO", MUTED);
            cSys3.Controls.Add(new Label { Text = "Configuracoes: " + _ctx.ConfigPath + "\nInstalacao: " + _ctx.BaseDir, Left = 14, Top = 32, Width = 514, Height = 36, ForeColor = MUTED, Font = new Font("Segoe UI", 8f) });
            cSys3.Controls.Add(MakeBtn("Abrir Pasta Config", 14, 78, 166, 32, INPUT, CYAN, delegate { try { Process.Start("explorer.exe", Path.GetDirectoryName(_ctx.ConfigPath)); } catch { } }));
            cSys3.Controls.Add(MakeBtn("Abrir Pasta do App", 188, 78, 166, 32, INPUT, Color.White, delegate { try { Process.Start("explorer.exe", _ctx.BaseDir); } catch { } }));
            cSys3.Controls.Add(MakeBtn("Sair Completamente", 362, 78, 166, 32, Color.FromArgb(65, 22, 28), Color.Salmon, delegate { _ctx.ExitApp(); }));

            // ==================== RODAPE PERSISTENTE ====================
            var footer = new Panel { Left = 182, Top = 486, Width = 578, Height = 54, BackColor = SIDE };
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(30, 36, 52), 1f)) e.Graphics.DrawLine(pen, 0, 0, 578, 0);
            };
            _lblFooterToast = new Label { Text = "Pronto · Auto-deteccao ativa (Mini / Pro Touch / Circle)", Left = 18, Top = 18, Width = 330, Height = 20, ForeColor = MUTED, Font = new Font("Segoe UI", 8.5f) };
            footer.Controls.Add(_lblFooterToast);
            footer.Controls.Add(MakeBtn("Salvar Tudo", 360, 11, 106, 32, GREEN, Color.Black, delegate
            {
                SaveFields(); _ctx.SaveConfig();
                ShowToast("Configuracoes salvas com sucesso!", GREEN);
            }));
            footer.Controls.Add(MakeBtn("Bandeja", 474, 11, 86, 32, CARD, Color.White, delegate { Hide(); }));
            Controls.Add(footer);
        }

        private void UpdateLiveTelemetryUi()
        {
            _gCpu.Percent = _ctx.LastCpu; _gCpu.Invalidate();
            _gRam.Percent = _ctx.LastRam; _gRam.Invalidate();
            _gGpu.Percent = _ctx.LastGpu;
            _gGpu.RightBadge = (_ctx.LastGpuTemp > 0) ? (_ctx.LastGpuTemp + " C") : "";
            _gGpu.Invalidate();

            _sideDot.BackColor = _ctx.DetectedOnline ? GREEN : Color.FromArgb(239, 68, 68);
            _sideDot.Invalidate();
            _lblSideStatus.Text = _ctx.DetectedOnline ? ("Online · " + _ctx.DetectedPingMs + "ms") : "Offline";
            _lblSideModel.Text = _ctx.DetectedOnline
                ? (_ctx.DetectedModelLabel + "\n" + _ctx.DetectedRes + (string.IsNullOrEmpty(_ctx.DetectedVersion) ? "" : (" · v" + _ctx.DetectedVersion)))
                : "Verifique IP ou Wi-Fi";

            _lblHwTitle.Text = _ctx.DetectedOnline
                ? (_ctx.DetectedModelLabel + "  v" + _ctx.DetectedVersion)
                : "Display DeskHub Offline";
            _lblHwSub.Text = _ctx.DetectedOnline
                ? ("IP: " + _ctx.Config.espUrl + "   ·   Wi-Fi: " + (string.IsNullOrEmpty(_ctx.DetectedSsid) ? "Conectado" : _ctx.DetectedSsid) + "   ·   " + _ctx.DetectedPingMs + "ms")
                : ("IP configurado: " + _ctx.Config.espUrl + "   (clique em Auto-Descobrir)");
        }

        private void SaveFields()
        {
            _ctx.Config.espUrl = _txtIp.Text.Trim();
            if (_cmbMusicMode.SelectedItem != null)
            {
                string sel = _cmbMusicMode.SelectedItem.ToString();
                _ctx.Config.musicDisplayMode = sel.Split(' ')[0].Trim();
            }
            _ctx.Config.enableNotifications = _chkNotif.Checked;
            _ctx.Config.enableSysStats = _chkSys.Checked;
            _ctx.Config.enableActivity = _chkAct.Checked;
            _ctx.Config.enableTouchCommands = _chkTouch.Checked;
            _ctx.Config.enableVolumeHud = _chkVol.Checked;
            _ctx.Config.enableSpotifyApi = _chkSpEnable.Checked;
            _ctx.Config.spotifyClientId = _txtSpId.Text.Trim();
            _ctx.Config.discordClientId = _txtDcId.Text.Trim();
            _ctx.Config.discordClientSecret = _txtDcSecret.Text.Trim();
            _ctx.Config.steamApiKey = _txtSteamKey.Text.Trim();
            _ctx.Config.steamId = _txtSteamId.Text.Trim();
        }

        public void RefreshFromState()
        {
            _txtIp.Text = _ctx.Config.espUrl;
            _chkNotif.Checked = _ctx.Config.enableNotifications;
            _chkSys.Checked = _ctx.Config.enableSysStats;
            _chkAct.Checked = _ctx.Config.enableActivity;
            _chkTouch.Checked = _ctx.Config.enableTouchCommands;
            _chkVol.Checked = _ctx.Config.enableVolumeHud;
            _chkSpEnable.Checked = _ctx.Config.enableSpotifyApi;
            _chkAutoStart.Checked = DeskHubContext.IsAutoStartEnabled();

            string m = string.IsNullOrEmpty(_ctx.Config.musicDisplayMode) ? "full" : _ctx.Config.musicDisplayMode;
            for (int i = 0; i < _cmbMusicMode.Items.Count; i++)
                if (_cmbMusicMode.Items[i].ToString().StartsWith(m + " ")) { _cmbMusicMode.SelectedIndex = i; break; }
            if (_cmbMusicMode.SelectedIndex < 0) _cmbMusicMode.SelectedIndex = 0;

            _txtSpId.Text = _ctx.Config.spotifyClientId;
            _txtDcId.Text = _ctx.Config.discordClientId;
            _txtDcSecret.Text = _ctx.Config.discordClientSecret;
            _txtSteamKey.Text = _ctx.Config.steamApiKey;
            _txtSteamId.Text = _ctx.Config.steamId;

            _lblEspStatus.Text = _ctx.DetectedDeviceInfo;
            _lblSpStatus.Text = "Status: " + _ctx.SpotifyApi.LastStatus;
            _lblSteamStatus.Text = "Status: " + _ctx.SteamApi.LastStatus;
            if (_ctx.DiscordRpc.IsAuthenticated) { _lblDcStatus.Text = "Discord RPC Conectado (Call, Fone e Avatares ativos!)"; _lblDcStatus.ForeColor = GREEN; }
            UpdateLiveTelemetryUi();
        }
    }
}
