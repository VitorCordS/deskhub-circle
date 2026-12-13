const enabledToggle = document.getElementById("enabledToggle");
const sourceSubtitle = document.getElementById("sourceSubtitle");
const statusBar = document.getElementById("statusBar");
const statusText = document.getElementById("statusText");
const hwBadge = document.getElementById("hwBadge");
const tftBezel = document.getElementById("tftBezel");
const tftScreen = document.getElementById("tftScreen");
const circleOuterRing = document.getElementById("circleOuterRing");
const touchExtraBar = document.getElementById("touchExtraBar");
const touchServicePill = document.getElementById("touchServicePill");
const touchProgressFill = document.getElementById("touchProgressFill");
const touchPlayIcon = document.getElementById("touchPlayIcon");

const coverImgs = Array.from(document.querySelectorAll(".cover-img"));
const coverPlaceholders = Array.from(document.querySelectorAll(".cover-placeholder"));

const progressFill = document.getElementById("progressFill");
const artProgressFill = document.getElementById("artProgressFill");
const eqProgressFill = document.getElementById("eqProgressFill");
const lyricsProgressFill = document.getElementById("lyricsProgressFill");
const progressRing = document.getElementById("progressRing");
const vinylProgressRing = document.getElementById("vinylProgressRing");

const spinDisc = document.getElementById("spinDisc");
const vinylDisc = document.getElementById("vinylDisc");
const eqBars = document.getElementById("eqBars");
const coverMeta = document.getElementById("coverMeta");
const trackTitle = document.getElementById("trackTitle");
const trackArtist = document.getElementById("trackArtist");
const vinylTitle = document.getElementById("vinylTitle");
const vinylArtist = document.getElementById("vinylArtist");
const artTitle = document.getElementById("artTitle");
const eqTitle = document.getElementById("eqTitle");
const eqArtist = document.getElementById("eqArtist");
const lyricsTrackName = document.getElementById("lyricsTrackName");
const lyricsTime = document.getElementById("lyricsTime");
const lyricsCurrent = document.getElementById("lyricsCurrent");
const lyricsNext = document.getElementById("lyricsNext");
const timePos = document.getElementById("timePos");
const playState = document.getElementById("playState");

const configForm = document.getElementById("configForm");
const hardwareProfileSelect = document.getElementById("hardwareProfileSelect");
const displayModeSelect = document.getElementById("displayModeSelect");
const espUrlInput = document.getElementById("espUrlInput");
const coverSizeSelect = document.getElementById("coverSizeSelect");
const testBtn = document.getElementById("testBtn");
const resendBtn = document.getElementById("resendBtn");
const wifiBtn = document.getElementById("wifiBtn");
const feedbackText = document.getElementById("feedbackText");

let formInitialized = false;

const HW_BADGE_LABELS = {
  mini: "MINI 1.8\"",
  touch: "PRO 2.4\"",
  circle: "CIRCLE 1.28\""
};

const HW_RES_LABELS = {
  mini: "160×128",
  touch: "320×240 Touch",
  circle: "240×240 Redondo"
};

function formatTime(sec) {
  const s = Math.max(0, Math.floor(Number(sec) || 0));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
}

function setFeedback(message, kind = "") {
  feedbackText.textContent = message;
  feedbackText.className = `feedback ${kind}`.trim();
}

