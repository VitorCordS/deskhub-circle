const VALID_MODES = ["full", "spin", "vinyl", "art", "eq", "lyrics", "sys"];
const VALID_PROFILES = ["auto", "mini", "touch", "circle"];

const DEFAULT_SETTINGS = {
  espUrl: "http://192.168.15.12",
  enabled: true,
  hardwareProfile: "auto", // "auto" | "mini" | "touch" | "circle"
  coverSize: "auto",       // "auto" | 72 | 82 | 100
  displayMode: "full"
};

const MIN_COVER_SIZE = 64;
const MAX_COVER_SIZE = 100;
const TRACK_TIMEOUT_MS = 2500;
const COVER_TIMEOUT_MS = 5000;
const OFFLINE_BACKOFF_MS = 4000;

let settings = { ...DEFAULT_SETTINGS };
let currentTrack = null;
const tabTracks = new Map();

let detectedDevice = {
  model: "unknown", // "unknown" | "mini" | "touch" | "circle"
  device: "",
  label: "Auto-detectando...",
  version: "",
  res: "",
  sd: false,
  sdWallpapers: 0,
  maxCover: 82
};

let espStatus = {
  state: "idle",
  message: "Aguardando YouTube Music ou Spotify...",
  lastSuccessAt: null,
  lastError: null
};

let coverCache = {
  url: "",
  size: 0,
  hash: "",
  rgb565: null,
  previewDataUrl: ""
};

let lyricsCache = {
  trackKey: "",
  loading: false,
  lines: [],
  status: "none"
};

let lastSentCoverKey = "";
let lastSentLyricIndex = -2;
let nextRetryAt = 0;
let isSyncing = false;
let pendingForceSync = false;

function sanitizeMode(raw) {
  return VALID_MODES.includes(raw) ? raw : "full";
}

function sanitizeProfile(raw) {
  return VALID_PROFILES.includes(raw) ? raw : "auto";
}

function sanitizeCoverPref(raw) {
  if (raw === "auto" || raw === "" || raw === null || raw === undefined) return "auto";
  const n = Number(raw);
  if (!Number.isFinite(n)) return "auto";
  return Math.min(MAX_COVER_SIZE, Math.max(MIN_COVER_SIZE, Math.round(n)));
}

function getEffectiveModel() {
  if (settings.hardwareProfile !== "auto") return settings.hardwareProfile;
  return detectedDevice.model !== "unknown" ? detectedDevice.model : "mini";
}

function getEffectiveCoverSize() {
  const model = getEffectiveModel();
  const maxForHw = (model === "mini") ? 82 : 100;
  if (settings.coverSize === "auto") return maxForHw;
  const n = Number(settings.coverSize);
  if (!Number.isFinite(n)) return maxForHw;
  return Math.min(maxForHw, Math.max(MIN_COVER_SIZE, Math.round(n)));
}

function parseDeviceFromPing(pingObj) {
  if (!pingObj || typeof pingObj !== "object") return detectedDevice;
  const dev = String(pingObj.device || "").toLowerCase();
  const res = String(pingObj.res || "").toLowerCase();
  const ver = String(pingObj.version || "");

  let model = "mini";
  let label = "DeskHub Mini (1.8\")";
  let maxCover = 82;

  if (dev.includes("circle") || dev.includes("round") || dev.includes("v3c") || res === "240x240") {
    model = "circle";
    label = "DeskHub Circle (1.28\")";
    maxCover = 100;
  } else if (dev.includes("touch") || dev.includes("v3") || res === "320x240") {
    model = "touch";
    label = "DeskHub Pro Touch (2.4\")";
    maxCover = 100;
  }

  return {
    model,
    device: dev,
    label,
    version: ver,
    res: res || (model === "touch" ? "320x240" : model === "circle" ? "240x240" : "160x128"),
    sd: Boolean(pingObj.sd),
    sdWallpapers: Number(pingObj.sdWallpapers) || 0,
    maxCover
  };
}

