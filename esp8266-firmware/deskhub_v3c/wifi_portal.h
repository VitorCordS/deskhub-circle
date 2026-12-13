#pragma once

#include <ESP8266WiFi.h>
#include <ESP8266WebServer.h>
#include <ESP8266mDNS.h>
#include <DNSServer.h>
#include <EEPROM.h>
#include <ArduinoJson.h>

// ======================== DeskHub Commercial Wi-Fi Provisioning ========================
// EEPROM Layout (512 bytes):
//   0..63   : Reservado (ex: TouchCalData no DeskHub Pro Touch)
//   64..425 : DeskHubWifiStore (ate 3 redes Wi-Fi salvas permanentemente!)

constexpr int      DH_EEPROM_TOTAL_SIZE = 512;
constexpr int      DH_WIFI_EEPROM_ADDR  = 64;
constexpr uint16_t DH_WIFI_MAGIC        = 0xD35C;
constexpr uint8_t  DH_WIFI_MAX_SAVED    = 3;
constexpr uint8_t  DH_WIFI_MAX_SCAN     = 10;

struct DhWifiFallback {
  const char* ssid;
  const char* password;
};

struct DhWifiStore {
  uint16_t magic;
  uint8_t  count;
  uint8_t  reserved;
  char     ssid[DH_WIFI_MAX_SAVED][33];
  char     pass[DH_WIFI_MAX_SAVED][65];
};

struct DhScanNet {
  char   ssid[33];
  int8_t rssi;
  bool   enc;
};

DhWifiStore dhWifiStore;
DhScanNet   dhScanList[DH_WIFI_MAX_SCAN];
uint8_t     dhScanCount = 0;

DNSServer   dhDnsServer;
bool        dhWifiPortalActive    = false;
bool        dhWifiPendingConnect  = false;
bool        dhWifiPendingPortal   = false;
unsigned long dhWifiActionAtMs    = 0;
String      dhWifiPendingSsid     = "";
String      dhWifiPendingPass     = "";
String      dhWifiApName          = "DeskHub-Setup";
String      dhWifiLastError       = "";

typedef void (*DhWifiUiCallback)(const String& line1, const String& line2, int pct);

inline int dhRssiToPercent(int rssi) {
  if (rssi <= -100) return 0;
  if (rssi >= -50)  return 100;
  return 2 * (rssi + 100);
}

inline bool dhIsPlaceholderSsid(const char* s) {
  if (!s || s[0] == '\0') return true;
  if (strcmp(s, "SUA_REDE_WIFI") == 0 || strcmp(s, "SUA_REDE_2_OPCIONAL") == 0) return true;
  if (strcmp(s, "YOUR_WIFI_SSID") == 0) return true;
  return false;
}

void dhWifiInitEeprom() {
  EEPROM.begin(DH_EEPROM_TOTAL_SIZE);
  EEPROM.get(DH_WIFI_EEPROM_ADDR, dhWifiStore);
  if (dhWifiStore.magic != DH_WIFI_MAGIC || dhWifiStore.count > DH_WIFI_MAX_SAVED) {
    memset(&dhWifiStore, 0, sizeof(dhWifiStore));
    dhWifiStore.magic = DH_WIFI_MAGIC;
    dhWifiStore.count = 0;
  } else {
    for (uint8_t i = 0; i < DH_WIFI_MAX_SAVED; i++) {
      dhWifiStore.ssid[i][32] = '\0';
      dhWifiStore.pass[i][64] = '\0';
    }
  }
}

void dhWifiCommitStore() {
  dhWifiStore.magic = DH_WIFI_MAGIC;
  EEPROM.put(DH_WIFI_EEPROM_ADDR, dhWifiStore);
  EEPROM.commit();
}