function renderStatus(data) {
  if (!data) return;

  if (!formInitialized && data.settings) {
    espUrlInput.value = data.settings.espUrl || "";
    enabledToggle.checked = Boolean(data.settings.enabled);
    hardwareProfileSelect.value = data.settings.hardwareProfile || "auto";
    coverSizeSelect.value = String(data.settings.coverSize ?? "auto");
    displayModeSelect.value = data.settings.displayMode || "full";
    formInitialized = true;
  }

  const hw = data.effectiveModel || "mini";
  const mode = data.settings?.displayMode || "full";
  tftBezel.dataset.hw = hw;
  tftScreen.dataset.hw = hw;
  tftScreen.dataset.mode = mode;

  const isAuto = (data.settings?.hardwareProfile || "auto") === "auto";
  const detectedOk = data.detectedDevice?.model && data.detectedDevice.model !== "unknown";
  hwBadge.textContent = isAuto && detectedOk
    ? `${HW_BADGE_LABELS[hw] || "AUTO"}${data.detectedDevice.sd ? " · SD" : ""}`
    : (HW_BADGE_LABELS[hw] || "AUTO");

  touchExtraBar.hidden = (hw !== "touch");

  const st = data.espStatus || { state: "idle", message: "Aguardando..." };
  statusBar.dataset.state = st.state || "idle";
  statusText.textContent = st.message || "Aguardando...";

  const size = data.effectiveCoverSize || 82;
  const kb = ((size * size * 2) / 1024).toFixed(1);
  const resTag = HW_RES_LABELS[hw] || "160×128";

  if (mode === "spin")        coverMeta.textContent = `${resTag} · Spin · Capa ${size}×${size}`;
  else if (mode === "vinyl")  coverMeta.textContent = `${resTag} · Vinil gráfico giratório`;
  else if (mode === "art")    coverMeta.textContent = `${resTag} · Capa destaque · ${kb} KB`;
  else if (mode === "eq")     coverMeta.textContent = `${resTag} · Equalizador animado`;
  else if (mode === "sys")    coverMeta.textContent = `${resTag} · Monitor de PC (DeskHub.exe)`;
  else if (mode === "lyrics") {
    const ls = data.lyricsStatus;
    coverMeta.textContent =
      ls === "synced" ? `${resTag} · Letra sincronizada ativa` :
      ls === "loading" ? `${resTag} · Buscando letra...` :
      `${resTag} · Título em destaque`;
  } else {
    coverMeta.textContent = `${resTag} · Capa ${size}×${size} (${kb} KB)`;
  }

  const track = data.currentTrack;
  const isSpotify = Boolean(track?.active && track?.source === "spotify");
  document.body.dataset.source = isSpotify ? "spotify" : "ytm";
  touchServicePill.textContent = isSpotify ? "SPOTIFY HD" : "YT MUSIC HD";
  sourceSubtitle.textContent = track?.active
    ? (isSpotify ? "Spotify Web · Tema Verde" : "YouTube Music · Tema Vermelho")
    : "Mini · Pro Touch · Circle v1.0";

  if (track && track.active) {
    const tStr = track.title || "Sem título";
    const aStr = track.artist || (isSpotify ? "Spotify" : "YouTube Music");
    const pStr = formatTime(track.position);
    const pct = track.duration > 0
      ? Math.min(100, Math.max(0, (track.position / track.duration) * 100))
      : 0;
    const deg = (pct * 3.6).toFixed(1);

    trackTitle.textContent = tStr;
    trackArtist.textContent = aStr;
    vinylTitle.textContent = tStr;
    vinylArtist.textContent = aStr;
    artTitle.textContent = tStr;
    eqTitle.textContent = tStr;
    eqArtist.textContent = aStr;
    lyricsTrackName.textContent = tStr;
    lyricsTime.textContent = pStr;
    timePos.textContent = pStr;
    playState.textContent = track.playing ? "❚❚" : "▶";
    touchPlayIcon.textContent = track.playing ? "❚❚" : "▶";

    progressFill.style.width = `${pct.toFixed(1)}%`;
    touchProgressFill.style.width = `${pct.toFixed(1)}%`;
    artProgressFill.style.width = `${pct.toFixed(1)}%`;
    eqProgressFill.style.width = `${pct.toFixed(1)}%`;
    lyricsProgressFill.style.width = `${pct.toFixed(1)}%`;
    const ringBg = `conic-gradient(var(--accent) ${deg}deg, #272c3a ${deg}deg)`;
    progressRing.style.background = ringBg;
    vinylProgressRing.style.background = ringBg;
    circleOuterRing.style.background = ringBg;

    spinDisc.classList.toggle("spinning", Boolean(track.playing));
    vinylDisc.classList.toggle("spinning", Boolean(track.playing));
    eqBars.classList.toggle("playing", Boolean(track.playing));

    if (data.lyricCurrent) {
      lyricsCurrent.textContent = data.lyricCurrent;
      lyricsNext.textContent = data.lyricNext || "";
    } else {
      lyricsCurrent.textContent = tStr;
      lyricsNext.textContent = aStr;
    }
  } else {
    trackTitle.textContent = "Nada tocando";
    trackArtist.textContent = "Abra o YouTube Music ou Spotify";
    vinylTitle.textContent = "Nada tocando";
    vinylArtist.textContent = "Abra o YouTube Music";
    artTitle.textContent = "Nada tocando";
    eqTitle.textContent = "Nada tocando";
    eqArtist.textContent = "Abra o YouTube Music";
    lyricsTrackName.textContent = "DeskHub";
    lyricsTime.textContent = "0:00";
    lyricsCurrent.textContent = "Nada tocando";
    lyricsNext.textContent = "";
    timePos.textContent = "0:00";
    playState.textContent = "▶";
    touchPlayIcon.textContent = "▶";
    progressFill.style.width = "0%";
    touchProgressFill.style.width = "0%";
    artProgressFill.style.width = "0%";
    eqProgressFill.style.width = "0%";
    lyricsProgressFill.style.width = "0%";
    const zeroRing = "conic-gradient(var(--accent) 0deg, #272c3a 0deg)";
    progressRing.style.background = zeroRing;
    vinylProgressRing.style.background = zeroRing;
    circleOuterRing.style.background = zeroRing;
    spinDisc.classList.remove("spinning");
    vinylDisc.classList.remove("spinning");
    eqBars.classList.remove("playing");
  }

  for (let i = 0; i < coverImgs.length; i++) {
    if (data.coverPreviewDataUrl) {
      coverImgs[i].src = data.coverPreviewDataUrl;
      coverImgs[i].hidden = false;
      coverPlaceholders[i].hidden = true;
    } else {
      coverImgs[i].hidden = true;
      coverPlaceholders[i].hidden = false;
    }
  }
}