function normalizeEspUrl(rawUrl) {
  let clean = (rawUrl || "").trim();
  if (!clean) return "";
  if (!/^https?:\/\//i.test(clean)) clean = "http://" + clean;
  return clean.replace(/\/+$/, "");
}

function toAsciiSafe(text) {
  if (!text) return "";
  return text
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .replace(/[’‘`´]/g, "'")
    .replace(/[“”]/g, '"')
    .replace(/[–—]/g, "-")
    .replace(/[^\x20-\x7E]/g, "")
    .replace(/\s+/g, " ")
    .trim();
}

function hashString(str) {
  let h = 2166136261;
  for (let i = 0; i < str.length; i++) {
    h ^= str.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return (h >>> 0).toString(16).padStart(8, "0");
}

async function fetchWithTimeout(url, options, timeoutMs) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    return await fetch(url, { ...options, signal: controller.signal });
  } finally {
    clearTimeout(timer);
  }
}

async function probeDeviceInfo(urlOverride) {
  const baseUrl = normalizeEspUrl(urlOverride || settings.espUrl);
  if (!baseUrl) return null;
  try {
    const resp = await fetchWithTimeout(`${baseUrl}/ping`, { method: "GET" }, 2000);
    if (!resp.ok) return null;
    const json = await resp.json();
    const prevModel = detectedDevice.model;
    detectedDevice = parseDeviceFromPing(json);
    if (prevModel !== detectedDevice.model) {
      lastSentCoverKey = "";
    }
    return detectedDevice;
  } catch {
    return null;
  }
}

// ======================== Letras Sincronizadas (LRCLIB) ========================
function parseLrc(lrcText) {
  if (!lrcText) return [];
  const entries = [];
  const regex = /\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]/g;

  for (const rawLine of lrcText.split(/\r?\n/)) {
    const timestamps = [];
    let match;
    regex.lastIndex = 0;
    while ((match = regex.exec(rawLine)) !== null) {
      const mins = parseInt(match[1], 10);
      const secs = parseInt(match[2], 10);
      const fracStr = match[3] || "0";
      const frac = parseInt(fracStr.padEnd(3, "0").slice(0, 3), 10) / 1000;
      timestamps.push(mins * 60 + secs + frac);
    }
    const cleanText = toAsciiSafe(rawLine.replace(regex, "").trim());
    if (timestamps.length > 0 && cleanText) {
      for (const t of timestamps) {
        entries.push({ timeSec: t, text: cleanText });
      }
    }
  }
  entries.sort((a, b) => a.timeSec - b.timeSec);
  return entries;
}

function cleanQueryTitle(title) {
  return (title || "")
    .replace(/\((?:Official|Video|Audio|Lyrics|Visualizer|Ao Vivo|Live|Explicit|Feat\.?|ft\.?)[^)]*\)/gi, "")
    .replace(/\[[^\]]*\]/g, "")
    .replace(/\s+/g, " ")
    .trim();
}

function getPrimaryArtist(artist) {
  return (artist || "").split(/,|&|\bfeat\.?\b|\bft\.?\b/i)[0].trim();
}

async function fetchSyncedLyricsForTrack(track) {
  if (!track || !track.active || !track.title) {
    lyricsCache = { trackKey: "", loading: false, lines: [], status: "none" };
    return;
  }

  const key = `${track.title}|${track.artist}`;
  if (lyricsCache.trackKey === key && (lyricsCache.loading || lyricsCache.status !== "none")) {
    return;
  }

  lyricsCache = { trackKey: key, loading: true, lines: [], status: "loading" };
  lastSentLyricIndex = -2;

  const cleanTitle = cleanQueryTitle(track.title);
  const mainArtist = getPrimaryArtist(track.artist);

  try {
    const params = new URLSearchParams({
      track_name: cleanTitle,
      artist_name: mainArtist
    });
    if (track.duration > 0) params.set("duration", String(track.duration));

    let syncedLrc = "";
    const resp = await fetchWithTimeout(
      `https://lrclib.net/api/get?${params.toString()}`,
      { method: "GET" },
      4500
    );
    if (resp.ok) {
      const data = await resp.json();
      if (data?.syncedLyrics) syncedLrc = data.syncedLyrics;
    }

    if (!syncedLrc) {
      const q = new URLSearchParams({ q: `${cleanTitle} ${mainArtist}`.trim() });
      const searchResp = await fetchWithTimeout(
        `https://lrclib.net/api/search?${q.toString()}`,
        { method: "GET" },
        4500
      );
      if (searchResp.ok) {
        const list = await searchResp.json();
        if (Array.isArray(list)) {
          const hit = list.find((item) => Boolean(item?.syncedLyrics));
          if (hit?.syncedLyrics) syncedLrc = hit.syncedLyrics;
        }
      }
    }

    if (lyricsCache.trackKey !== key) return;

    const lines = parseLrc(syncedLrc);
    lyricsCache = {
      trackKey: key,
      loading: false,
      lines,
      status: lines.length > 0 ? "synced" : "not_found"
    };

    if (lines.length > 0 && settings.displayMode === "lyrics") {
      syncWithEsp(false);
    }
  } catch {
    if (lyricsCache.trackKey === key) {
      lyricsCache = { trackKey: key, loading: false, lines: [], status: "not_found" };
    }
  }
}

function getEstimatedTrackPositionSec(track) {
  if (!track || !track.active) return 0;
  const base = Number.isFinite(track.positionExact) ? track.positionExact : Number(track.position || 0);
  if (!track.playing || !track.updatedAt) return base;
  const elapsed = Math.max(0, (Date.now() - track.updatedAt) / 1000);
  const est = base + elapsed;
  return track.duration > 0 ? Math.min(track.duration, est) : est;
}

function getCurrentLyricPair(track) {
  if (!track || !track.active || lyricsCache.status !== "synced" || lyricsCache.lines.length === 0) {
    return { index: -1, current: "", next: "" };
  }
  const pos = getEstimatedTrackPositionSec(track) + 0.45;
  const lines = lyricsCache.lines;
  let idx = -1;
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].timeSec <= pos) idx = i;
    else break;
  }
  if (idx < 0) {
    return { index: -1, current: "", next: lines[0]?.text || "" };
  }
  return {
    index: idx,
    current: lines[idx]?.text || "",
    next: lines[idx + 1]?.text || ""
  };
}