void dhWifiSaveNetwork(const String& ssid, const String& pass) {
  String cleanSsid = ssid;
  cleanSsid.trim();
  if (cleanSsid.length() == 0) return;
  if (cleanSsid.length() > 32) cleanSsid = cleanSsid.substring(0, 32);
  String cleanPass = pass;
  if (cleanPass.length() > 64) cleanPass = cleanPass.substring(0, 64);

  // Move para slot 0 sem duplicar SSID existente
  DhWifiStore next;
  memset(&next, 0, sizeof(next));
  next.magic = DH_WIFI_MAGIC;
  strncpy(next.ssid[0], cleanSsid.c_str(), 32);
  strncpy(next.pass[0], cleanPass.c_str(), 64);
  next.count = 1;

  for (uint8_t i = 0; i < dhWifiStore.count && next.count < DH_WIFI_MAX_SAVED; i++) {
    if (dhWifiStore.ssid[i][0] == '\0') continue;
    if (strcmp(dhWifiStore.ssid[i], next.ssid[0]) == 0) continue;
    strncpy(next.ssid[next.count], dhWifiStore.ssid[i], 32);
    strncpy(next.pass[next.count], dhWifiStore.pass[i], 64);
    next.count++;
  }

  dhWifiStore = next;
  dhWifiCommitStore();
}

void dhWifiClearSaved() {
  memset(&dhWifiStore, 0, sizeof(dhWifiStore));
  dhWifiStore.magic = DH_WIFI_MAGIC;
  dhWifiStore.count = 0;
  dhWifiCommitStore();
}

uint8_t dhWifiScanNearby() {
  int n = WiFi.scanNetworks(false, false);
  dhScanCount = 0;
  if (n <= 0) {
    WiFi.scanDelete();
    return 0;
  }

  for (int i = 0; i < n; i++) {
    String s = WiFi.SSID(i);
    s.trim();
    if (s.length() == 0) continue;
    int8_t rssi = (int8_t)constrain(WiFi.RSSI(i), -100, -10);
    bool enc = (WiFi.encryptionType(i) != ENC_TYPE_NONE);

    // Deduplica mantendo sinal mais forte
    bool dup = false;
    for (uint8_t j = 0; j < dhScanCount; j++) {
      if (s.equals(dhScanList[j].ssid)) {
        if (rssi > dhScanList[j].rssi) {
          dhScanList[j].rssi = rssi;
          dhScanList[j].enc = enc;
        }
        dup = true;
        break;
      }
    }
    if (dup) continue;

    if (dhScanCount < DH_WIFI_MAX_SCAN) {
      strncpy(dhScanList[dhScanCount].ssid, s.c_str(), 32);
      dhScanList[dhScanCount].ssid[32] = '\0';
      dhScanList[dhScanCount].rssi = rssi;
      dhScanList[dhScanCount].enc = enc;
      dhScanCount++;
    } else {
      // Substitui o mais fraco se este for mais forte
      uint8_t worst = 0;
      for (uint8_t j = 1; j < dhScanCount; j++) {
        if (dhScanList[j].rssi < dhScanList[worst].rssi) worst = j;
      }
      if (rssi > dhScanList[worst].rssi) {
        strncpy(dhScanList[worst].ssid, s.c_str(), 32);
        dhScanList[worst].ssid[32] = '\0';
        dhScanList[worst].rssi = rssi;
        dhScanList[worst].enc = enc;
      }
    }
    yield();
  }

  // Ordena por sinal (mais forte primeiro)
  for (uint8_t i = 0; i < dhScanCount; i++) {
    for (uint8_t j = i + 1; j < dhScanCount; j++) {
      if (dhScanList[j].rssi > dhScanList[i].rssi) {
        DhScanNet tmp = dhScanList[i];
        dhScanList[i] = dhScanList[j];
        dhScanList[j] = tmp;
      }
    }
  }

  WiFi.scanDelete();
  return dhScanCount;
}

