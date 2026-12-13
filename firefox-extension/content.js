(() => {
  const SOURCE = location.hostname.includes("spotify.com") ? "spotify" : "ytm";
  const SYNC_INTERVAL_MS = 2000;
  let lastKey = "";
  let lastSentAt = 0;
  let lastPosition = -1;
  let videoEl = null;

  function parseTimeText(text) {
    if (!text) return 0;
    const clean = text.trim().replace(/^[−-]/, "");
    const parts = clean.split(":").map((n) => parseInt(n, 10));
    if (parts.some((n) => Number.isNaN(n))) return 0;
    if (parts.length === 3) return parts[0] * 3600 + parts[1] * 60 + parts[2];
    if (parts.length === 2) return parts[0] * 60 + parts[1];
    return 0;
  }

  function upgradeCoverUrl(url) {
    if (!url || url.startsWith("data:")) return "";
    if (url.includes("googleusercontent.com") || url.includes("ggpht.com")) {
      return url.replace(/=w\d+-h\d+[^&]*/i, "=w240-h240-l90-rj");
    }
    // Spotify Web: tenta miniatura 300x300 (ab67616d00001e02) a partir da 64x64 (ab67616d00004851)
    if (url.includes("i.scdn.co/image/ab67616d00004851")) {
      return url.replace("ab67616d00004851", "ab67616d00001e02");
    }
    return url;
  }

  function emptyState() {
    return {
      source: SOURCE,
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

  // ======================== Leitor YouTube Music ========================
  function extractYtmByline(playerBar) {
    const bylineEl =
      playerBar.querySelector(".byline.style-scope.ytmusic-player-bar") ||
      playerBar.querySelector(".subtitle yt-formatted-string") ||
      playerBar.querySelector(".byline");

    if (!bylineEl) return { artist: "", album: "" };

    const links = Array.from(bylineEl.querySelectorAll("a"));
    const artistLinks = links
      .filter((a) => {
        const href = a.getAttribute("href") || "";
        return href.includes("channel/") || href.includes("browse/UC");
      })
      .map((a) => (a.textContent || "").trim())
      .filter(Boolean);

    const albumLink = links.find((a) => {
      const href = a.getAttribute("href") || "";
      return href.includes("browse/MPRE");
    });

    const rawText = (bylineEl.textContent || "").replace(/\s+/g, " ").trim();
    const segments = rawText
      .split("•")
      .map((s) => s.trim())
      .filter(Boolean);

    return {
      artist: artistLinks.length > 0 ? artistLinks.join(", ") : segments[0] || rawText,
      album: albumLink ? (albumLink.textContent || "").trim() : segments[1] || ""
    };
  }

  function readYtmState() {
    const playerBar = document.querySelector("ytmusic-player-bar");
    if (!playerBar) return emptyState();

    const titleEl =
      playerBar.querySelector("yt-formatted-string.title") ||
      playerBar.querySelector(".content-info-wrapper .title") ||
      playerBar.querySelector(".title");
    const title = (titleEl?.textContent || "").replace(/\s+/g, " ").trim();
    if (!title) return emptyState();

    const { artist, album } = extractYtmByline(playerBar);

    const imgEl =
      playerBar.querySelector("img.image") ||
      playerBar.querySelector(".thumbnail-image-wrapper img");
    const rawCoverUrl = imgEl?.src && !imgEl.src.startsWith("data:") ? imgEl.src : "";
    const coverUrl = upgradeCoverUrl(rawCoverUrl);

    const video = document.querySelector("video");
    let playing = false;
    let positionExact = 0;
    let duration = 0;

    if (video && Number.isFinite(video.duration) && video.duration > 0) {
      playing = !video.paused && !video.ended;
      positionExact = Math.max(0, Number(video.currentTime || 0));
      duration = Math.max(0, Math.floor(video.duration || 0));
    } else {
      playing = playerBar.hasAttribute("playing");
      const timeInfo = playerBar.querySelector(".time-info")?.textContent || "";
      const [posStr, durStr] = timeInfo.split("/");
      positionExact = parseTimeText(posStr);
      duration = parseTimeText(durStr);
    }

    return {
      source: "ytm",
      active: true,
      playing,
      title,
      artist,
      album,
      position: Math.floor(positionExact),
      positionExact,
      duration,
      coverUrl,
      rawCoverUrl
    };
  }

  // Guard contra dupla injeção caso o background injete manualmente em abas já abertas
  if (window.__YTM_ESP_CONTENT_LOADED__) return;
  window.__YTM_ESP_CONTENT_LOADED__ = true;

  // ======================== Leitor Spotify Web (3 camadas blindadas) ========================
  function getPageMediaSession() {
    try {
      const ms = window.wrappedJSObject?.navigator?.mediaSession || navigator.mediaSession;
      if (!ms) return null;
      const md = ms.metadata;
      let artworkUrl = "";
      if (md?.artwork && md.artwork.length > 0) {
        // Pega a maior capa disponível (ex.: 300x300 ou 512x512)
        const best = md.artwork[md.artwork.length - 1];
        artworkUrl = best?.src || "";
      }
      return {
        title: md?.title ? String(md.title).trim() : "",
        artist: md?.artist ? String(md.artist).trim() : "",
        album: md?.album ? String(md.album).trim() : "",
        artworkUrl,
        playbackState: ms.playbackState ? String(ms.playbackState) : ""
      };
    } catch {
      return null;
    }
  }

  function isSpotifyPlaying(playBtn, mediaSession) {
    if (playBtn) {
      const label = (playBtn.getAttribute("aria-label") || playBtn.getAttribute("title") || "").toLowerCase();
      if (label.includes("paus")) return true;
      if (label.includes("play") || label.includes("tocar") || label.includes("reproduz")) return false;

      const pathD = playBtn.querySelector("svg path")?.getAttribute("d") || "";
      if (pathD) return (pathD.match(/M/gi) || []).length >= 2;
    }
    if (mediaSession?.playbackState === "playing") return true;
    if (mediaSession?.playbackState === "paused") return false;
    // Fallback pelo título da aba do Spotify ("Música • Artista" quando toca)
    return document.title.includes("•") || document.title.includes("·");
  }

  function findFooterTimes(root) {
    if (!root) return { posText: "", durText: "" };
    const posEl = document.querySelector('[data-testid="playback-position"]');
    const durEl = document.querySelector('[data-testid="playback-duration"]');
    if (posEl && durEl) {
      return {
        posText: (posEl.textContent || "").trim(),
        durText: (durEl.textContent || "").trim()
      };
    }

    // Fallback imune a mudança de data-testid: procura nós de texto MM:SS no rodapé
    const timeMatches = [];
    const nodes = root.querySelectorAll("div, span");
    for (const el of nodes) {
      if (el.children.length > 0) continue;
      const txt = (el.textContent || "").trim();
      if (/^[−-]?\d{1,2}:\d{2}(:\d{2})?$/.test(txt)) {
        timeMatches.push(txt);
        if (timeMatches.length >= 2) break;
      }
    }
    return {
      posText: timeMatches[0] || "",
      durText: timeMatches[1] || ""
    };
  }

  function readSpotifyState() {
    const ms = getPageMediaSession();
    const footer =
      document.querySelector('footer[data-testid="now-playing-bar"]') ||
      document.querySelector("footer") ||
      document.querySelector('[role="contentinfo"]');
    const widget =
      document.querySelector('[data-testid="now-playing-widget"]') ||
      footer;

    // 1. Título (DOM -> MediaSession -> document.title)
    const titleEl =
      widget?.querySelector('[data-testid="context-item-info-title"] a') ||
      widget?.querySelector('[data-testid="context-item-info-title"]') ||
      widget?.querySelector('a[data-testid="context-item-link"]') ||
      widget?.querySelector('a[href*="/album/"], a[href*="/track/"]');
    let title = (titleEl?.textContent || "").replace(/\s+/g, " ").trim();
    if (!title && ms?.title) title = ms.title;
    if (!title && (document.title.includes("•") || document.title.includes("·"))) {
      title = document.title.split(/[•·]/)[0].trim();
    }
    if (!title) return emptyState();

    // 2. Cantor (DOM links de artista -> MediaSession -> document.title)
    const artistLinks = Array.from(
      (widget || document).querySelectorAll(
        '[data-testid="context-item-info-subtitles"] a, a[data-testid="context-item-info-artist"], footer a[href*="/artist/"]'
      )
    )
      .map((a) => (a.textContent || "").trim())
      .filter(Boolean);
    const uniqueArtists = Array.from(new Set(artistLinks));
    let artist =
      uniqueArtists.length > 0
        ? uniqueArtists.join(", ")
        : (widget?.querySelector('[data-testid="context-item-info-subtitles"]')?.textContent || "")
            .replace(/\s+/g, " ")
            .trim();
    if (!artist && ms?.artist) artist = ms.artist;
    if (!artist && (document.title.includes("•") || document.title.includes("·"))) {
      artist = (document.title.split(/[•·]/)[1] || "").replace(/\s*-\s*Spotify.*$/i, "").trim();
    }

    // 3. Capa (MediaSession HD -> DOM img)
    const imgEl =
      widget?.querySelector('img[data-testid="cover-art-image"]') ||
      footer?.querySelector('img[src*="scdn.co"]') ||
      widget?.querySelector("img");
    const domImg = imgEl?.src && !imgEl.src.startsWith("data:") ? imgEl.src : "";
    const rawCoverUrl = domImg || ms?.artworkUrl || "";
    const coverUrl = upgradeCoverUrl(ms?.artworkUrl || domImg || "");

    // 4. Play/Pause
    const playBtn =
      document.querySelector('button[data-testid="control-button-playpause"]') ||
      footer?.querySelector('button[aria-label*="Paus" i], button[aria-label*="Play" i], button[aria-label*="Tocar" i], button[aria-label*="Reproduz" i]');
    const playing = isSpotifyPlaying(playBtn, ms);

    // 5. Posição e Duração
    const { posText, durText } = findFooterTimes(footer || document);
    let positionExact = parseTimeText(posText);
    let duration = 0;

    if (durText.startsWith("-") || durText.startsWith("−")) {
      duration = Math.floor(positionExact + parseTimeText(durText));
    } else {
      duration = parseTimeText(durText);
    }

    if (duration <= 0) {
      const slider =
        document.querySelector('[data-testid="playback-progressbar"] input[type="range"]') ||
        footer?.querySelector('input[type="range"]');
      if (slider) {
        const maxVal = Number(slider.max || 0);
        const curVal = Number(slider.value || 0);
        if (maxVal > 1000) {
          duration = Math.floor(maxVal / 1000);
          positionExact = curVal / 1000;
        } else if (maxVal > 10) {
          duration = Math.floor(maxVal);
          positionExact = curVal;
        }
      }
    }

    return {
      source: "spotify",
      active: true,
      playing,
      title,
      artist,
      album: ms?.album || "",
      position: Math.floor(positionExact),
      positionExact,
      duration,
      coverUrl,
      rawCoverUrl
    };
  }

  function readTrackState() {
    return SOURCE === "spotify" ? readSpotifyState() : readYtmState();
  }

  function sendState(force = false) {
    const state = readTrackState();
    const key = `${state.source}|${state.active}|${state.playing}|${state.title}|${state.artist}|${state.rawCoverUrl}|${state.duration}`;
    const now = Date.now();
    const jumped = Math.abs(state.positionExact - lastPosition) > 2.5;
    const duePeriodic = state.playing && now - lastSentAt >= SYNC_INTERVAL_MS;

    if (!force && key === lastKey && !jumped && !duePeriodic) {
      return;
    }

    lastKey = key;
    lastSentAt = now;
    lastPosition = state.positionExact;

    browser.runtime.sendMessage({
      type: "TRACK_UPDATE",
      payload: state
    }).catch(() => {});
  }

  function attachVideoListeners() {
    if (SOURCE !== "ytm") return;
    const currentVideo = document.querySelector("video");
    if (!currentVideo || currentVideo === videoEl) return;

    videoEl = currentVideo;
    for (const evt of ["play", "pause", "ended", "seeked", "loadedmetadata"]) {
      videoEl.addEventListener(evt, () => sendState(true), { passive: true });
    }
  }

  function initObservers() {
    const observer = new MutationObserver(() => {
      attachVideoListeners();
      sendState(false);
    });

    observer.observe(document.body, {
      childList: true,
      subtree: true,
      characterData: true,
      attributes: true,
      attributeFilter: ["src", "playing", "title", "aria-label"]
    });

    setInterval(() => {
      attachVideoListeners();
      sendState(false);
    }, 800);

    attachVideoListeners();
    sendState(true);
  }

  browser.runtime.onMessage.addListener((msg) => {
    if (msg?.type === "REQUEST_STATE") {
      sendState(true);
      return Promise.resolve({ ok: true });
    }
  });

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", initObservers, { once: true });
  } else {
    initObservers();
  }
})();