// ======================== Conversão da Capa RGB565 ========================
async function loadImageBlob(primaryUrl, fallbackUrl) {
  const candidates = [primaryUrl, fallbackUrl].filter(Boolean);
  let lastErr = null;
  for (const url of candidates) {
    try {
      const resp = await fetchWithTimeout(url, { method: "GET", cache: "force-cache" }, 5000);
      if (resp.ok) return await resp.blob();
      lastErr = new Error(`HTTP ${resp.status}`);
    } catch (err) {
      lastErr = err;
    }
  }
  throw lastErr || new Error("Não foi possível baixar a capa");
}

async function convertCoverToRgb565(primaryUrl, fallbackUrl, size) {
  const blob = await loadImageBlob(primaryUrl, fallbackUrl);
  const bitmap = await createImageBitmap(blob);

  try {
    const canvas = document.createElement("canvas");
    canvas.width = size;
    canvas.height = size;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = "high";

    const minDim = Math.min(bitmap.width, bitmap.height);
    const sx = Math.floor((bitmap.width - minDim) / 2);
    const sy = Math.floor((bitmap.height - minDim) / 2);

    ctx.fillStyle = "#000000";
    ctx.fillRect(0, 0, size, size);
    ctx.drawImage(bitmap, sx, sy, minDim, minDim, 0, 0, size, size);

    const { data } = ctx.getImageData(0, 0, size, size);
    const rgb565 = new Uint8Array(size * size * 2);

    let outIdx = 0;
    for (let i = 0; i < data.length; i += 4) {
      const r = data[i];
      const g = data[i + 1];
      const b = data[i + 2];
      const pixel = ((r & 0xf8) << 8) | ((g & 0xfc) << 3) | (b >> 3);
      rgb565[outIdx++] = (pixel >> 8) & 0xff;
      rgb565[outIdx++] = pixel & 0xff;
    }

    return { rgb565, previewDataUrl: canvas.toDataURL("image/png") };
  } finally {
    bitmap.close();
  }
}

async function prepareCoverIfNeeded(track) {
  const url = track?.coverUrl || track?.rawCoverUrl || "";
  const size = getEffectiveCoverSize();

  if (!url) {
    coverCache = { url: "", size, hash: "", rgb565: null, previewDataUrl: "" };
    return coverCache;
  }

  if (coverCache.url === url && coverCache.size === size && coverCache.rgb565) {
    return coverCache;
  }

  try {
    const { rgb565, previewDataUrl } = await convertCoverToRgb565(
      track.coverUrl,
      track.rawCoverUrl,
      size
    );
    coverCache = {
      url,
      size,
      hash: hashString(`${url}|${size}`),
      rgb565,
      previewDataUrl
    };
  } catch (err) {
    console.warn("[DeskHub] Falha ao converter capa:", err);
    coverCache = { url: "", size, hash: "", rgb565: null, previewDataUrl: "" };
  }
  return coverCache;
}