bool dhWifiTryConnectSingle(const char* ssid, const char* pass, unsigned long timeoutMs, DhWifiUiCallback uiCb, int basePct = 30) {
  if (dhIsPlaceholderSsid(ssid)) return false;

  WiFi.persistent(false);
  WiFi.setPhyMode(WIFI_PHY_MODE_11G);
  WiFi.setSleepMode(WIFI_NONE_SLEEP);
  WiFi.setOutputPower(17.5f);
  WiFi.setAutoReconnect(true);

  if (!dhWifiPortalActive) {
    WiFi.mode(WIFI_STA);
  } else {
    WiFi.mode(WIFI_AP_STA);
  }

  WiFi.disconnect(false);
  delay(120);
  WiFi.begin(ssid, pass ? pass : "");

  String sLabel = String(ssid);
  if (uiCb) uiCb("Conectando Wi-Fi...", sLabel, basePct);

  unsigned long st = millis();
  int dots = 0;
  while (WiFi.status() != WL_CONNECTED && (millis() - st) < timeoutMs) {
    if (dhWifiPortalActive) dhDnsServer.processNextRequest();
    delay(250);
    yield();
    dots = (dots + 1) % 4;
    String l = "Conectando";
    for (int i = 0; i < dots; i++) l += ".";
    int pct = basePct + (int)((millis() - st) * 45 / timeoutMs);
    if (uiCb) uiCb(l, sLabel, constrain(pct, 0, 95));
  }

  if (WiFi.status() == WL_CONNECTED) {
    dhWifiLastError = "";
    return true;
  }
  dhWifiLastError = "Nao conectou em " + sLabel;
  return false;
}

bool dhWifiConnectSavedOrFallback(const DhWifiFallback* fallbacks, size_t fbCount, DhWifiUiCallback uiCb, const char* mdnsHost) {
  // 1. Tenta primeiro as redes salvas na EEPROM (prioridade do usuario!)
  for (uint8_t i = 0; i < dhWifiStore.count; i++) {
    if (dhWifiStore.ssid[i][0] == '\0') continue;
    if (dhWifiTryConnectSingle(dhWifiStore.ssid[i], dhWifiStore.pass[i], 10000, uiCb, 25)) {
      if (mdnsHost && mdnsHost[0] != '\0') {
        if (MDNS.begin(mdnsHost)) MDNS.addService("http", "tcp", 80);
      }
      return true;
    }
  }

  // 2. Fallback para secrets.h (se preenchido)
  for (size_t i = 0; i < fbCount; i++) {
    if (dhIsPlaceholderSsid(fallbacks[i].ssid)) continue;
    if (dhWifiTryConnectSingle(fallbacks[i].ssid, fallbacks[i].password, 10000, uiCb, 45)) {
      if (mdnsHost && mdnsHost[0] != '\0') {
        if (MDNS.begin(mdnsHost)) MDNS.addService("http", "tcp", 80);
      }
      return true;
    }
  }

  return false;
}

void dhWifiStopPortal() {
  if (!dhWifiPortalActive) return;
  dhDnsServer.stop();
  WiFi.softAPdisconnect(true);
  WiFi.mode(WIFI_STA);
  dhWifiPortalActive = false;
}

void dhWifiStartPortal(const char* apName) {
  dhWifiApName = String(apName);
  WiFi.persistent(false);
  WiFi.disconnect(false);
  WiFi.mode(WIFI_AP_STA);
  delay(100);
  WiFi.softAP(apName);
  delay(150);
  dhDnsServer.setErrorReplyCode(DNSReplyCode::NoError);
  dhDnsServer.start(53, "*", WiFi.softAPIP());
  dhWifiPortalActive = true;
  dhWifiScanNearby();
}