async function refresh() {
  try {
    const data = await browser.runtime.sendMessage({ type: "GET_STATUS" });
    renderStatus(data);
  } catch {
    statusBar.dataset.state = "error";
    statusText.textContent = "Erro ao ler background";
  }
}

async function saveSettings(showToast = true) {
  const payload = {
    espUrl: espUrlInput.value.trim(),
    enabled: enabledToggle.checked,
    hardwareProfile: hardwareProfileSelect.value || "auto",
    coverSize: coverSizeSelect.value === "auto" ? "auto" : (Number(coverSizeSelect.value) || "auto"),
    displayMode: displayModeSelect.value || "full"
  };
  const resp = await browser.runtime.sendMessage({ type: "SAVE_SETTINGS", payload });
  if (resp?.settings) espUrlInput.value = resp.settings.espUrl;
  if (showToast) setFeedback("Configurações salvas.", "ok");
  await refresh();
}

configForm.addEventListener("submit", async (e) => {
  e.preventDefault();
  await saveSettings(true);
});

enabledToggle.addEventListener("change", () => saveSettings(false));
hardwareProfileSelect.addEventListener("change", () => saveSettings(true));
coverSizeSelect.addEventListener("change", () => saveSettings(true));
displayModeSelect.addEventListener("change", () => saveSettings(true));

testBtn.addEventListener("click", async () => {
  testBtn.disabled = true;
  setFeedback("Detectando hardware DeskHub...", "");
  try {
    const resp = await browser.runtime.sendMessage({
      type: "TEST_CONNECTION",
      payload: { espUrl: espUrlInput.value.trim() }
    });
    if (resp?.ok) {
      const dev = resp.device;
      const tag = dev?.label ? `${dev.label}${dev.version ? " v" + dev.version : ""}` : "DeskHub";
      setFeedback(`${tag} online (${resp.elapsedMs} ms)!`, "ok");
    } else {
      setFeedback(resp?.error || "Não foi possível conectar.", "err");
    }
  } finally {
    testBtn.disabled = false;
    await refresh();
  }
});

resendBtn.addEventListener("click", async () => {
  resendBtn.disabled = true;
  setFeedback("Sincronizando faixa e capa...", "");
  try {
    await browser.runtime.sendMessage({ type: "FORCE_RESEND" });
    setFeedback("Sincronização concluída.", "ok");
  } finally {
    resendBtn.disabled = false;
    setTimeout(refresh, 400);
  }
});

wifiBtn.addEventListener("click", () => {
  let base = espUrlInput.value.trim();
  if (!base) { setFeedback("Informe o IP do DeskHub primeiro.", "err"); return; }
  if (!/^https?:\/\//i.test(base)) base = "http://" + base;
  base = base.replace(/\/+$/, "");
  browser.tabs.create({ url: `${base}/wifi` });
});

document.querySelectorAll(".view-btn").forEach((btn) => {
  btn.addEventListener("click", async () => {
    const mode = btn.dataset.view || "next";
    const resp = await browser.runtime.sendMessage({ type: "SET_VIEW", payload: { mode } });
    setFeedback(
      resp?.ok ? `Tela alterada (${resp.screen || mode}).` : "DeskHub offline para trocar tela.",
      resp?.ok ? "ok" : "err"
    );
  });
});

document.querySelectorAll(".cat-btn").forEach((btn) => {
  btn.addEventListener("click", async () => {
    const action = btn.dataset.cat || "pet";
    const resp = await browser.runtime.sendMessage({ type: "CAT_ACTION", payload: { action } });
    setFeedback(
      resp?.ok ? `Comando "${btn.textContent}" enviado pro gato!` : "DeskHub offline para o gato.",
      resp?.ok ? "ok" : "err"
    );
  });
});

refresh();
setInterval(refresh, 500);