function pickBestTrack() {
  let bestPlaying = null;
  let bestActive = null;

  for (const t of tabTracks.values()) {
    if (!t || !t.active) continue;
    if (t.playing) {
      if (!bestPlaying || t.updatedAt >= bestPlaying.updatedAt) bestPlaying = t;
    } else {
      if (!bestActive || t.updatedAt >= bestActive.updatedAt) bestActive = t;
    }
  }

  return bestPlaying || bestActive || {
    source: "ytm",
    active: false,
    playing: false,
    title: "",
    artist: "",
    album: "",
    position: 0,
    positionExact: 0,
    duration: 0,
    coverUrl: "",
    rawCoverUrl: ""
  };
}

function buildTrackPayload(track, cover) {
  const displayMode = sanitizeMode(settings.displayMode);
  const size = getEffectiveCoverSize();
  const source = track?.source === "spotify" ? "spotify" : "ytm";

  if (!track || !track.active) {
    return {
      source,
      active: false,
      playing: false,
      title: "",
      artist: "",
      album: "",
      titleAscii: "",
      artistAscii: "",
      lyricLine: "",
      lyricNext: "",
      position: 0,
      duration: 0,
      coverHash: "",
      coverSize: size,
      displayMode
    };
  }

  const lyric = getCurrentLyricPair(track);
  lastSentLyricIndex = lyric.index;

  return {
    source,
    active: true,
    playing: Boolean(track.playing),
    title: track.title,
    artist: track.artist,
    album: track.album || "",
    titleAscii: toAsciiSafe(track.title),
    artistAscii: toAsciiSafe(track.artist),
    lyricLine: lyric.current,
    lyricNext: lyric.next,
    position: Math.floor(getEstimatedTrackPositionSec(track)),
    duration: Number(track.duration) || 0,
    coverHash: cover?.hash || "",
    coverSize: cover?.size || size,
    displayMode
  };
}

async function syncWithEsp(force = false) {
  if (isSyncing) {
    if (force) pendingForceSync = true;
    return;
  }

  isSyncing = true;
  try {
    const baseUrl = normalizeEspUrl(settings.espUrl);
    if (detectedDevice.model === "unknown" && baseUrl && (force || Date.now() >= nextRetryAt)) {
      await probeDeviceInfo(baseUrl);
    }

    const track = currentTrack;
    const cover = await prepareCoverIfNeeded(track);

    if (!settings.enabled) {
      espStatus = { ...espStatus, state: "idle", message: "Envio pausado nas configurações" };
      return;
    }

    if (!baseUrl) {
      espStatus = {
        state: "error",
        message: "Configure o IP do DeskHub no popup",
        lastSuccessAt: espStatus.lastSuccessAt,
        lastError: "IP não configurado"
      };
      return;
    }

    if (!force && Date.now() < nextRetryAt) return;

    const payload = buildTrackPayload(track, cover);

    const trackResp = await fetchWithTimeout(
      `${baseUrl}/track`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      },
      TRACK_TIMEOUT_MS
    );

    if (!trackResp.ok) {
      throw new Error(`ESP respondeu HTTP ${trackResp.status} em /track`);
    }

    let espNeedsCover = false;
    try {
      const respJson = await trackResp.json();
      espNeedsCover = Boolean(respJson?.needCover);
    } catch {}

    const coverKey = `${cover.hash}|${cover.size}`;
    if (cover.rgb565 && (force || espNeedsCover || coverKey !== lastSentCoverKey)) {
      const formData = new FormData();
      formData.append(
        "cover",
        new Blob([cover.rgb565], { type: "application/octet-stream" }),
        "cover.rgb565"
      );

      const coverResp = await fetchWithTimeout(
        `${baseUrl}/cover?w=${cover.size}&h=${cover.size}&hash=${cover.hash}`,
        { method: "POST", body: formData },
        COVER_TIMEOUT_MS
      );

      if (!coverResp.ok) {
        throw new Error(`ESP respondeu HTTP ${coverResp.status} em /cover`);
      }

      lastSentCoverKey = coverKey;
    }

    nextRetryAt = 0;
    const hwTag = detectedDevice.model !== "unknown"
      ? `${detectedDevice.label}${detectedDevice.version ? " v" + detectedDevice.version : ""}`
      : baseUrl;
    espStatus = {
      state: "connected",
      message: `Conectado · ${hwTag}`,
      lastSuccessAt: Date.now(),
      lastError: null
    };
  } catch (err) {
    nextRetryAt = Date.now() + OFFLINE_BACKOFF_MS;
    const reason =
      err?.name === "AbortError"
        ? "Tempo esgotado (DeskHub offline ou IP incorreto)"
        : err?.message || "Falha de conexão com o DeskHub";

    espStatus = {
      state: "error",
      message: reason,
      lastSuccessAt: espStatus.lastSuccessAt,
      lastError: reason
    };
  } finally {
    isSyncing = false;
    if (pendingForceSync) {
      pendingForceSync = false;
      syncWithEsp(true);
    }
  }
}