// ======================== Pagina Web Dark-Mode Comercial (/wifi — 0 bytes RAM via PROGMEM!) ========================
static const char DH_WIFI_HTML[] PROGMEM = R"rawliteral(<!DOCTYPE html>
<html lang="pt-BR"><head>
<meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>DeskHub Wi-Fi Setup</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
body{font-family:-apple-system,Segoe UI,Roboto,sans-serif;background:#0d1017;color:#eef2fa;min-height:100vh;padding:16px;display:flex;justify-content:center}
.wrap{width:100%;max-width:420px}
.hdr{display:flex;align-items:center;justify-content:space-between;margin-bottom:14px}
.brand{font-size:20px;font-weight:800;letter-spacing:-0.3px}.brand span{color:#00d2ff}
.pill{font-size:11px;font-weight:700;padding:4px 10px;border-radius:999px;background:#161d2b;border:1px solid #28354d;color:#8ad8ff}
.card{background:#151a24;border:1px solid #263044;border-radius:14px;padding:14px;margin-bottom:12px}
.title{font-size:12px;font-weight:700;text-transform:uppercase;letter-spacing:.7px;color:#8d99b2;margin-bottom:10px;display:flex;justify-content:space-between;align-items:center}
.net{display:flex;align-items:center;justify-content:space-between;padding:10px 12px;border-radius:10px;background:#0f131b;border:1px solid #232c3f;margin-bottom:7px;cursor:pointer;transition:.15s}
.net:hover,.net.sel{border-color:#00d2ff;background:#131c2b}
.net-name{font-size:14px;font-weight:600;word-break:break-all}
.net-meta{font-size:11px;color:#8d99b2;display:flex;align-items:center;gap:6px;flex-shrink:0;margin-left:8px}
.sig{color:#22c55e;font-weight:700}.sig.mid{color:#f59e0b}.sig.low{color:#ef4444}
label{display:block;font-size:12px;color:#9aa7c2;margin:8px 0 4px}
input{width:100%;padding:10px 12px;border-radius:9px;border:1px solid #2c374f;background:#0d1017;color:#fff;font-size:14px;outline:none}
input:focus{border-color:#00d2ff}
.btn{width:100%;padding:11px;border:none;border-radius:9px;font-size:14px;font-weight:700;cursor:pointer;margin-top:10px}
.btn-p{background:linear-gradient(135deg,#00c6ff,#0072ff);color:#fff}
.btn-s{background:#1c2333;color:#cdd7eb;border:1px solid #2f3b54;font-size:12px;padding:6px 10px;width:auto;margin:0}
.btn-d{background:transparent;color:#f87171;border:1px solid #4c2329;font-size:12px;padding:8px;margin-top:8px}
.msg{margin-top:10px;padding:10px;border-radius:9px;font-size:13px;display:none;line-height:1.35}
.msg.ok{display:block;background:#0f2a1d;border:1px solid #1f6b43;color:#86efac}
.msg.err{display:block;background:#2b1216;border:1px solid #7f1d1d;color:#fca5a5}
.saved-chip{display:inline-block;font-size:11px;padding:3px 8px;border-radius:999px;background:#1d2536;color:#cbd5e1;margin:2px 4px 2px 0;cursor:pointer;border:1px solid #2e3a52}
.row{display:flex;gap:8px;align-items:center}
.eye{background:#1c2333;border:1px solid #2c374f;color:#cbd5e1;border-radius:9px;padding:10px 12px;cursor:pointer;font-size:12px;flex-shrink:0}
.note{font-size:11px;color:#78849e;margin-top:8px;line-height:1.35}
</style></head><body><div class="wrap">
<div class="hdr"><div class="brand">DeskHub <span>Wi-Fi</span></div><div class="pill" id="stPill">Conectando...</div></div>
<div class="card">
  <div class="title"><span>Redes 2.4 GHz Encontradas</span><button class="btn btn-s" onclick="scan()">Atualizar</button></div>
  <div id="netList"><div class="note">Buscando redes proximas...</div></div>
</div>
<div class="card">
  <div class="title"><span>Conectar Nova Rede</span></div>
  <label>Nome da rede (SSID 2.4 GHz)</label>
  <input id="ssid" placeholder="Toque numa rede acima ou digite" maxlength="32" autocomplete="off">
  <label>Senha do Wi-Fi</label>
  <div class="row"><input id="pass" type="password" placeholder="Digite a senha" maxlength="64"><button class="eye" type="button" onclick="toggleEye()">Ver</button></div>
  <button class="btn btn-p" id="saveBtn" onclick="saveWifi()">Salvar e Conectar</button>
  <div class="msg" id="msgBox"></div>
  <div class="note">O ESP8266 suporta redes <b>2.4 GHz</b> (WPA2-PSK). As ultimas 3 redes ficam salvas automaticamente na memoria do DeskHub.</div>
</div>
<div class="card" id="savedCard" style="display:none">
  <div class="title"><span>Redes Salvas na Memoria</span></div>
  <div id="savedList"></div>
  <button class="btn btn-d" onclick="forgetAll()">Esquecer todas as redes salvas</button>
</div>
</div>
<script>
function toggleEye(){const p=document.getElementById('pass');p.type=p.type==='password'?'text':'password';}
function showMsg(t,ok){const b=document.getElementById('msgBox');b.textContent=t;b.className='msg '+(ok?'ok':'err');}
function pick(s){document.getElementById('ssid').value=s;document.getElementById('pass').focus();document.querySelectorAll('.net').forEach(el=>el.classList.toggle('sel',el.dataset.s===s));}
async function scan(){
  const list=document.getElementById('netList');
  list.innerHTML='<div class="note">Escaneando redes 2.4 GHz...</div>';
  try{
    const r=await fetch('/wifi/scan');const d=await r.json();
    document.getElementById('stPill').textContent=d.apMode?'Modo Setup AP':(d.currentSsid?(d.currentSsid+' · '+d.ip):'Offline');
    if(!d.networks||!d.networks.length){list.innerHTML='<div class="note">Nenhuma rede 2.4 GHz encontrada. Clique em Atualizar.</div>';}
    else{
      list.innerHTML='';
      d.networks.forEach(n=>{
        const div=document.createElement('div');div.className='net';div.dataset.s=n.ssid;
        const sc=n.pct>=65?'':(n.pct>=35?'mid':'low');
        div.innerHTML='<div class="net-name"></div><div class="net-meta"><span>'+(n.enc?'&#128274;':'Aberta')+'</span><span class="sig '+sc+'">'+n.pct+'%</span></div>';
        div.querySelector('.net-name').textContent=n.ssid;
        div.onclick=()=>pick(n.ssid);
        list.appendChild(div);
      });
    }
    const sc=document.getElementById('savedCard'),sl=document.getElementById('savedList');
    if(d.saved&&d.saved.length){
      sc.style.display='block';sl.innerHTML='';
      d.saved.forEach(s=>{const sp=document.createElement('span');sp.className='saved-chip';sp.textContent=s;sp.onclick=()=>pick(s);sl.appendChild(sp);});
    }else sc.style.display='none';
  }catch(e){list.innerHTML='<div class="note">Erro ao escanear. Tente novamente.</div>';}
}
async function saveWifi(){
  const ssid=document.getElementById('ssid').value.trim();
  const password=document.getElementById('pass').value;
  if(!ssid){showMsg('Selecione ou digite o nome da rede Wi-Fi.',false);return;}
  const btn=document.getElementById('saveBtn');btn.disabled=true;btn.textContent='Salvando...';
  try{
    const r=await fetch('/wifi/save',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({ssid,password})});
    const d=await r.json();
    if(d.ok)showMsg('Salvo! O DeskHub esta conectando em "'+ssid+'". Confira o novo IP direto na tela do DeskHub!',true);
    else showMsg(d.error||'Falha ao salvar.',false);
  }catch(e){showMsg('Credenciais enviadas! Aguarde o DeskHub conectar e mostrar o IP na tela.',true);}
  finally{btn.disabled=false;btn.textContent='Salvar e Conectar';}
}
async function forgetAll(){
  if(!confirm('Apagar todas as redes salvas da memoria do DeskHub?'))return;
  await fetch('/wifi/forget',{method:'POST'});
  showMsg('Redes salvas apagadas da memoria.',true);scan();
}
scan();
</script></body></html>)rawliteral";

void dhWifiRegisterRoutes(ESP8266WebServer& srv) {
  auto cors = [&srv]() {
    srv.sendHeader("Access-Control-Allow-Origin", "*");
    srv.sendHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
    srv.sendHeader("Access-Control-Allow-Headers", "Content-Type");
  };

  srv.on("/wifi", HTTP_GET, [&srv]() {
    srv.send_P(200, "text/html", DH_WIFI_HTML);
  });

  srv.on("/wifi/scan", HTTP_GET, [&srv, cors]() {
    cors();
    dhWifiScanNearby();
    JsonDocument doc;
    doc["ok"] = true;
    doc["apMode"] = dhWifiPortalActive;
    doc["currentSsid"] = (WiFi.status() == WL_CONNECTED) ? WiFi.SSID() : "";
    doc["ip"] = (WiFi.status() == WL_CONNECTED) ? WiFi.localIP().toString() : WiFi.softAPIP().toString();
    doc["rssi"] = (WiFi.status() == WL_CONNECTED) ? WiFi.RSSI() : 0;

    JsonArray sv = doc["saved"].to<JsonArray>();
    for (uint8_t i = 0; i < dhWifiStore.count; i++) {
      if (dhWifiStore.ssid[i][0] != '\0') sv.add(dhWifiStore.ssid[i]);
    }
    JsonArray nets = doc["networks"].to<JsonArray>();
    for (uint8_t i = 0; i < dhScanCount; i++) {
      JsonObject o = nets.add<JsonObject>();
      o["ssid"] = dhScanList[i].ssid;
      o["rssi"] = dhScanList[i].rssi;
      o["pct"]  = dhRssiToPercent(dhScanList[i].rssi);
      o["enc"]  = dhScanList[i].enc;
    }
    String out;
    serializeJson(doc, out);
    srv.send(200, "application/json", out);
  });

  srv.on("/wifi/save", HTTP_POST, [&srv, cors]() {
    cors();
    String ssid = "", pass = "";
    if (srv.hasArg("plain")) {
      JsonDocument doc;
      if (!deserializeJson(doc, srv.arg("plain"))) {
        ssid = String(doc["ssid"] | "");
        pass = String(doc["password"] | "");
      }
    }
    if (ssid.length() == 0 && srv.hasArg("ssid")) {
      ssid = srv.arg("ssid");
      pass = srv.arg("password");
    }
    ssid.trim();
    if (ssid.length() == 0) {
      srv.send(400, "application/json", "{\"ok\":false,\"error\":\"SSID vazio\"}");
      return;
    }
    dhWifiSaveNetwork(ssid, pass);
    dhWifiPendingSsid = ssid;
    dhWifiPendingPass = pass;
    dhWifiPendingConnect = true;
    dhWifiActionAtMs = millis() + 450;
    srv.send(200, "application/json", "{\"ok\":true,\"message\":\"Conectando...\"}");
  });

  srv.on("/wifi/save", HTTP_OPTIONS, [&srv, cors]() { cors(); srv.send(204); });

  srv.on("/wifi/forget", HTTP_POST, [&srv, cors]() {
    cors();
    dhWifiClearSaved();
    srv.send(200, "application/json", "{\"ok\":true}");
  });
  srv.on("/wifi/forget", HTTP_OPTIONS, [&srv, cors]() { cors(); srv.send(204); });

  srv.on("/wifi/portal", HTTP_POST, [&srv, cors]() {
    cors();
    dhWifiPendingPortal = true;
    dhWifiActionAtMs = millis() + 350;
    srv.send(200, "application/json", "{\"ok\":true,\"ap\":\"" + dhWifiApName + "\"}");
  });
  srv.on("/wifi/portal", HTTP_OPTIONS, [&srv, cors]() { cors(); srv.send(204); });

  // Rotas de Captive Portal (Android / iOS / Windows abrem /wifi automaticamente!)
  auto redirectPortal = [&srv]() {
    if (dhWifiPortalActive) {
      srv.sendHeader("Location", String("http://") + WiFi.softAPIP().toString() + "/wifi", true);
      srv.send(302, "text/plain", "");
    } else {
      srv.send_P(200, "text/html", DH_WIFI_HTML);
    }
  };
  srv.on("/generate_204", HTTP_GET, redirectPortal);
  srv.on("/hotspot-detect.html", HTTP_GET, redirectPortal);
  srv.on("/fwlink", HTTP_GET, redirectPortal);
  srv.on("/connecttest.txt", HTTP_GET, redirectPortal);
  srv.onNotFound([&srv]() {
    if (dhWifiPortalActive) {
      srv.sendHeader("Location", String("http://") + WiFi.softAPIP().toString() + "/wifi", true);
      srv.send(302, "text/plain", "");
    } else {
      srv.send(404, "application/json", "{\"error\":\"not found\"}");
    }
  });
}