setInterval(() => {
  if (!settings.enabled || settings.displayMode !== "lyrics") return;
  if (!currentTrack || !currentTrack.active || !currentTrack.playing) return;
  if (lyricsCache.status !== "synced") return;

  const lyric = getCurrentLyricPair(currentTrack);
  if (lyric.index !== lastSentLyricIndex) {
    syncWithEsp(false);
  }
}, 200);

async function testEspConnection(urlOverride) {
  const baseUrl = normalizeEspUrl(urlOverride || settings.espUrl);
  if (!baseUrl) return { ok: false, error: "Informe o IP ou endereço do DeskHub." };

  const startedAt = performance.now();
  try {
    const resp = await fetchWithTimeout(`${baseUrl}/ping`, { method: "GET" }, TRACK_TIMEOUT_MS);
    const elapsedMs = Math.round(performance.now() - startedAt);
    if (!resp.ok) return { ok: false, error: `HTTP ${resp.status} em /ping` };
    let parsed = null;
    try { parsed = await resp.json(); } catch {}
    if (parsed) detectedDevice = parseDeviceFromPing(parsed);

    const hwName = detectedDevice.model !== "unknown"
      ? `${detectedDevice.label}${detectedDevice.version ? " v" + detectedDevice.version : ""}`
      : "DeskHub";

    espStatus = {
      state: "connected",
      message: `${hwName} (${elapsedMs} ms)`,
      lastSuccessAt: Date.now(),
      lastError: null
    };
    return { ok: true, elapsedMs, device: detectedDevice };
  } catch (err) {
    return {
      ok: false,
      error: err?.name === "AbortError" ? "Sem resposta do DeskHub (timeout)" : err?.message || "Erro ao conectar"
    };
  }
}

async function requestFreshStateFromTabs() {
  const tabs = await browser.tabs.query({
    url: ["https://music.youtube.com/*", "https://open.spotify.com/*"]
  });
  for (const tab of tabs) {
    try {
      await browser.tabs.sendMessage(tab.id, { type: "REQUEST_STATE" });
    } catch {
      try {
        await browser.tabs.executeScript(tab.id, { file: "content.js" });
        await browser.tabs.sendMessage(tab.id, { type: "REQUEST_STATE" });
      } catch {}
    }
  }
}

browser.runtime.onMessage.addListener((msg, sender) => {
  if (msg?.type === "TRACK_UPDATE") {
    const tabId = sender?.tab?.id ?? 0;
    tabTracks.set(tabId, { ...msg.payload, updatedAt: Date.now() });
    currentTrack = pickBestTrack();
    fetchSyncedLyricsForTrack(currentTrack);
    syncWithEsp(false);
    return Promise.resolve({ ok: true });
  }

  if (msg?.type === "GET_STATUS") {
    const lyric = getCurrentLyricPair(currentTrack);
    return Promise.resolve({
      settings,
      detectedDevice,
      effectiveModel: getEffectiveModel(),
      effectiveCoverSize: getEffectiveCoverSize(),
      currentTrack: currentTrack
        ? { ...currentTrack, position: Math.floor(getEstimatedTrackPositionSec(currentTrack)) }
        : null,
      coverPreviewDataUrl: coverCache.previewDataUrl,
      coverBytes: coverCache.rgb565 ? coverCache.rgb565.byteLength : 0,
      lyricsStatus: lyricsCache.status,
      lyricCurrent: lyric.current,
      lyricNext: lyric.next,
      espStatus
    });
  }

  if (msg?.type === "SAVE_SETTINGS") {
    const prevMode = settings.displayMode;
    const prevSize = getEffectiveCoverSize();
    const prevUrl = settings.espUrl;
    const next = {
      espUrl: normalizeEspUrl(msg.payload?.espUrl ?? settings.espUrl),
      enabled: Boolean(msg.payload?.enabled ?? settings.enabled),
      hardwareProfile: sanitizeProfile(msg.payload?.hardwareProfile ?? settings.hardwareProfile),
      coverSize: sanitizeCoverPref(msg.payload?.coverSize ?? settings.coverSize),
      displayMode: sanitizeMode(msg.payload?.displayMode ?? settings.displayMode)
    };
    settings = next;
    nextRetryAt = 0;

    return browser.storage.local.set(settings).then(async () => {
      if (next.espUrl && next.espUrl !== prevUrl) {
        await probeDeviceInfo(next.espUrl);
      }
      const sizeChanged = getEffectiveCoverSize() !== prevSize;
      if (sizeChanged) lastSentCoverKey = "";

      const baseUrl = normalizeEspUrl(settings.espUrl);
      if (baseUrl && next.displayMode !== prevMode) {
        if (next.displayMode === "sys") {
          try { await fetchWithTimeout(`${baseUrl}/view?mode=sys`, { method: "POST" }, TRACK_TIMEOUT_MS); } catch {}
        } else if (prevMode === "sys") {
          try { await fetchWithTimeout(`${baseUrl}/view?mode=auto`, { method: "POST" }, TRACK_TIMEOUT_MS); } catch {}
        }
      }
      syncWithEsp(sizeChanged);
      return { ok: true, settings, detectedDevice };
    });
  }

  if (msg?.type === "SET_VIEW") {
    const baseUrl = normalizeEspUrl(settings.espUrl);
    const mode = encodeURIComponent(msg.payload?.mode || "next");
    if (!baseUrl) return Promise.resolve({ ok: false, error: "IP não configurado" });
    return fetchWithTimeout(`${baseUrl}/view?mode=${mode}`, { method: "POST" }, TRACK_TIMEOUT_MS)
      .then((r) => r.json().catch(() => ({ ok: r.ok })))
      .catch(() => ({ ok: false }));
  }

  if (msg?.type === "POMODORO_ACTION") {
    const baseUrl = normalizeEspUrl(settings.espUrl);
    const action = encodeURIComponent(msg.payload?.action || "toggle");
    if (!baseUrl) return Promise.resolve({ ok: false, error: "IP não configurado" });
    return fetchWithTimeout(`${baseUrl}/pomodoro?action=${action}`, { method: "POST" }, TRACK_TIMEOUT_MS)
      .then((r) => r.json().catch(() => ({ ok: r.ok })))
      .catch(() => ({ ok: false }));
  }

  if (msg?.type === "TEST_CONNECTION") {
    return testEspConnection(msg.payload?.espUrl);
  }

  if (msg?.type === "CAT_ACTION") {
    const baseUrl = normalizeEspUrl(settings.espUrl);
    const action = encodeURIComponent(msg.payload?.action || "pet");
    if (!baseUrl) return Promise.resolve({ ok: false, error: "IP não configurado" });
    return fetchWithTimeout(`${baseUrl}/cat?action=${action}`, { method: "POST" }, TRACK_TIMEOUT_MS)
      .then((r) => ({ ok: r.ok }))
      .catch(() => ({ ok: false }));
  }

  if (msg?.type === "FORCE_RESEND") {
    lastSentCoverKey = "";
    lastSentLyricIndex = -2;
    nextRetryAt = 0;
    return probeDeviceInfo().then(() => requestFreshStateFromTabs()).then(() => syncWithEsp(true)).then(() => ({ ok: true }));
  }
});

browser.tabs.onRemoved.addListener((tabId) => {
  if (tabTracks.has(tabId)) {
    tabTracks.delete(tabId);
    currentTrack = pickBestTrack();
    if (!currentTrack.active) {
      lyricsCache = { trackKey: "", loading: false, lines: [], status: "none" };
    } else {
      fetchSyncedLyricsForTrack(currentTrack);
    }
    lastSentCoverKey = "";
    syncWithEsp(true);
  }
});

browser.storage.local.get(DEFAULT_SETTINGS).then(async (stored) => {
  settings = {
    ...DEFAULT_SETTINGS,
    ...stored,
    espUrl: normalizeEspUrl(stored.espUrl || DEFAULT_SETTINGS.espUrl),
    hardwareProfile: sanitizeProfile(stored.hardwareProfile),
    coverSize: sanitizeCoverPref(stored.coverSize),
    displayMode: sanitizeMode(stored.displayMode)
  };
  await probeDeviceInfo(settings.espUrl);
  requestFreshStateFromTabs();
});
