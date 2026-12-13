/*
 * DeskHub Circle v1.0 — Circular Edition (Visor Redondo 1.28" IPS 240x240)
 * Hardware: ESP8266 (NodeMCU V3) @ 160 MHz + Display Redondo 1.28" SPI 240x240 (IC: GC9A01)
 *
 * Pinagem Plug-and-Play no NodeMCU V3 (7 fios, mesmos pinos SPI do v2.5!):
 *   VCC -> 3V3
 *   GND -> GND
 *   SCL -> D5 (GPIO14 / SPI SCK)
 *   SDA -> D7 (GPIO13 / SPI MOSI)
 *   DC  -> D2 (GPIO4)
 *   CS  -> D8 (GPIO15)
 *   RST -> D1 (GPIO5)
 *
 * Prioridade automatica (Modo AUTO):
 *   0. Notificacoes pop-up (~5s) com anel regressivo ao redor de toda a borda
 *   1. Musica (YTM vermelho / Spotify verde):
 *        - spin (PADRAO REDONDO!): Capa circular Ø216 px preenchendo a tela + anel de progresso na borda!
 *        - vinyl: Disco LP grafico Ø196 px girando + selo + anel na borda
 *        - full: Card circular com capa 116x116 + logo + titulo/artista + anel externo
 *        - eq: Equalizador circular de 16 bandas + anel externo
 *        - lyrics: Letras sincronizadas centralizadas na area circular segura
 *   2. Discord (Prioridade 2): Emblema Clyde + ondas de voz + anel roxo/verde + canal/servidor/tempo
 *   3. Jogo (Prioridade 3): Anel de uso da GPU na borda + capa 120x120 + tempo + temp GPU
 *   4. Standby Smartwatch: Mostrador 60 ticks + arco vermelho de segundos + relogio 24h + clima + gato pixel-art
 *   + Monitor PC Automotivo: 3 arcos concentricos (CPU / GPU / RAM) + Temp GPU gigante no centro!
 */

#include <ESP8266WiFi.h>
#include <ESP8266WebServer.h>
#include <ESP8266HTTPClient.h>
#include <ESP8266mDNS.h>
#include <SPI.h>
#include <time.h>
#include <math.h>
#include <Adafruit_GFX.h>
#include <Adafruit_GC9A01A.h>
#include <ArduinoJson.h>
#include "secrets.h"
#include "wifi_portal.h"

// ======================== Pinagem Hardware ========================
#define TFT_CS           D8   // GPIO15
#define TFT_DC           D2   // GPIO4
#define TFT_RST          D1   // GPIO5
#define DISPLAY_ROTATION 0    // 0, 1, 2 ou 3 conforme a posicao fisica dos pinos na mesa

constexpr int16_t SCREEN_W = 240;
constexpr int16_t SCREEN_H = 240;
constexpr int16_t CX       = 120;
constexpr int16_t CY       = 120;

// ======================== Paleta RGB565 ========================
constexpr uint16_t COL_BG       = 0x0000;
constexpr uint16_t COL_CARD     = 0x10A2;
constexpr uint16_t COL_TEXT     = 0xFFFF;
constexpr uint16_t COL_MUTED    = 0xAD55;
constexpr uint16_t COL_TIME     = 0x8C71;
constexpr uint16_t COL_FRAME    = 0x3186;
constexpr uint16_t COL_BAR_BG   = 0x2124;
constexpr uint16_t COL_ACCENT   = 0xF949; // Vermelho YTM
constexpr uint16_t COL_ACCENT2  = 0xFB8C; // Coral YTM
constexpr uint16_t COL_SPOTIFY  = 0x1EAC; // Verde Spotify
constexpr uint16_t COL_SPOTIFY2 = 0x5F51; // Verde menta
constexpr uint16_t COL_DISCORD  = 0x5B3E; // Roxo Discord
constexpr uint16_t COL_DISCORD2 = 0x9C9F; // Lavanda Discord
constexpr uint16_t COL_STEAM    = 0x1CB8; // Azul Steam / Gaming
constexpr uint16_t COL_CYAN     = 0x06FF; // Ciano DeskHub / CPU
constexpr uint16_t COL_WHATSAPP = 0x268C; // Verde WhatsApp
constexpr uint16_t COL_SUN      = 0xFEA0; // Amarelo ouro
constexpr uint16_t COL_MOON     = 0xFFE8; // Lua
constexpr uint16_t COL_CLOUD    = 0xE71C; // Nuvem clara
constexpr uint16_t COL_CLOUD_DK = 0x9CF3; // Nuvem escura
constexpr uint16_t COL_RAIN     = 0x3DDF; // Chuva azul
constexpr uint16_t COL_BOLT     = 0xFFE0; // Raio
constexpr uint16_t COL_CAT_FUR  = 0x31AA;
constexpr uint16_t COL_CAT_EAR  = 0x6B6D;
constexpr uint16_t COL_CAT_PINK = 0xFB56;
constexpr uint16_t COL_FLOOR    = 0xDD4E;
constexpr uint16_t COL_POMO     = 0xFC60; // Laranja Pomodoro

// ======================== Geometria Circular ========================
constexpr int16_t MAX_COVER_DIM = 100; // 100x100 RGB565 = 20 KB
constexpr int16_t SPIN_D        = 216; // Disco gigante preenchendo o visor redondo!
constexpr float   SPIN_HALF     = (SPIN_D - 1) * 0.5f;
constexpr int16_t VINYL_R       = 96;  // LP grafico de 193 px!
constexpr uint8_t EQ_BANDS      = 16;

constexpr unsigned long PLAYING_DISCONNECT_MS    = 25000;
constexpr unsigned long PAUSED_IDLE_MS           = 45000;
constexpr unsigned long PAUSED_YIELD_ACTIVITY_MS = 6000;
constexpr unsigned long ACTIVITY_TIMEOUT_MS      = 35000;
constexpr unsigned long WEATHER_REFRESH_MS       = 900000;
constexpr unsigned long WEATHER_RETRY_MS         = 60000;

Adafruit_GC9A01A tft(TFT_CS, TFT_DC, TFT_RST);
ESP8266WebServer server(80);

// ======================== Enums & Structs ========================
enum DisplayMode {
  MODE_SPIN = 0, // Padrao ideal para tela redonda!
  MODE_FULL,
  MODE_VINYL,
  MODE_ART,
  MODE_EQ,
  MODE_LYRICS,
  MODE_SYS
};

enum ActiveScreen {
  SCR_CLOCK = 0,
  SCR_MUSIC,
  SCR_DISCORD,
  SCR_GAME,
  SCR_SYS,
  SCR_POMODORO,
  SCR_NOTIFY,
  SCR_VOLUME
};

enum ViewOverride {
  VIEW_AUTO = 0,
  VIEW_SYS,
  VIEW_CLOCK,
  VIEW_MUSIC,
  VIEW_DISCORD,
  VIEW_GAME,
  VIEW_POMODORO
};

struct TrackState {
  bool active = false;
  bool playing = false;
  bool isSpotify = false;
  String title = "";
  String artist = "";
  String lyricCurrent = "";
  String lyricNext = "";
  int position = 0;
  int duration = 0;
  String coverHash = "";
  int coverSize = MAX_COVER_DIM;
  DisplayMode mode = MODE_SPIN;
};

struct DiscordState {
  bool active = false;
  String channel = "";
  String server = "";
  bool camActive = false;
  int elapsed = 0;
  unsigned long lastUpdateMs = 0;
  unsigned long lastTickMs = 0;
};

struct GameState {
  bool active = false;
  String title = "";
  String platform = "Steam";
  int elapsed = 0;
  int totalHours = 0;
  int achUnlocked = 0;
  int achTotal = 0;
  String coverHash = "";
  int coverSize = MAX_COVER_DIM;
  unsigned long lastUpdateMs = 0;
  unsigned long lastTickMs = 0;
};

struct VolumeHudState {
  bool active = false;
  uint8_t level = 50;
  bool muted = false;
  unsigned long startedMs = 0;
  unsigned long durationMs = 1800;
  int lastRingDeg = -1;
};

struct PomodoroState {
  bool running = false;
  bool isBreak = false;
  int totalSec = 25 * 60;
  int remSec = 25 * 60;
  unsigned long lastTickMs = 0;
  int lastRingDeg = -1;
};

struct NotifyState {
  bool active = false;
  String app = "windows";
  String appName = "PC";
  String title = "";
  String body = "";
  unsigned long startedMs = 0;
  unsigned long durationMs = 5500;
  int lastRingDeg = -1;
};

struct SysStatsState {
  bool valid = false;
  uint8_t cpu = 0;
  uint8_t ram = 0;
  uint8_t gpu = 0;
  int gpuTemp = 0;
  unsigned long lastUpdateMs = 0;
};

struct WeatherState {
  bool hasLocation = false;
  bool hasWeather = false;
  float lat = -23.55f;
  float lon = -46.63f;
  long utcOffsetSec = -10800;
  float tempC = 0.0f;
  int weatherCode = -1;
  bool isDay = true;
  unsigned long lastFetchMs = 0;
};

// Gato Pixel-Art adaptado para corda segura do circulo (y = 132..192, x = 48..192)
constexpr int16_t CAT_GRID_W = 16;
constexpr int16_t CAT_GRID_H = 11;
constexpr int16_t CAT_SCALE  = 3;
constexpr int16_t CAT_W      = CAT_GRID_W * CAT_SCALE; // 48 px
constexpr int16_t CAT_H      = CAT_GRID_H * CAT_SCALE; // 33 px
constexpr int16_t FLOOR_Y    = 190;
constexpr int16_t CAT_BASE_Y = FLOOR_Y - CAT_H;        // y = 157..189
constexpr int16_t CAT_ZONE_Y = 128;                    // Blindagem abaixo do clima/relogio
constexpr int16_t CAT_MIN_X  = 46;                     // Margem segura contra a curva do vidro!
constexpr int16_t CAT_MAX_X  = 194;

const char SPR_SIT_1[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....","......#g###g....",
  "..#..#######.#..",".#....##y##y#...",".#...#######.#..",".#.....wwww.....",
  "..#...#wwww.....","...####www#.....","...####w###w...."
};
const char SPR_SIT_WAG[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....","......#g###g....",
  ".#...#######.#..",".#....##y##y#...","..#..#######.#..","..#....wwww.....",
  "..#...#wwww.....","...####www#.....","...####w###w...."
};
const char SPR_SIT_BLINK[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....","......#g###g....",
  "..#..#######.#..",".#....#######...",".#...#######.#..",".#.....wwww.....",
  "..#...#wwww.....","...####www#.....","...####w###w...."
};
const char SPR_MEOW[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","......##...#....","..#...#g###g....",".#...#######.#..",
  ".#....##y##y#...",".#...####p##.#..","..#....wwww.....","..#...#wwww.....",
  "...####www#.....","...####www#.....","...####w###w...."
};
const char SPR_STAND[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","......##...#....",".#....#g###g....",".#...#######.#..",
  ".#....##y##y#...","..#..#######.#..","..#...#wwww.....","...#####www#....",
  "...#########....","...#.#...#.#....","...w.w...w.w...."
};
const char SPR_WALK_1[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","......##...#....","..#...#g###g....",".#...#######.#..",
  ".#....##y##y#...","..#..#######.#..","..#...#wwww.....","...#####www#....",
  "...#########....","..#...#.#...#...","..w...w.w...w..."
};
const char SPR_WALK_2[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","......##...#....",".#....#g###g....",".#...#######.#..",
  "..#...##y##y#...","..#..#######.#..","..#...#wwww.....","...#####www#....",
  "...#########....","....#.#..#.#....","....w.w..w.w...."
};
const char SPR_FRONT[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","....##....##....","....#g####g#....",
  "...##########...","....#y####y#....","...##########...",".....#wwww#.....",
  ".....#wwww#.....",".....#w##w#.....",".....ww##ww....."
};
const char SPR_BACK[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","....##....##....","....########....",
  "....########....","....###..###....","....###..###....","....###..###....",
  "....###..###....","....###..###....","....w######w...."
};
const char SPR_SLEEP_1[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","................","................",
  "................","........#..#....",".......#g##g#...","...##########...",
  "..###########...",".####www#####...","..###wwwwww##..."
};
const char SPR_SLEEP_2[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","................","................",
  "................","................","........#..#....","...####g##g##...",
  "..###########...",".####www#####...","..###wwwwww##..."
};
const char SPR_PLAY_PAW[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....",".#....#g###g....",
  ".#...#######.#..","..#...##y##y#...","..#..#######.#..","..#....wwww..w..",
  "...#####www#w...","...####www#.....","...w##w###......"
};
const char SPR_STRETCH[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","..#.............",".#..............",".#..............",
  "..#.............","..###...##..#...","..####..#g##g...","..#########.#...",
  "..###..#y#y##...","..#.#...wwww....","..w.w....wwww..."
};
const char SPR_GROOM_1[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....","......#g###g....",
  "..#..#######.#..",".#....#####w#...",".#...####pww.#..",".#.....wwww.....",
  "..#...#wwww.....","...####www#.....","...####w###w...."
};
const char SPR_GROOM_2[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "................","................","......##...#....","......#g###g....",
  "..#..#######.#..",".#....##y##y#...",".#...#####ww.#..",".#.....wwww.....",
  "..#...#wwww.....","...####www#.....","...####w###w...."
};
const char SPR_JUMP[CAT_GRID_H][CAT_GRID_W + 1] PROGMEM = {
  "......##...#....","......#g###g....",".#...#######.#..",".#....##y##y#...",
  "..#..#######.#..","..#....wwww.....","...#####www#....","...#########....",
  "..#.#.....#.#...","..w.w.....w.w...","................"
};

enum CatAction {
  CAT_SIT = 0, CAT_STAND, CAT_WALK, CAT_MEOW, CAT_SPIN,
  CAT_PLAY, CAT_SLEEP, CAT_STRETCH, CAT_GROOM, CAT_JUMP,
  CAT_BUTTERFLY, CAT_PET
};

struct CatState {
  CatAction action = CAT_SIT;
  int16_t x = 96;
  int16_t yOffset = 0;
  int16_t prevX = 96;
  int16_t prevYOffset = 0;
  bool facingLeft = false;
  uint8_t step = 0;
  unsigned long lastFrameMs = 0;
  unsigned long actionEndMs = 0;
  int8_t walkDir = 1;
  int16_t ballX = 148;
  int16_t ballY = FLOOR_Y - 5;
  int8_t ballVx = 4;
  int8_t ballVy = -4;
  bool ballVisible = false;
  int16_t prevBallX = -10;
  int16_t prevBallY = -10;
};

// ======================== Instancias & Globais ========================
TrackState track;
DiscordState discord;
GameState game;
NotifyState notify;
SysStatsState sysStats;
WeatherState weather;
CatState cat;
VolumeHudState volHud;
PomodoroState pomo;

ActiveScreen currentScreen = SCR_CLOCK;
ViewOverride viewOverride = VIEW_AUTO;
unsigned long lastViewChangeMs = 0;

bool needModeReset    = false;
bool needHeaderRedraw = false;
bool needTitleRedraw  = false;
bool needArtistRedraw = false;
bool needCoverRedraw  = false;
bool needLyricsRedraw = false;
bool needSpinFrame    = false;
bool needRingRedraw   = false;
bool needDiscordReset = false;
bool needGameReset    = false;
bool needSysRedraw    = false;
bool needNotifyDraw   = false;
bool needVolDraw      = false;
bool needPomoRedraw   = false;

unsigned long lastHttpActivityMs = 0;
unsigned long pausedSinceMs = 0;
unsigned long lastTickMs = 0;

int titleScrollOffset = 0;
int artistScrollOffset = 0;
unsigned long lastScrollMs = 0;
unsigned long titlePauseUntilMs = 0;
unsigned long artistPauseUntilMs = 0;

alignas(4) uint16_t coverBuf[MAX_COVER_DIM * MAX_COVER_DIM];
bool hasCoverData = false;
int storedCoverW = 0;
int storedCoverH = 0;
String storedCoverHash = "";

int16_t spinHalfW[SPIN_D];
float spinAngleRad = 0.0f;
unsigned long lastSpinMs = 0;
int lastRingDeg = -1;

uint8_t eqCur[EQ_BANDS];
uint8_t eqTarget[EQ_BANDS];
uint8_t eqPeak[EQ_BANDS];
unsigned long lastEqMs = 0;

int uploadW = MAX_COVER_DIM, uploadH = MAX_COVER_DIM;
int uploadRow = 0, uploadCol = 0;
bool uploadHasHiByte = false, coverUploadActive = false;
uint8_t uploadHiByte = 0;

// Caches incrementais (zero flicker!)
int lastSysCpuDeg = -1, lastSysGpuDeg = -1, lastSysRamDeg = -1;
int lastSysCpu = -1, lastSysRam = -1, lastSysGpu = -1, lastSysTemp = -999;
bool lastSysValid = false;
int lastGameGpuDeg = -1, lastGameTemp = -999;
unsigned long lastDiscordWaveMs = 0;
uint8_t discordWavePhase = 0;
uint8_t discordBarPrev[8] = {0};

String lastClockHM = "";
int lastClockSec = -1;
int lastRenderedMday = -1;
bool weatherDirty = true;
bool bootFrameDrawn = false;
const char* const WEEKDAYS_EN[7] = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };

// ======================== Utilitarios & Primitivas Circulares ========================
inline uint16_t themeAccent()  { return track.isSpotify ? COL_SPOTIFY  : COL_ACCENT;  }
inline uint16_t themeAccent2() { return track.isSpotify ? COL_SPOTIFY2 : COL_ACCENT2; }
inline bool hasMusicCoverReady() {
  return hasCoverData && storedCoverW > 0 && storedCoverH > 0 &&
    !storedCoverHash.startsWith("steam_") && !storedCoverHash.startsWith("game_");
}

void initSpinMask() {
  const float r2 = SPIN_HALF * SPIN_HALF;
  for (int i = 0; i < SPIN_D; i++) {
    float dy = (float)i - SPIN_HALF;
    float rem = r2 - dy * dy;
    spinHalfW[i] = (rem > 0.0f) ? (int16_t)floorf(sqrtf(rem)) : 0;
  }
}

DisplayMode parseDisplayMode(const char* modeStr) {
  if (!modeStr) return MODE_SPIN;
  if (strcmp(modeStr, "spin") == 0)   return MODE_SPIN;
  if (strcmp(modeStr, "vinyl") == 0)  return MODE_VINYL;
  if (strcmp(modeStr, "art") == 0)    return MODE_ART;
  if (strcmp(modeStr, "eq") == 0)     return MODE_EQ;
  if (strcmp(modeStr, "lyrics") == 0) return MODE_LYRICS;
  if (strcmp(modeStr, "sys") == 0)    return MODE_SYS;
  return MODE_FULL;
}

String formatTime(int totalSeconds) {
  if (totalSeconds < 0) totalSeconds = 0;
  char buf[12];
  snprintf(buf, sizeof(buf), "%d:%02d", totalSeconds / 60, totalSeconds % 60);
  return String(buf);
}

String formatDurationLong(int secs) {
  if (secs < 0) secs = 0;
  int h = secs / 3600, m = (secs % 3600) / 60, s = secs % 60;
  char buf[16];
  if (h > 0) snprintf(buf, sizeof(buf), "%dh%02d", h, m);
  else snprintf(buf, sizeof(buf), "%d:%02d", m, s);
  return String(buf);
}

// Desenha arco circular incremental (rIn..rOut) -> base do design Smartwatch / Gauge!
void drawArcIncremental(int16_t rIn, int16_t rOut, int targetDeg, int& cachedDeg, uint16_t activeCol, uint16_t trackCol, bool forceFull) {
  targetDeg = constrain(targetDeg, 0, 360);
  if (!forceFull && targetDeg == cachedDeg) return;
  int startDeg = forceFull ? 0 : min(cachedDeg, targetDeg);
  int endDeg   = forceFull ? 360 : max(cachedDeg, targetDeg);
  if (startDeg < 0) startDeg = 0;

  for (int deg = startDeg; deg < endDeg; deg++) {
    uint16_t col = (deg < targetDeg) ? activeCol : trackCol;
    float rad = (deg - 90) * 0.0174532925f;
    float cs = cosf(rad), sn = sinf(rad);
    for (int r = rIn; r <= rOut; r++) {
      int16_t px = CX + (int16_t)roundf(cs * r);
      int16_t py = CY + (int16_t)roundf(sn * r);
      if (px >= 0 && px < SCREEN_W && py >= 0 && py < SCREEN_H) tft.drawPixel(px, py, col);
    }
    if ((deg & 31) == 31) yield();
  }
  cachedDeg = targetDeg;
}

// Calcula largura segura (corda) dentro do circulo para qualquer linha Y!
int16_t safeChordWidth(int16_t y, int16_t marginR = 108) {
  int16_t dy = abs(y - CY);
  if (dy >= marginR) return 40;
  return (int16_t)(2.0f * sqrtf((float)(marginR * marginR - dy * dy)));
}

void drawRoundCenteredLine(const String& text, int scrollOffset, int16_t y, uint16_t color, uint8_t size = 1) {
  int16_t charW = 6 * size;
  int16_t charH = 8 * size;
  int16_t chordW = safeChordWidth(y + charH / 2, 108);
  int maxChars = max(6, (int)(chordW / charW));
  int16_t boxX = CX - chordW / 2;
  tft.fillRect(boxX, y, chordW, charH + 1, COL_BG);
  tft.setTextSize(size);
  tft.setTextColor(color, COL_BG);

  if ((int)text.length() <= maxChars) {
    int16_t x = CX - ((int)text.length() * charW) / 2;
    tft.setCursor(x, y);
    tft.print(text);
    return;
  }

  String looped = text + "   -   " + text;
  int cycle = text.length() + 7;
  String slice = looped.substring(scrollOffset % cycle, (scrollOffset % cycle) + maxChars);
  tft.setCursor(CX - (maxChars * charW) / 2, y);
  tft.print(slice);
}

void drawRoundWrapped(const String& text, int16_t startY, int maxLines, uint8_t size, uint16_t color, int16_t boxW = 176, int16_t boxH = 0) {
  int16_t charW = 6 * size;
  int16_t lineH = 8 * size + 4;
  int maxCols = max(6, (int)(boxW / charW));

  String lines[6];
  int lineCount = 0;
  String rem = text; rem.trim();
  while (rem.length() > 0 && lineCount < maxLines && lineCount < 6) {
    if ((int)rem.length() <= maxCols) { lines[lineCount++] = rem; break; }
    int cut = rem.lastIndexOf(' ', maxCols);
    if (cut <= 0) cut = maxCols;
    lines[lineCount] = rem.substring(0, cut); lines[lineCount].trim();
    lineCount++;
    rem = rem.substring(cut); rem.trim();
  }
  if (lineCount == 0) return;

  int16_t totalH = (lineCount - 1) * lineH + (8 * size);
  int16_t y0 = (boxH > totalH) ? (startY + (boxH - totalH) / 2) : startY;
  tft.setTextSize(size);
  tft.setTextColor(color, COL_BG);
  for (int i = 0; i < lineCount; i++) {
    int16_t x = CX - ((int)lines[i].length() * charW) / 2;
    tft.setCursor(x, y0 + i * lineH);
    tft.print(lines[i]);
  }
}

void drawScaledCoverCentered(int16_t cy, int16_t dim, uint16_t borderCol, bool isGame) {
  int16_t x0 = CX - dim / 2;
  int16_t y0 = cy - dim / 2;
  tft.drawRect(x0 - 1, y0 - 1, dim + 2, dim + 2, borderCol);

  bool ready = isGame
    ? (hasCoverData && storedCoverW > 0 && storedCoverH > 0 && storedCoverHash == game.coverHash && game.coverHash.length() > 0)
    : hasMusicCoverReady();
  if (!ready) {
    tft.fillRect(x0, y0, dim, dim, COL_CARD);
    if (isGame) {
      tft.fillCircle(CX, cy, 22, COL_STEAM);
      tft.fillRoundRect(CX - 12, cy - 7, 24, 14, 4, COL_TEXT);
      tft.fillCircle(CX - 5, cy, 2, COL_STEAM);
      tft.fillCircle(CX + 5, cy - 2, 2, COL_STEAM);
    } else {
      tft.fillCircle(CX, cy, 22, themeAccent());
      tft.fillTriangle(CX - 5, cy - 10, CX - 5, cy + 10, CX + 11, cy, COL_TEXT);
    }
    return;
  }

  alignas(4) uint16_t rowBuf[144];
  int16_t d = min(dim, (int16_t)140);
  for (int dy = 0; dy < d; dy++) {
    int sy = (dy * storedCoverH) / d;
    const uint16_t* srcLine = &coverBuf[sy * storedCoverW];
    for (int dx = 0; dx < d; dx++) {
      rowBuf[dx] = srcLine[(dx * storedCoverW) / d];
    }
    tft.drawRGBBitmap(x0, y0 + dy, rowBuf, d, 1);
    if ((dy & 15) == 15) yield();
  }
}

uint16_t colorForApp(const String& app) {
  if (app == "discord")  return COL_DISCORD;
  if (app == "steam" || app == "game") return COL_STEAM;
  if (app == "whatsapp") return COL_WHATSAPP;
  return COL_CYAN;
}

uint16_t colorForLoad(uint8_t pct) {
  if (pct >= 85) return COL_ACCENT;
  if (pct >= 60) return COL_SUN;
  return COL_SPOTIFY;
}

void drawPlayerLogo(int16_t cx, int16_t cy, int16_t r = 8) {
  if (track.isSpotify) {
    tft.fillCircle(cx, cy, r, COL_SPOTIFY);
    tft.drawFastHLine(cx - 4, cy - 2, 9, COL_BG);
    tft.drawFastHLine(cx - 3, cy,     7, COL_BG);
    tft.drawFastHLine(cx - 2, cy + 2, 5, COL_BG);
  } else {
    tft.fillCircle(cx, cy, r, COL_ACCENT);
    tft.drawCircle(cx, cy, r - 2, COL_TEXT);
    tft.fillTriangle(cx - 2, cy - 3, cx - 2, cy + 3, cx + 3, cy, COL_TEXT);
  }
}

void drawAppLogo(const String& app, int16_t cx, int16_t cy, int16_t r = 9) {
  if (app == "discord") {
    tft.fillCircle(cx, cy, r, COL_DISCORD);
    tft.fillRoundRect(cx - 5, cy - 3, 11, 7, 2, COL_TEXT);
    tft.fillCircle(cx - 2, cy, 1, COL_DISCORD);
    tft.fillCircle(cx + 2, cy, 1, COL_DISCORD);
  } else if (app == "steam") {
    tft.fillCircle(cx, cy, r, COL_STEAM);
    tft.drawCircle(cx + 3, cy - 2, 3, COL_TEXT);
    tft.drawLine(cx - 4, cy + 3, cx + 1, cy - 1, COL_TEXT);
    tft.fillCircle(cx - 3, cy + 3, 2, COL_TEXT);
  } else if (app == "game") {
    tft.fillCircle(cx, cy, r, COL_STEAM);
    tft.fillRoundRect(cx - 5, cy - 3, 11, 6, 2, COL_TEXT);
    tft.drawPixel(cx - 3, cy, COL_STEAM);
    tft.drawPixel(cx + 3, cy, COL_STEAM);
  } else if (app == "whatsapp") {
    tft.fillCircle(cx, cy, r, COL_WHATSAPP);
    tft.drawCircle(cx, cy, r - 3, COL_TEXT);
    tft.drawLine(cx - 2, cy - 2, cx + 2, cy + 2, COL_TEXT);
  } else {
    tft.fillCircle(cx, cy, r, COL_CYAN);
    tft.fillRect(cx - 4, cy - 3, 9, 6, COL_TEXT);
  }
}

// ======================== MUSICA CIRCULAR (5 Modos Otimizados p/ 240x240 Redondo!) ========================
void drawMusicOuterRing(bool forceFull) {
  int deg = (track.duration > 0) ? (int)((long)track.position * 360 / track.duration) : 0;
  drawArcIncremental(113, 118, deg, lastRingDeg, themeAccent(), COL_BAR_BG, forceFull);
}

// 1. SPIN FULL-CIRCLE (Ø216 px preenchendo o vidro inteiro + anel na borda!)
void renderSpinFrame() {
  if (!hasMusicCoverReady()) return;
  alignas(4) uint16_t spinRow[SPIN_D + 4];
  const float scale = (storedCoverW * 0.5f) / SPIN_HALF;
  const int32_t cosFixed = (int32_t)(cosf(spinAngleRad) * scale * 1024.0f);
  const int32_t sinFixed = (int32_t)(sinf(spinAngleRad) * scale * 1024.0f);
  const int32_t srcCX = ((int32_t)storedCoverW << 9);
  const int32_t srcCY = ((int32_t)storedCoverH << 9);
  const int16_t topY = CY - (SPIN_D / 2);

  for (int ry = 0; ry < SPIN_D; ry++) {
    int hw = spinHalfW[ry];
    if (hw <= 0) continue;
    int dy = (int)roundf((float)ry - SPIN_HALF);
    int spanW = min((hw * 2) + 1, (int)SPIN_D);

    int32_t u = srcCX + (-hw) * cosFixed - dy * sinFixed;
    int32_t v = srcCY + (-hw) * sinFixed + dy * cosFixed;
    for (int k = 0; k < spanW; k++) {
      int sx = u >> 10;
      int sy = v >> 10;
      spinRow[k] = ((unsigned)sx < (unsigned)storedCoverW && (unsigned)sy < (unsigned)storedCoverH)
        ? coverBuf[sy * storedCoverW + sx] : COL_BG;
      u += cosFixed; v += sinFixed;
    }
    tft.drawRGBBitmap(CX - hw, topY + ry, spinRow, spanW, 1);
    if ((ry & 7) == 7) yield();
  }
}

void renderSpinLayout() {
  tft.fillScreen(COL_BG);
  lastRingDeg = -1;
  drawMusicOuterRing(true);
  if (hasMusicCoverReady()) renderSpinFrame();
  else {
    tft.fillCircle(CX, CY, 34, themeAccent());
    tft.fillTriangle(CX - 8, CY - 14, CX - 8, CY + 14, CX + 16, CY, COL_TEXT);
  }
}

// 2. VINYL FULL-CIRCLE (LP Grafico Ø193 px + anel de progresso na borda!)
void renderGraphicVinylFrame() {
  constexpr int16_t d = VINYL_R * 2 + 1;
  alignas(4) uint16_t vRow[d + 4];
  const int32_t cs = (int32_t)(cosf(spinAngleRad) * 256.0f);
  const int32_t sn = (int32_t)(sinf(spinAngleRad) * 256.0f);
  const int32_t r2Max = (int32_t)VINYL_R * VINYL_R;

  for (int dy = -VINYL_R; dy <= VINYL_R; dy++) {
    int32_t dy2 = (int32_t)dy * dy;
    int hw = (int)floorf(sqrtf((float)(r2Max - dy2)));
    if (hw <= 0) continue;
    int spanW = (hw * 2) + 1;
    for (int k = 0; k < spanW; k++) {
      int dx = k - hw;
      int32_t dist2 = (int32_t)dx * dx + dy2;
      uint16_t pix = 0x10A2;
      if (dist2 <= 64) pix = COL_BG;
      else if (dist2 <= 105) pix = COL_MUTED;
      else if (dist2 <= 1024) {
        int32_t rx = (dx * cs + dy * sn) >> 8;
        int32_t ry = (-dx * sn + dy * cs) >> 8;
        if (rx > 10 && abs(ry) <= 2) pix = COL_TEXT;
        else if (dist2 >= 860) pix = themeAccent2();
        else pix = themeAccent();
      } else if (dist2 >= 8650) pix = 0x4228;
      else {
        int32_t rx = (dx * cs + dy * sn) >> 8;
        int32_t ry = (-dx * sn + dy * cs) >> 8;
        bool inSheen = (abs(rx - ry) <= 10) && ((rx > 20 && ry > 20) || (rx < -20 && ry < -20));
        bool inGroove =
          (dist2 >= 7200 && dist2 <= 7450) || (dist2 >= 5500 && dist2 <= 5720) ||
          (dist2 >= 3900 && dist2 <= 4100) || (dist2 >= 2400 && dist2 <= 2580);
        if (inSheen) pix = 0x5AEB;
        else if (inGroove) pix = 0x2945;
      }
      vRow[k] = pix;
    }
    tft.drawRGBBitmap(CX - hw, CY + dy, vRow, spanW, 1);
    if ((dy & 15) == 15) yield();
  }
}

void renderVinylLayout() {
  tft.fillScreen(COL_BG);
  lastRingDeg = -1;
  drawMusicOuterRing(true);
  renderGraphicVinylFrame();
}

// 3. FULL CIRCULAR CARD (Anel externo + Capa 116x116 + Titulo/Artista/Tempo)
void drawFullRoundTime() {
  drawMusicOuterRing(false);
  String tStr = formatTime(track.position);
  char buf[10]; snprintf(buf, sizeof(buf), "%-6s", tStr.c_str());
  tft.setTextSize(1);
  tft.setTextColor(themeAccent(), COL_BG);
  tft.setCursor(CX - 16, 198);
  tft.print(buf);
}

void renderFullLayout() {
  tft.fillScreen(COL_BG);
  lastRingDeg = -1;
  drawMusicOuterRing(true);
  drawPlayerLogo(CX, 22, 8);
  drawScaledCoverCentered(96, 114, COL_FRAME, false);
  drawRoundCenteredLine(track.title, titleScrollOffset, 162, COL_TEXT, 1);
  drawRoundCenteredLine(track.artist, artistScrollOffset, 178, COL_MUTED, 1);
  drawFullRoundTime();
}

// 4. EQ CIRCULAR (16 bandas centralizadas dentro do circulo)
void renderEqLayout() {
  tft.fillScreen(COL_BG);
  lastRingDeg = -1;
  drawMusicOuterRing(true);
  drawPlayerLogo(CX, 24, 8);
  drawRoundCenteredLine(track.title, titleScrollOffset, 44, COL_TEXT, 2);
  drawRoundCenteredLine(track.artist, artistScrollOffset, 68, COL_MUTED, 1);
  for (uint8_t i = 0; i < EQ_BANDS; i++) {
    eqCur[i] = 4; eqTarget[i] = track.playing ? random(18, 72) : 4; eqPeak[i] = 4;
  }
  drawFullRoundTime();
}

void updateEqAnimation() {
  unsigned long now = millis();
  if (now - lastEqMs < 60) return;
  lastEqMs = now;
  constexpr int16_t eqBaseY = 178;
  constexpr int16_t eqMaxH  = 86;
  constexpr int16_t barW    = 8;
  constexpr int16_t gap     = 3;
  constexpr int16_t startX  = 34; // 16*11 - 3 = 173 px -> seguro dentro do circulo!

  const uint16_t eqLow = themeAccent(), eqMid = themeAccent2();
  const uint16_t eqTop = track.isSpotify ? COL_TEXT : COL_SUN;

  for (uint8_t i = 0; i < EQ_BANDS; i++) {
    if (track.playing) {
      if (abs((int)eqCur[i] - (int)eqTarget[i]) <= 6) {
        eqTarget[i] = constrain(random(10, 74) + ((i > 3 && i < 12) ? 14 : 0), 6, eqMaxH);
      }
      if (eqCur[i] < eqTarget[i]) eqCur[i] = min((int)eqTarget[i], (int)eqCur[i] + 8);
      else eqCur[i] = max((int)eqTarget[i], (int)eqCur[i] - 6);
    } else if (eqCur[i] > 4) eqCur[i] -= 4;

    if (eqCur[i] >= eqPeak[i]) eqPeak[i] = eqCur[i];
    else if (eqPeak[i] > 4) eqPeak[i] -= 2;

    int16_t x = startX + i * (barW + gap);
    int16_t topY = eqBaseY - eqCur[i];
    tft.fillRect(x, eqBaseY - eqMaxH - 4, barW, eqMaxH - eqCur[i] + 4, COL_BG);
    for (int16_t y = eqBaseY - 4; y >= topY; y -= 5) {
      int h = eqBaseY - y;
      tft.fillRect(x, y - 3, barW, 3, (h > 60) ? eqTop : ((h > 32) ? eqMid : eqLow));
    }
    if (eqPeak[i] > eqCur[i] + 3) tft.fillRect(x, eqBaseY - eqPeak[i] - 2, barW, 2, COL_TEXT);
  }
}

// 5. LYRICS CIRCULAR
void drawLyricsBodyOnly() {
  tft.fillRect(26, 48, 188, 146, COL_BG);
  if (track.lyricCurrent.length() > 0) {
    drawRoundWrapped(track.lyricCurrent, 54, 4, (track.lyricCurrent.length() <= 48) ? 2 : 1, COL_TEXT, 176, 86);
    tft.drawFastHLine(92, 144, 56, COL_FRAME);
    if (track.lyricNext.length() > 0) drawRoundWrapped(track.lyricNext, 152, 2, 1, COL_MUTED, 156, 36);
  } else {
    drawRoundWrapped(track.title, 62, 3, 2, COL_TEXT, 172, 72);
    tft.drawFastHLine(92, 140, 56, themeAccent());
    drawRoundWrapped(track.artist, 150, 2, 1, COL_MUTED, 156, 34);
  }
}

void renderLyricsLayout() {
  tft.fillScreen(COL_BG);
  lastRingDeg = -1;
  drawMusicOuterRing(true);
  drawPlayerLogo(CX, 24, 8);
  drawLyricsBodyOnly();
  drawFullRoundTime();
}

// ======================== DISCORD CIRCULAR (Prioridade 2) ========================
void drawDiscordTimerOnly() {
  String tStr = formatDurationLong(discord.elapsed);
  char buf[10]; snprintf(buf, sizeof(buf), "%-6s", tStr.c_str());
  tft.setTextSize(2);
  tft.setTextColor(COL_SPOTIFY, COL_BG);
  tft.setCursor(CX - ((int)tStr.length() * 12) / 2, 174);
  tft.print(buf);

  bool pulse = (discord.elapsed & 1) == 0;
  tft.fillCircle(144, 102, 6, pulse ? COL_SPOTIFY : 0x13A4);
}

void updateDiscordVoiceWave(bool force) {
  unsigned long now = millis();
  if (!force && (now - lastDiscordWaveMs < 110)) return;
  lastDiscordWaveMs = now;
  discordWavePhase++;

  static const uint8_t pat[8][4] = {
    { 6, 16, 24, 14 }, { 10, 22, 14, 24 }, { 8, 14, 26, 10 }, { 12, 24, 18, 20 },
    { 6, 18, 28, 16 }, { 12, 20, 16, 22 }, { 8, 12, 20, 12 }, { 10, 24, 26, 16 }
  };
  constexpr int16_t cy = 84;
  for (int i = 0; i < 4; i++) {
    uint8_t hL = pat[(discordWavePhase + i) & 7][i];
    uint8_t hR = pat[(discordWavePhase + 2 + (3 - i)) & 7][3 - i];
    int16_t xL = 32 + i * 12;
    int16_t xR = 166 + i * 12;
    uint16_t colL = (i >= 2) ? COL_SPOTIFY : COL_DISCORD2;
    uint16_t colR = (i <= 1) ? COL_SPOTIFY : COL_DISCORD2;

    if (force || hL != discordBarPrev[i]) {
      if (discordBarPrev[i] > hL) {
        int d = discordBarPrev[i] - hL;
        tft.fillRect(xL, cy - discordBarPrev[i], 6, d, COL_BG);
        tft.fillRect(xL, cy + hL, 6, d, COL_BG);
      }
      tft.fillRect(xL, cy - hL, 6, hL * 2, colL);
      discordBarPrev[i] = hL;
    }
    if (force || hR != discordBarPrev[4 + i]) {
      if (discordBarPrev[4 + i] > hR) {
        int d = discordBarPrev[4 + i] - hR;
        tft.fillRect(xR, cy - discordBarPrev[4 + i], 6, d, COL_BG);
        tft.fillRect(xR, cy + hR, 6, d, COL_BG);
      }
      tft.fillRect(xR, cy - hR, 6, hR * 2, colR);
      discordBarPrev[4 + i] = hR;
    }
  }
}

void renderDiscordScreen() {
  tft.fillScreen(COL_BG);
  memset(discordBarPrev, 0, sizeof(discordBarPrev));
  int dummy = -1;
  drawArcIncremental(114, 118, 360, dummy, COL_DISCORD, COL_BAR_BG, true);

  drawRoundCenteredLine(discord.camActive ? "DISCORD CAM" : "DISCORD VOZ", 0, 26, COL_DISCORD2, 1);

  tft.drawCircle(CX, 84, 30, COL_FRAME);
  tft.fillCircle(CX, 84, 27, COL_DISCORD);
  tft.fillRoundRect(CX - 15, 74, 30, 19, 6, COL_TEXT);
  tft.fillCircle(CX - 7, 84, 3, COL_DISCORD);
  tft.fillCircle(CX + 7, 84, 3, COL_DISCORD);
  tft.fillCircle(144, 102, 8, COL_BG);

  updateDiscordVoiceWave(true);
  drawRoundCenteredLine(discord.channel.length() > 0 ? discord.channel : String("Canal de Voz"), titleScrollOffset, 128, COL_TEXT, 2);
  drawRoundCenteredLine(discord.server.length() > 0 ? discord.server : String("Discord"), artistScrollOffset, 152, COL_DISCORD2, 1);
  drawDiscordTimerOnly();
  if (game.active && game.title.length() > 0) {
    drawRoundCenteredLine("JOGO: " + game.title, 0, 200, COL_STEAM, 1);
  }
}

// ======================== JOGO CIRCULAR (Prioridade 3 — Arco GPU na Borda!) ========================
void drawGameMetricsOnly(bool force) {
  int gDeg = sysStats.valid ? ((int)sysStats.gpu * 360 / 100) : 360;
  drawArcIncremental(114, 118, gDeg, lastGameGpuDeg, COL_STEAM, COL_BAR_BG, force);

  String tStr = formatDurationLong(game.elapsed);
  char tBuf[12]; snprintf(tBuf, sizeof(tBuf), "%-7s", tStr.c_str());
  tft.setTextSize(1);
  tft.setTextColor(COL_STEAM, COL_BG);
  tft.setCursor(CX - 48, 190);
  tft.print(tBuf);

  int temp = (sysStats.valid && sysStats.gpuTemp > 0) ? sysStats.gpuTemp : 0;
  if (force || temp != lastGameTemp) {
    lastGameTemp = temp;
    tft.fillRect(CX + 4, 188, 56, 12, COL_BG);
    if (temp > 0) {
      uint16_t tCol = (temp >= 80) ? COL_ACCENT : ((temp >= 68) ? COL_SUN : COL_SPOTIFY);
      char gBuf[12]; snprintf(gBuf, sizeof(gBuf), "GPU %dC", temp);
      tft.setTextColor(tCol, COL_BG);
      tft.setCursor(CX + 6, 190);
      tft.print(gBuf);
    }
  }
}

void renderGameScreen() {
  tft.fillScreen(COL_BG);
  lastGameGpuDeg = -1; lastGameTemp = -999;
  drawAppLogo((game.platform == "Steam") ? String("steam") : String("game"), CX, 22, 8);
  drawScaledCoverCentered(96, 116, COL_STEAM, true);
  drawRoundCenteredLine(game.title, titleScrollOffset, 166, COL_TEXT, 1);
  if (game.achTotal > 0 || game.totalHours > 0) {
    char sBuf[28];
    if (game.totalHours > 0 && game.achTotal > 0) {
      snprintf(sBuf, sizeof(sBuf), "%dh | %d/%d (%d%%)", game.totalHours, game.achUnlocked, game.achTotal,
        constrain(game.achUnlocked * 100 / game.achTotal, 0, 100));
    } else if (game.totalHours > 0) {
      snprintf(sBuf, sizeof(sBuf), "%dh Steam", game.totalHours);
    } else {
      snprintf(sBuf, sizeof(sBuf), "Conq: %d/%d", game.achUnlocked, game.achTotal);
    }
    drawRoundCenteredLine(String(sBuf), 0, 178, COL_SUN, 1);
  }
  drawGameMetricsOnly(true);
}

// ======================== MONITOR PC AUTOMOTIVO (3 Arcos Concentricos — Zero Flicker!) ========================
void renderSysMonitorScreen(bool clearAll) {
  if (clearAll || (sysStats.valid != lastSysValid)) {
    clearAll = true;
    lastSysValid = sysStats.valid;
    lastSysCpuDeg = lastSysGpuDeg = lastSysRamDeg = -1;
    lastSysCpu = lastSysRam = lastSysGpu = -1;
    lastSysTemp = -999;
    tft.fillScreen(COL_BG);
    drawRoundCenteredLine("DESKHUB PC", 0, 48, COL_CYAN, 1);
  }

  if (!sysStats.valid) {
    if (clearAll) drawRoundWrapped("Inicie o DeskHub Companion no PC", 92, 3, 1, COL_MUTED, 140, 56);
    return;
  }

  // 3 arcos concentricos: Externo = CPU, Meio = GPU, Interno = RAM!
  drawArcIncremental(112, 118, (int)sysStats.cpu * 360 / 100, lastSysCpuDeg, COL_CYAN,    COL_BAR_BG, clearAll);
  drawArcIncremental(100, 106, (int)sysStats.gpu * 360 / 100, lastSysGpuDeg, COL_SPOTIFY, COL_BAR_BG, clearAll);
  drawArcIncremental(88,  94,  (int)sysStats.ram * 360 / 100, lastSysRamDeg, COL_DISCORD2,COL_BAR_BG, clearAll);

  // Temperatura GPU gigante no centro!
  if (clearAll || sysStats.gpuTemp != lastSysTemp) {
    lastSysTemp = sysStats.gpuTemp;
    tft.fillRect(62, 66, 116, 34, COL_BG);
    char tBuf[10];
    if (sysStats.gpuTemp > 0) snprintf(tBuf, sizeof(tBuf), "%dC", sysStats.gpuTemp);
    else strcpy(tBuf, "PC OK");
    uint16_t tCol = (sysStats.gpuTemp >= 80) ? COL_ACCENT : ((sysStats.gpuTemp >= 68) ? COL_SUN : COL_TEXT);
    tft.setTextSize(3);
    tft.setTextColor(tCol, COL_BG);
    tft.setCursor(CX - ((int)strlen(tBuf) * 18) / 2, 70);
    tft.print(tBuf);
  }

  // Valores numericos compactos no centro inferior (zero flicker com largura fixa)
  if (clearAll || sysStats.cpu != lastSysCpu) {
    lastSysCpu = sysStats.cpu;
    char b[12]; snprintf(b, sizeof(b), "CPU %3u%%", sysStats.cpu);
    tft.setTextSize(1); tft.setTextColor(COL_CYAN, COL_BG);
    tft.setCursor(CX - 24, 112); tft.print(b);
  }
  if (clearAll || sysStats.gpu != lastSysGpu) {
    lastSysGpu = sysStats.gpu;
    char b[12]; snprintf(b, sizeof(b), "GPU %3u%%", sysStats.gpu);
    tft.setTextSize(1); tft.setTextColor(COL_SPOTIFY, COL_BG);
    tft.setCursor(CX - 24, 128); tft.print(b);
  }
  if (clearAll || sysStats.ram != lastSysRam) {
    lastSysRam = sysStats.ram;
    char b[12]; snprintf(b, sizeof(b), "RAM %3u%%", sysStats.ram);
    tft.setTextSize(1); tft.setTextColor(COL_DISCORD2, COL_BG);
    tft.setCursor(CX - 24, 144); tft.print(b);
  }
}

// ======================== NOTIFICACAO CIRCULAR (~5s com Anel Regressivo) ========================
void updateNotifyCountdownRing() {
  unsigned long elapsed = millis() - notify.startedMs;
  int remDeg = (elapsed < notify.durationMs)
    ? constrain((int)((long)(notify.durationMs - elapsed) * 360 / notify.durationMs), 0, 360) : 0;
  drawArcIncremental(114, 118, remDeg, notify.lastRingDeg, colorForApp(notify.app), COL_BAR_BG, false);
}

void renderNotifyOverlay() {
  uint16_t accent = colorForApp(notify.app);
  tft.fillScreen(COL_BG);
  notify.lastRingDeg = -1;
  drawArcIncremental(114, 118, 360, notify.lastRingDeg, accent, COL_BAR_BG, true);
  drawAppLogo(notify.app, CX, 32, 12);
  drawRoundCenteredLine(notify.appName.length() > 0 ? notify.appName : String("Notificacao"), 0, 52, accent, 1);
  tft.drawFastHLine(52, 66, 136, COL_FRAME);

  if (notify.title.length() > 0) {
    drawRoundWrapped(notify.title, 76, 2, 2, COL_TEXT, 168, 38);
    if (notify.body.length() > 0) drawRoundWrapped(notify.body, 122, 4, 1, COL_MUTED, 160, 62);
  } else if (notify.body.length() > 0) {
    drawRoundWrapped(notify.body, 82, 5, 1, COL_TEXT, 164, 96);
  }
}

// ======================== VOLUME HUD 360° (Anel completo no vidro redondo!) ========================
void renderVolumeHudRound(bool clearAll) {
  uint16_t ac = volHud.muted ? COL_ACCENT : COL_CYAN;
  if (clearAll) {
    tft.fillScreen(COL_BG);
    volHud.lastRingDeg = -1;
    drawRoundCenteredLine("VOLUME DO PC", 0, 56, COL_MUTED, 1);
  }
  int deg = volHud.muted ? 360 : constrain((int)volHud.level * 360 / 100, 0, 360);
  drawArcIncremental(108, 118, deg, volHud.lastRingDeg, ac, COL_BAR_BG, clearAll);

  // Icone de alto-falante centralizado acima da porcentagem
  tft.fillRect(88, 76, 64, 34, COL_BG);
  int16_t sx = 98, sy = 78;
  tft.fillRect(sx, sy + 7, 9, 14, ac);
  tft.fillTriangle(sx + 9, sy + 7, sx + 22, sy, sx + 22, sy + 28, ac);
  if (volHud.muted || volHud.level == 0) {
    tft.drawLine(sx + 28, sy + 7,  sx + 40, sy + 21, COL_ACCENT);
    tft.drawLine(sx + 40, sy + 7,  sx + 28, sy + 21, COL_ACCENT);
  } else {
    if (volHud.level >= 15) tft.drawFastVLine(sx + 28, sy + 10, 8, ac);
    if (volHud.level >= 45) tft.drawFastVLine(sx + 34, sy + 6,  16, ac);
    if (volHud.level >= 75) tft.drawFastVLine(sx + 40, sy + 2,  24, ac);
  }

  tft.fillRect(58, 118, 124, 34, COL_BG);
  char vBuf[10];
  if (volHud.muted) strcpy(vBuf, "MUTE");
  else snprintf(vBuf, sizeof(vBuf), "%u%%", volHud.level);
  tft.setTextSize(3);
  tft.setTextColor(volHud.muted ? COL_ACCENT : COL_TEXT, COL_BG);
  tft.setCursor(CX - ((int)strlen(vBuf) * 18) / 2, 122);
  tft.print(vBuf);
}

// ======================== POMODORO 360° CIRCULAR ========================
void drawPomoDigitsRound() {
  char buf[8];
  snprintf(buf, sizeof(buf), "%02d:%02d", pomo.remSec / 60, pomo.remSec % 60);
  tft.setTextSize(3);
  tft.setTextColor(COL_TEXT, COL_BG);
  tft.setCursor(CX - (5 * 18) / 2, 106);
  tft.print(buf);

  uint16_t ac = pomo.isBreak ? COL_SPOTIFY : COL_POMO;
  drawRoundCenteredLine(pomo.isBreak ? "PAUSA 5m" : "FOCO 25m", 0, 144, ac, 1);
  drawRoundCenteredLine(pomo.running ? "EM ANDAMENTO" : "PAUSADO", 0, 162, COL_MUTED, 1);
}

void drawPomoRingRound(bool force) {
  int deg = (pomo.totalSec > 0)
    ? constrain((int)((long)(pomo.totalSec - pomo.remSec) * 360 / pomo.totalSec), 0, 360) : 0;
  uint16_t ac = pomo.isBreak ? COL_SPOTIFY : COL_POMO;
  drawArcIncremental(108, 118, deg, pomo.lastRingDeg, ac, COL_BAR_BG, force);
}

void renderPomodoroScreenRound() {
  tft.fillScreen(COL_BG);
  pomo.lastRingDeg = -1;
  drawRoundCenteredLine("POMODORO", 0, 64, pomo.isBreak ? COL_SPOTIFY : COL_POMO, 2);
  drawPomoRingRound(true);
  drawPomoDigitsRound();
}

// ======================== STANDBY SMARTWATCH: 60 Ticks + Arco Segundos + Clima + Gato ========================
void drawWatchDialTicks() {
  for (int i = 0; i < 60; i++) {
    float rad = (i * 6 - 90) * 0.0174532925f;
    bool major = (i % 5) == 0;
    int r1 = major ? 105 : 109;
    int r2 = 112;
    tft.drawLine(CX + (int)roundf(cosf(rad) * r1), CY + (int)roundf(sinf(rad) * r1),
                 CX + (int)roundf(cosf(rad) * r2), CY + (int)roundf(sinf(rad) * r2),
                 major ? COL_MUTED : COL_FRAME);
  }
}

void drawWeatherMiniIcon(int16_t x, int16_t y, int code, bool isDay) {
  tft.fillRect(x - 2, y - 2, 26, 24, COL_BG);
  auto cloud = [&](int16_t cx, int16_t cy, uint16_t col) {
    tft.fillCircle(cx + 5, cy + 9, 4, col);
    tft.fillCircle(cx + 11, cy + 6, 5, col);
    tft.fillCircle(cx + 17, cy + 9, 4, col);
    tft.fillRect(cx + 5, cy + 8, 12, 5, col);
  };
  if (code == 0) {
    if (isDay) tft.fillCircle(x + 11, y + 10, 6, COL_SUN);
    else { tft.fillCircle(x + 11, y + 10, 6, COL_MOON); tft.fillCircle(x + 14, y + 8, 5, COL_BG); }
  } else if (code == 1 || code == 2) {
    if (isDay) tft.fillCircle(x + 7, y + 6, 4, COL_SUN);
    cloud(x + 1, y + 5, COL_CLOUD);
  } else if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82)) {
    cloud(x, y + 1, COL_CLOUD_DK);
    for (int i = 0; i < 3; i++) tft.drawLine(x + 5 + i * 5, y + 15, x + 3 + i * 5, y + 20, COL_RAIN);
  } else if (code >= 95) {
    cloud(x, y + 1, 0x6B4D);
    tft.fillTriangle(x + 11, y + 12, x + 7, y + 17, x + 12, y + 17, COL_BOLT);
  } else {
    cloud(x, y + 4, COL_CLOUD_DK);
  }
}

void drawDateAndWeatherBar() {
  weatherDirty = false;
  tft.fillRect(34, 88, 172, 28, COL_BG);
  time_t now = time(nullptr);
  String wday = "---", dayS = "--";
  if (now > 1700000000L) {
    struct tm* t = localtime(&now);
    wday = WEEKDAYS_EN[t->tm_wday % 7];
    char d[4]; snprintf(d, sizeof(d), "%02d", t->tm_mday);
    dayS = String(d);
    lastRenderedMday = t->tm_mday;
  }
  tft.setTextSize(2);
  tft.setTextColor(COL_MUTED, COL_BG); tft.setCursor(40, 94); tft.print(wday);
  tft.setTextColor(COL_TEXT,  COL_BG); tft.setCursor(80, 94); tft.print(dayS);
  tft.drawFastVLine(112, 92, 18, COL_FRAME);

  drawWeatherMiniIcon(118, 90, weather.weatherCode, weather.isDay);
  String tStr = weather.hasWeather ? String((int)roundf(weather.tempC)) : "--";
  tft.setTextSize(2);
  tft.setTextColor(COL_TEXT, COL_BG);
  tft.setCursor(146, 94); tft.print(tStr);
  int16_t dx = 146 + tStr.length() * 12 + 3;
  tft.drawCircle(dx, 97, 2, COL_TEXT);
  tft.setCursor(dx + 4, 94); tft.print("C");
}

void drawClockDigits(bool force) {
  time_t now = time(nullptr);
  char hm[8], ss[4];
  int secVal = 0;
  if (now > 1700000000L) {
    struct tm* t = localtime(&now);
    if (t->tm_mday != lastRenderedMday) weatherDirty = true;
    if (!force && t->tm_sec == lastClockSec) return;
    secVal = t->tm_sec;
    snprintf(hm, sizeof(hm), "%02d:%02d", t->tm_hour, t->tm_min);
    snprintf(ss, sizeof(ss), "%02d", secVal);
  } else {
    if (!force && lastClockHM == "--:--") return;
    strcpy(hm, "--:--"); strcpy(ss, "--");
  }

  // Arco vermelho de segundos na borda do vidro!
  drawArcIncremental(114, 118, secVal * 6, lastRingDeg, COL_ACCENT, COL_BAR_BG, force || (secVal == 0));

  String hmStr(hm);
  if (force || hmStr != lastClockHM) {
    tft.setTextSize(4);
    tft.setTextColor(COL_TEXT, COL_BG);
    tft.setCursor(44, 46);
    tft.print(hmStr);
    lastClockHM = hmStr;
  }

  tft.setTextSize(2);
  tft.setTextColor(COL_ACCENT, COL_BG);
  tft.setCursor(168, 56);
  tft.print(ss);
  lastClockSec = secVal;
}

// ======================== Gato Interativo na Area Circular Segura ========================
uint16_t catColorFromChar(char c) {
  switch (c) {
    case '#': return COL_CAT_FUR; case 'g': return COL_CAT_EAR;
    case 'y': return COL_SUN;     case 'w': return COL_TEXT;
    case 'p': return COL_CAT_PINK; default: return COL_BG;
  }
}

void drawCatFloor() {
  tft.fillRect(CAT_MIN_X, FLOOR_Y, CAT_MAX_X - CAT_MIN_X, 4, COL_BG);
  tft.fillRect(52,  FLOOR_Y, 12, 3, COL_FLOOR);
  tft.fillRect(70,  FLOOR_Y, 100, 3, COL_FLOOR);
  tft.fillRect(176, FLOOR_Y, 12, 3, COL_FLOOR);
}

void drawSafeFillRect(int16_t x, int16_t y, int16_t w, int16_t h, uint16_t col) {
  if (x < CAT_MIN_X) { w -= (CAT_MIN_X - x); x = CAT_MIN_X; }
  if (x + w > CAT_MAX_X) w = CAT_MAX_X - x;
  if (y < CAT_ZONE_Y) { h -= (CAT_ZONE_Y - y); y = CAT_ZONE_Y; }
  if (y + h > FLOOR_Y) h = FLOOR_Y - y;
  if (w <= 0 || h <= 0) return;
  tft.fillRect(x, y, w, h, col);
}

void clearCatHeadroom() { drawSafeFillRect(CAT_MIN_X, CAT_ZONE_Y, CAT_MAX_X - CAT_MIN_X, CAT_BASE_Y - CAT_ZONE_Y, COL_BG); }

void drawCatSprite(const char (*sprite)[CAT_GRID_W + 1], int16_t x, int16_t y, bool flipX) {
  x = constrain(x, CAT_MIN_X, CAT_MAX_X - CAT_W);
  if (y < CAT_ZONE_Y) y = CAT_ZONE_Y;
  int16_t prevY = CAT_BASE_Y + cat.prevYOffset;
  if (x > cat.prevX)      drawSafeFillRect(cat.prevX, prevY, x - cat.prevX, CAT_H, COL_BG);
  else if (x < cat.prevX) drawSafeFillRect(x + CAT_W, prevY, cat.prevX - x, CAT_H, COL_BG);
  if (y < prevY)          drawSafeFillRect(x, y + CAT_H, CAT_W, prevY - y, COL_BG);
  else if (y > prevY)     drawSafeFillRect(x, prevY, CAT_W, y - prevY, COL_BG);

  alignas(4) uint16_t rowPixels[CAT_W];
  for (int gy = 0; gy < CAT_GRID_H; gy++) {
    for (int gx = 0; gx < CAT_GRID_W; gx++) {
      int sx = flipX ? (CAT_GRID_W - 1 - gx) : gx;
      uint16_t col = catColorFromChar(pgm_read_byte(&sprite[gy][sx]));
      int b = gx * CAT_SCALE;
      rowPixels[b] = rowPixels[b + 1] = rowPixels[b + 2] = col;
    }
    int16_t py = y + gy * CAT_SCALE;
    for (int sy = 0; sy < CAT_SCALE; sy++) {
      if (py + sy >= CAT_ZONE_Y && py + sy < FLOOR_Y) tft.drawRGBBitmap(x, py + sy, rowPixels, CAT_W, 1);
    }
  }
  cat.prevX = x; cat.prevYOffset = y - CAT_BASE_Y;
}

void clearToy() {
  if (cat.prevBallX >= 0) {
    drawSafeFillRect(cat.prevBallX - 5, cat.prevBallY - 5, 11, 11, COL_BG);
    cat.prevBallX = -10; cat.prevBallY = -10;
  }
}

void startCatAction(CatAction nextAction) {
  clearCatHeadroom(); clearToy();
  cat.ballVisible = false; cat.yOffset = 0; cat.action = nextAction; cat.step = 0; cat.lastFrameMs = 0;
  unsigned long now = millis();
  switch (nextAction) {
    case CAT_SIT:     cat.actionEndMs = now + random(3800, 6500); break;
    case CAT_STAND:   cat.actionEndMs = now + random(1300, 2200); break;
    case CAT_WALK:
      cat.walkDir = (cat.x < 70) ? 1 : ((cat.x > 130) ? -1 : ((random(0, 2) == 0) ? 1 : -1));
      cat.facingLeft = (cat.walkDir < 0);
      cat.actionEndMs = now + random(2400, 4200); break;
    case CAT_MEOW:    cat.actionEndMs = now + 2200; break;
    case CAT_SPIN:    cat.actionEndMs = now + 2200; break;
    case CAT_PLAY:
      cat.ballVisible = true;
      cat.ballX = (cat.x > 100) ? (cat.x - 10) : (cat.x + CAT_W + 10);
      cat.ballY = FLOOR_Y - 5; cat.ballVx = (cat.x > 100) ? -4 : 4; cat.ballVy = -3;
      cat.actionEndMs = now + random(4800, 7200); break;
    case CAT_SLEEP:   cat.actionEndMs = now + random(7000, 11000); break;
    case CAT_STRETCH: cat.actionEndMs = now + 2400; break;
    case CAT_GROOM:   cat.actionEndMs = now + random(3200, 5000); break;
    case CAT_JUMP:    cat.actionEndMs = now + 2000; break;
    case CAT_BUTTERFLY:
      cat.ballVisible = true; cat.ballX = (cat.x > 100) ? 62 : 176; cat.ballY = 140;
      cat.ballVx = (cat.x > 100) ? 3 : -3; cat.actionEndMs = now + random(5000, 7200); break;
    case CAT_PET:     cat.actionEndMs = now + 3800; break;
  }
}

void updateCatAnimation() {
  unsigned long now = millis();
  if (now >= cat.actionEndMs) {
    if (cat.action == CAT_SLEEP) startCatAction(CAT_STRETCH);
    else if (cat.action == CAT_STRETCH) startCatAction(CAT_STAND);
    else {
      int r = random(0, 100);
      if (r < 16) startCatAction(CAT_SIT);
      else if (r < 32) startCatAction(CAT_WALK);
      else if (r < 44) startCatAction(CAT_MEOW);
      else if (r < 56) startCatAction(CAT_SPIN);
      else if (r < 70) startCatAction(CAT_PLAY);
      else if (r < 82) startCatAction(CAT_BUTTERFLY);
      else if (r < 90) startCatAction(CAT_GROOM);
      else startCatAction(CAT_SLEEP);
    }
  }

  unsigned long iv = (cat.action == CAT_PLAY || cat.action == CAT_BUTTERFLY) ? 140 : ((cat.action == CAT_SLEEP) ? 620 : 240);
  if (cat.lastFrameMs != 0 && (now - cat.lastFrameMs < iv)) return;
  cat.lastFrameMs = now; cat.step++;

  switch (cat.action) {
    case CAT_SIT:     drawCatSprite(((cat.step % 9) == 0) ? SPR_SIT_BLINK : (((cat.step & 1) == 1) ? SPR_SIT_WAG : SPR_SIT_1), cat.x, CAT_BASE_Y, cat.facingLeft); break;
    case CAT_STAND:   drawCatSprite(SPR_STAND, cat.x, CAT_BASE_Y, cat.facingLeft); break;
    case CAT_STRETCH: drawCatSprite(SPR_STRETCH, cat.x, CAT_BASE_Y, cat.facingLeft); break;
    case CAT_GROOM:   drawCatSprite(((cat.step & 1) == 0) ? SPR_GROOM_1 : SPR_GROOM_2, cat.x, CAT_BASE_Y, cat.facingLeft); break;
    case CAT_JUMP:    drawCatSprite(((cat.step & 1) == 1) ? SPR_JUMP : SPR_SIT_1, cat.x, CAT_BASE_Y + (((cat.step & 1) == 1) ? -8 : 0), cat.facingLeft); break;
    case CAT_WALK:
      cat.x += cat.walkDir * 4;
      if (cat.x <= CAT_MIN_X) { cat.x = CAT_MIN_X; cat.walkDir = 1; cat.facingLeft = false; }
      else if (cat.x >= CAT_MAX_X - CAT_W) { cat.x = CAT_MAX_X - CAT_W; cat.walkDir = -1; cat.facingLeft = true; }
      drawCatSprite(((cat.step & 1) == 0) ? SPR_WALK_1 : SPR_WALK_2, cat.x, CAT_BASE_Y, cat.facingLeft); break;
    case CAT_MEOW:
      drawCatSprite(((cat.step <= 5) && (cat.step & 1)) ? SPR_MEOW : SPR_SIT_1, cat.x, CAT_BASE_Y, cat.facingLeft);
      clearCatHeadroom();
      if (cat.step >= 1 && cat.step <= 5) {
        int16_t bx = constrain(cat.x + 8, CAT_MIN_X + 4, CAT_MAX_X - 40);
        tft.drawRoundRect(bx, 134, 35, 13, 3, COL_TEXT);
        tft.setTextSize(1); tft.setTextColor(COL_CAT_PINK, COL_BG); tft.setCursor(bx + 3, 137); tft.print("miau!");
      }
      break;
    case CAT_SPIN: {
      uint8_t p = cat.step % 4; int16_t h = ((cat.step & 1) == 1) ? -5 : 0;
      drawCatSprite((p == 0 || p == 2) ? SPR_STAND : ((p == 1) ? SPR_BACK : SPR_FRONT), cat.x, CAT_BASE_Y + h, p == 2); break;
    }
    case CAT_PLAY:
      clearToy();
      cat.ballX += cat.ballVx; cat.ballY += cat.ballVy; cat.ballVy += 1;
      if (cat.ballY < CAT_ZONE_Y + 6) { cat.ballY = CAT_ZONE_Y + 6; cat.ballVy = 1; }
      if (cat.ballY >= FLOOR_Y - 4)   { cat.ballY = FLOOR_Y - 4; cat.ballVy = -random(3, 5); }
      if (cat.ballX <= CAT_MIN_X + 4) { cat.ballX = CAT_MIN_X + 4; cat.ballVx = abs(cat.ballVx); }
      else if (cat.ballX >= CAT_MAX_X - 4) { cat.ballX = CAT_MAX_X - 4; cat.ballVx = -abs(cat.ballVx); }
      cat.facingLeft = (cat.ballX < cat.x + CAT_W / 2);
      if (abs(cat.ballX - (cat.x + CAT_W / 2)) > 30) {
        cat.x = constrain(cat.x + ((cat.ballX > cat.x + CAT_W / 2) ? 4 : -4), CAT_MIN_X, CAT_MAX_X - CAT_W);
        drawCatSprite(((cat.step & 1) == 0) ? SPR_WALK_1 : SPR_WALK_2, cat.x, CAT_BASE_Y, cat.facingLeft);
      } else {
        drawCatSprite(SPR_PLAY_PAW, cat.x, CAT_BASE_Y - 3, cat.facingLeft);
        if (abs(cat.ballX - (cat.x + CAT_W / 2)) < 24) { cat.ballVx = cat.facingLeft ? -4 : 4; cat.ballVy = -3; }
      }
      tft.fillCircle(cat.ballX, cat.ballY, 3, COL_ACCENT);
      cat.prevBallX = cat.ballX; cat.prevBallY = cat.ballY; break;
    case CAT_BUTTERFLY:
      clearToy();
      cat.ballX += cat.ballVx;
      cat.ballY = constrain(cat.ballY + (((cat.step & 2) == 0) ? -2 : 2), CAT_ZONE_Y + 6, 150);
      if (cat.ballX <= CAT_MIN_X + 6) { cat.ballX = CAT_MIN_X + 6; cat.ballVx = 3; }
      else if (cat.ballX >= CAT_MAX_X - 6) { cat.ballX = CAT_MAX_X - 6; cat.ballVx = -3; }
      cat.facingLeft = (cat.ballX < cat.x + CAT_W / 2);
      if (abs(cat.ballX - (cat.x + CAT_W / 2)) > 24) {
        cat.x = constrain(cat.x + ((cat.ballX > cat.x + CAT_W / 2) ? 4 : -4), CAT_MIN_X, CAT_MAX_X - CAT_W);
        drawCatSprite(((cat.step & 1) == 0) ? SPR_WALK_1 : SPR_WALK_2, cat.x, CAT_BASE_Y, cat.facingLeft);
      } else drawCatSprite(((cat.step % 3) == 1) ? SPR_JUMP : SPR_PLAY_PAW, cat.x, CAT_BASE_Y, cat.facingLeft);
      tft.fillRect(cat.ballX - 3, cat.ballY - 1, 2, 2, COL_RAIN);
      tft.fillRect(cat.ballX + 2, cat.ballY - 1, 2, 2, COL_RAIN);
      cat.prevBallX = cat.ballX; cat.prevBallY = cat.ballY; break;
    case CAT_SLEEP:
      drawCatSprite(((cat.step & 1) == 0) ? SPR_SLEEP_1 : SPR_SLEEP_2, cat.x, CAT_BASE_Y, cat.facingLeft);
      clearCatHeadroom();
      tft.setTextSize(1); tft.setTextColor(COL_MUTED, COL_BG);
      tft.setCursor(constrain(cat.x + 26, CAT_MIN_X + 4, CAT_MAX_X - 18), 144 - (cat.step % 3) * 4);
      tft.print("zZ"); break;
    case CAT_PET:
      drawCatSprite(((cat.step & 1) == 0) ? SPR_SIT_BLINK : SPR_SIT_WAG, cat.x, CAT_BASE_Y, cat.facingLeft);
      clearCatHeadroom();
      tft.setTextSize(1); tft.setTextColor(COL_CAT_PINK, COL_BG);
      tft.setCursor(constrain(cat.x + 8, CAT_MIN_X + 4, CAT_MAX_X - 36), 136);
      tft.print("prrr~"); break;
  }
}

void enterClockScreen() {
  currentScreen = SCR_CLOCK;
  needModeReset = needHeaderRedraw = needTitleRedraw = needArtistRedraw = false;
  needCoverRedraw = needLyricsRedraw = needSpinFrame = needRingRedraw = false;
  needDiscordReset = needGameReset = needSysRedraw = false;
  lastClockHM = ""; lastClockSec = -1; lastRenderedMday = -1; lastRingDeg = -1;
  tft.fillScreen(COL_BG);
  drawWatchDialTicks();
  drawClockDigits(true);
  drawDateAndWeatherBar();
  drawCatFloor();
  cat.prevX = cat.x; cat.prevYOffset = 0; cat.prevBallX = -10; cat.prevBallY = -10;
  startCatAction(CAT_SIT);
  updateCatAnimation();
}

// ======================== Boot Circular — DeskHub v3.0C Round ========================
int lastBootArcDeg = -1;

void drawBootStatus(const String& line1, const String& line2, int pct) {
  if (!bootFrameDrawn) {
    tft.fillScreen(COL_BG);
    lastBootArcDeg = -1;
    drawRoundCenteredLine("DESKHUB", 0, 56, COL_TEXT, 3);
    drawRoundCenteredLine("CIRCLE v1.0", 0, 88, COL_CYAN, 1);

    drawPlayerLogo(66,  118, 12);
    drawAppLogo("discord", 102, 118, 12);
    drawAppLogo("game",    138, 118, 12);
    drawAppLogo("pc",      174, 118, 12);
    bootFrameDrawn = true;
  }
  drawArcIncremental(113, 118, pct * 360 / 100, lastBootArcDeg, COL_CYAN, COL_BAR_BG, false);
  drawRoundCenteredLine(line1, 0, 148, COL_TEXT, 1);
  drawRoundCenteredLine(line2, 0, 166, COL_MUTED, 1);
}

// ======================== Prioridade Estrita & Servidor HTTP ========================
bool isDiscordActive(unsigned long now) { return discord.active && (now - discord.lastUpdateMs <= ACTIVITY_TIMEOUT_MS); }
bool isGameActive(unsigned long now)    { return game.active && (now - game.lastUpdateMs <= ACTIVITY_TIMEOUT_MS); }

bool isMusicPriorityActive(unsigned long now) {
  if (!track.active) return false;
  if (track.playing) {
    if (now - lastHttpActivityMs > PLAYING_DISCONNECT_MS) { track.playing = false; pausedSinceMs = now; return false; }
    return true;
  }
  unsigned long lim = (isDiscordActive(now) || isGameActive(now)) ? PAUSED_YIELD_ACTIVITY_MS : PAUSED_IDLE_MS;
  return !(pausedSinceMs > 0 && (now - pausedSinceMs > lim));
}

ActiveScreen computeAutoScreen(unsigned long now) {
  if (isMusicPriorityActive(now)) return SCR_MUSIC;
  if (isDiscordActive(now))       return SCR_DISCORD;
  if (isGameActive(now))          return SCR_GAME;
  return SCR_CLOCK;
}

ActiveScreen computeDesiredScreen(unsigned long now) {
  if (volHud.active) {
    if (now - volHud.startedMs >= volHud.durationMs) volHud.active = false;
    else return SCR_VOLUME;
  }
  if (notify.active) {
    if (now - notify.startedMs >= notify.durationMs) notify.active = false;
    else return SCR_NOTIFY;
  }
  switch (viewOverride) {
    case VIEW_SYS:      return SCR_SYS;
    case VIEW_CLOCK:    return SCR_CLOCK;
    case VIEW_POMODORO: return SCR_POMODORO;
    case VIEW_MUSIC:    if (isMusicPriorityActive(now)) return SCR_MUSIC;   viewOverride = VIEW_AUTO; break;
    case VIEW_DISCORD:  if (isDiscordActive(now))       return SCR_DISCORD; viewOverride = VIEW_AUTO; break;
    case VIEW_GAME:     if (isGameActive(now))          return SCR_GAME;    viewOverride = VIEW_AUTO; break;
    case VIEW_AUTO: default: break;
  }
  return computeAutoScreen(now);
}

void cycleNextView(unsigned long now) {
  ViewOverride ring[6]; int count = 0;
  if (isMusicPriorityActive(now)) ring[count++] = VIEW_MUSIC;
  if (isDiscordActive(now))       ring[count++] = VIEW_DISCORD;
  if (isGameActive(now))          ring[count++] = VIEW_GAME;
  ring[count++] = VIEW_SYS; ring[count++] = VIEW_POMODORO; ring[count++] = VIEW_CLOCK;

  ViewOverride cur = VIEW_CLOCK;
  if (currentScreen == SCR_MUSIC) cur = VIEW_MUSIC;
  else if (currentScreen == SCR_DISCORD) cur = VIEW_DISCORD;
  else if (currentScreen == SCR_GAME) cur = VIEW_GAME;
  else if (currentScreen == SCR_SYS) cur = VIEW_SYS;
  else if (currentScreen == SCR_POMODORO) cur = VIEW_POMODORO;

  int idx = 0; for (int i = 0; i < count; i++) if (ring[i] == cur) { idx = i; break; }
  ViewOverride chosen = ring[(idx + 1) % count];
  ActiveScreen autoTarget = computeAutoScreen(now);
  bool matchesAuto = (chosen == VIEW_MUSIC && autoTarget == SCR_MUSIC) ||
    (chosen == VIEW_DISCORD && autoTarget == SCR_DISCORD) ||
    (chosen == VIEW_GAME && autoTarget == SCR_GAME) ||
    (chosen == VIEW_CLOCK && autoTarget == SCR_CLOCK);
  viewOverride = matchesAuto ? VIEW_AUTO : chosen;
}

const char* screenNameStr(ActiveScreen s) {
  switch (s) {
    case SCR_MUSIC: return "music"; case SCR_DISCORD: return "discord";
    case SCR_GAME: return "game"; case SCR_SYS: return "sys";
    case SCR_POMODORO: return "pomodoro"; case SCR_VOLUME: return "volume";
    case SCR_NOTIFY: return "notify"; default: return "clock";
  }
}

void syncNtpClock() { configTime(weather.utcOffsetSec, 0, "a.ntp.br", "pool.ntp.org", "time.nist.gov"); }
bool fetchLocationByIp() {
  WiFiClient client; HTTPClient http; http.setTimeout(4000);
  if (!http.begin(client, "http://ip-api.com/json/?fields=status,lat,lon,offset")) return false;
  int code = http.GET(); bool ok = false;
  if (code == HTTP_CODE_OK) {
    JsonDocument doc;
    if (!deserializeJson(doc, http.getString()) && strcmp(doc["status"] | "", "success") == 0) {
      weather.lat = doc["lat"] | weather.lat; weather.lon = doc["lon"] | weather.lon;
      weather.utcOffsetSec = doc["offset"] | weather.utcOffsetSec; weather.hasLocation = true; ok = true; syncNtpClock();
    }
  }
  http.end(); return ok;
}
bool fetchWeatherNow() {
  if (!weather.hasLocation) fetchLocationByIp();
  WiFiClient client; HTTPClient http; http.setTimeout(5000);
  char url[160];
  snprintf(url, sizeof(url), "http://api.open-meteo.com/v1/forecast?latitude=%.4f&longitude=%.4f&current=temperature_2m,weather_code,is_day", weather.lat, weather.lon);
  if (!http.begin(client, url)) return false;
  int code = http.GET(); bool ok = false;
  if (code == HTTP_CODE_OK) {
    JsonDocument doc;
    if (!deserializeJson(doc, http.getString())) {
      JsonObject cur = doc["current"];
      if (!cur.isNull()) {
        weather.tempC = cur["temperature_2m"] | weather.tempC;
        weather.weatherCode = cur["weather_code"] | 0;
        weather.isDay = (cur["is_day"] | 1) != 0;
        weather.hasWeather = true; weatherDirty = true; ok = true;
      }
    }
  }
  http.end(); weather.lastFetchMs = millis(); return ok;
}

void sendCorsHeaders() {
  server.sendHeader("Access-Control-Allow-Origin", "*");
  server.sendHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
  server.sendHeader("Access-Control-Allow-Headers", "Content-Type");
}
void handleOptions() { sendCorsHeaders(); server.send(204); }

void handlePing() {
  sendCorsHeaders();
  String json = String("{\"ok\":true,\"device\":\"deskhub-circle\",\"version\":\"1.1.2\",\"res\":\"240x240\",\"ip\":\"") +
    WiFi.localIP().toString() + "\",\"ssid\":\"" + WiFi.SSID() +
    "\",\"rssi\":" + String(WiFi.RSSI()) +
    ",\"uptime\":" + String(millis() / 1000) +
    ",\"reconnects\":" + String(dhWifiReconnectCount) +
    ",\"screen\":\"" + screenNameStr(currentScreen) + "\"}";
  server.send(200, "application/json", json);
}

void handleVolume() {
  sendCorsHeaders();
  if (!server.hasArg("plain")) { server.send(400, "application/json", "{}"); return; }
  JsonDocument doc;
  if (deserializeJson(doc, server.arg("plain"))) { server.send(400, "application/json", "{}"); return; }
  volHud.level = constrain(doc["level"] | 50, 0, 100);
  volHud.muted = doc["muted"] | false;
  volHud.startedMs = millis();
  volHud.active = true;
  needVolDraw = true;
  server.send(200, "application/json", "{\"ok\":true}");
}

void handlePomodoroCmd() {
  sendCorsHeaders();
  String act = server.hasArg("action") ? server.arg("action") : String("toggle");
  act.toLowerCase();
  unsigned long now = millis();
  if (act == "toggle" || act == "start") {
    pomo.running = (act == "start") ? true : !pomo.running;
    pomo.lastTickMs = now;
    viewOverride = VIEW_POMODORO;
  } else if (act == "pause") {
    pomo.running = false;
  } else if (act == "reset") {
    pomo.running = false;
    pomo.remSec = pomo.totalSec;
    viewOverride = VIEW_POMODORO;
  } else if (act == "mode") {
    pomo.running = false;
    pomo.isBreak = !pomo.isBreak;
    pomo.totalSec = pomo.isBreak ? (5 * 60) : (25 * 60);
    pomo.remSec = pomo.totalSec;
    viewOverride = VIEW_POMODORO;
  }
  needPomoRedraw = true;
  server.send(200, "application/json", String("{\"ok\":true,\"running\":") + (pomo.running ? "true" : "false") +
    ",\"remSec\":" + String(pomo.remSec) + "}");
}

void handleViewCommand() {
  sendCorsHeaders();
  String m = server.hasArg("mode") ? server.arg("mode") : String(""); m.toLowerCase();
  unsigned long now = millis();
  if ((m == "next" || m == "toggle_sys") && (now - lastViewChangeMs < 300)) {
    server.send(200, "application/json", "{\"ok\":true,\"debounced\":true}"); return;
  }
  if (m == "auto") viewOverride = VIEW_AUTO;
  else if (m == "sys") viewOverride = VIEW_SYS;
  else if (m == "clock") viewOverride = VIEW_CLOCK;
  else if (m == "pomodoro") viewOverride = VIEW_POMODORO;
  else if (m == "discord") viewOverride = isDiscordActive(now) ? VIEW_DISCORD : VIEW_AUTO;
  else if (m == "game") viewOverride = isGameActive(now) ? VIEW_GAME : VIEW_AUTO;
  else if (m == "toggle_sys") viewOverride = (currentScreen == SCR_SYS || viewOverride == VIEW_SYS) ? VIEW_AUTO : VIEW_SYS;
  else if (m == "next") cycleNextView(now);
  lastViewChangeMs = now;
  server.send(200, "application/json", String("{\"ok\":true,\"screen\":\"") + screenNameStr(computeDesiredScreen(now)) + "\"}");
}

void handleNotify() {
  sendCorsHeaders();
  if (!server.hasArg("plain")) { server.send(400, "application/json", "{}"); return; }
  JsonDocument doc;
  if (deserializeJson(doc, server.arg("plain"))) { server.send(400, "application/json", "{}"); return; }
  notify.app = String(doc["app"] | "windows"); notify.app.toLowerCase();
  notify.appName = String(doc["appName"] | "Notificacao");
  notify.title = String(doc["title"] | ""); notify.body = String(doc["body"] | "");
  notify.durationMs = constrain((unsigned long)(doc["durationMs"] | 5500), 2000UL, 12000UL);
  notify.startedMs = millis(); notify.active = true; needNotifyDraw = true;
  server.send(200, "application/json", "{\"ok\":true}");
}

void handleActivity() {
  sendCorsHeaders();
  if (!server.hasArg("plain")) { server.send(400, "application/json", "{}"); return; }
  JsonDocument doc;
  if (deserializeJson(doc, server.arg("plain"))) { server.send(400, "application/json", "{}"); return; }
  unsigned long now = millis();

  if (doc["discord"].is<JsonObject>()) {
    JsonObject d = doc["discord"];
    if (!(d["active"] | false)) discord.active = false;
    else {
      String ch = String(d["channel"] | "Canal de Voz"), srv = String(d["server"] | "Discord");
      bool cam = d["cam"] | false;
      bool changed = (!discord.active) || ch != discord.channel || srv != discord.server || cam != discord.camActive;
      discord.active = true; discord.channel = ch; discord.server = srv; discord.camActive = cam;
      discord.elapsed = d["elapsed"] | 0; discord.lastUpdateMs = now; discord.lastTickMs = now;
      if (changed && currentScreen == SCR_DISCORD) needDiscordReset = true;
    }
  }
  if (doc["game"].is<JsonObject>()) {
    JsonObject g = doc["game"];
    bool prevAct = game.active; String prevTitle = game.title;
    if (!(g["active"] | false)) game.active = false;
    else {
      String t = String(g["title"] | ""), p = String(g["platform"] | "Steam"), h = String(g["coverHash"] | "");
      int sz = constrain(g["coverSize"] | MAX_COVER_DIM, 48, MAX_COVER_DIM);
      int totH = g["totalHours"] | 0, achU = g["achUnlocked"] | 0, achT = g["achTotal"] | 0;
      bool changed = (!game.active) || t != game.title || p != game.platform ||
                     totH != game.totalHours || achU != game.achUnlocked || achT != game.achTotal;
      game.active = true; game.title = t; game.platform = p;
      game.elapsed = g["elapsed"] | 0; game.coverHash = h; game.coverSize = sz;
      game.totalHours = totH; game.achUnlocked = achU; game.achTotal = achT;
      game.lastUpdateMs = now; game.lastTickMs = now;
      if (changed && currentScreen == SCR_GAME) needGameReset = true;
    }
    if ((prevAct != game.active || prevTitle != game.title) && currentScreen == SCR_DISCORD) needDiscordReset = true;
  }
  bool needCover = (!isMusicPriorityActive(now)) && game.active && game.coverHash.length() > 0 &&
    (!hasCoverData || storedCoverHash != game.coverHash || storedCoverW != game.coverSize);
  server.send(200, "application/json", String("{\"ok\":true,\"needCover\":") + (needCover ? "true" : "false") + "}");
}

void handleSysStats() {
  sendCorsHeaders();
  if (!server.hasArg("plain")) { server.send(400, "application/json", "{}"); return; }
  JsonDocument doc;
  if (deserializeJson(doc, server.arg("plain"))) { server.send(400, "application/json", "{}"); return; }
  sysStats.cpu = constrain(doc["cpu"] | 0, 0, 100);
  sysStats.ram = constrain(doc["ram"] | 0, 0, 100);
  sysStats.gpu = constrain(doc["gpu"] | 0, 0, 100);
  sysStats.gpuTemp = doc["gpuTemp"] | 0;
  sysStats.valid = true; sysStats.lastUpdateMs = millis();
  if (currentScreen == SCR_SYS) needSysRedraw = true;
  server.send(200, "application/json", "{\"ok\":true}");
}

void handleCatCommand() {
  sendCorsHeaders();
  String act = server.hasArg("action") ? server.arg("action") : String("pet"); act.toLowerCase();
  CatAction chosen = CAT_PET;
  if (act == "call" || act == "meow") chosen = CAT_MEOW;
  else if (act == "play" || act == "ball") chosen = CAT_PLAY;
  else if (act == "butterfly") chosen = CAT_BUTTERFLY;
  else if (act == "spin") chosen = CAT_SPIN;
  else if (act == "sleep") chosen = CAT_SLEEP;
  if (currentScreen == SCR_CLOCK) { startCatAction(chosen); updateCatAnimation(); }
  server.send(200, "application/json", "{\"ok\":true}");
}

void handleTrack() {
  sendCorsHeaders();
  if (!server.hasArg("plain")) { server.send(400, "application/json", "{}"); return; }
  JsonDocument doc;
  if (deserializeJson(doc, server.arg("plain"))) { server.send(400, "application/json", "{}"); return; }
  lastHttpActivityMs = millis();

  DisplayMode newMode = parseDisplayMode(doc["displayMode"] | "spin");
  bool modeChanged = (newMode != track.mode);
  if (modeChanged) {
    if (newMode == MODE_SYS) viewOverride = VIEW_SYS;
    else if (track.mode == MODE_SYS && viewOverride == VIEW_SYS) viewOverride = VIEW_AUTO;
    track.mode = newMode;
  }
  if (!(doc["active"] | false)) {
    track.active = false; track.playing = false;
    server.send(200, "application/json", "{\"ok\":true,\"needCover\":false}"); return;
  }

  const char* ta = doc["titleAscii"] | ""; const char* tr = doc["title"] | "Sem titulo";
  const char* aa = doc["artistAscii"] | ""; const char* ar = doc["artist"] | "Music";
  String newTitle = (ta[0] != '\0') ? String(ta) : String(tr);
  String newArtist = (aa[0] != '\0') ? String(aa) : String(ar);
  String newLc = String(doc["lyricLine"] | ""), newLn = String(doc["lyricNext"] | "");
  String newHash = String(doc["coverHash"] | "");
  int newSize = constrain(doc["coverSize"] | MAX_COVER_DIM, 48, MAX_COVER_DIM);
  bool newPlay = doc["playing"] | false;
  bool newSpot = (strcmp(doc["source"] | "ytm", "spotify") == 0);

  bool tChg = newTitle != track.title, aChg = newArtist != track.artist;
  bool lChg = (newLc != track.lyricCurrent || newLn != track.lyricNext);
  bool sChg = newSpot != track.isSpotify, szChg = newSize != track.coverSize;

  if (!newPlay) { if (track.playing || pausedSinceMs == 0) pausedSinceMs = millis(); }
  else pausedSinceMs = 0;

  track.active = true; track.playing = newPlay; track.isSpotify = newSpot;
  track.title = newTitle; track.artist = newArtist;
  track.lyricCurrent = newLc; track.lyricNext = newLn;
  track.position = doc["position"] | 0; track.duration = doc["duration"] | 0;
  track.coverHash = newHash; track.coverSize = newSize; lastTickMs = millis();

  bool needCover = newHash.length() > 0 && (!hasCoverData || storedCoverHash != newHash || storedCoverW != newSize);

  if (currentScreen == SCR_MUSIC) {
    if (tChg || modeChanged) { titleScrollOffset = 0; titlePauseUntilMs = millis() + 1800; }
    if (aChg || modeChanged) { artistScrollOffset = 0; artistPauseUntilMs = millis() + 1800; }
    if (modeChanged || sChg) needModeReset = true;
    else {
      needHeaderRedraw = true; needRingRedraw = true;
      if (tChg) needTitleRedraw = true; if (aChg) needArtistRedraw = true;
      if (lChg) needLyricsRedraw = true; if (szChg) needCoverRedraw = true;
    }
  }
  server.send(200, "application/json", String("{\"ok\":true,\"needCover\":") + (needCover ? "true" : "false") + "}");
}

void handleCoverUpload() {
  HTTPUpload& upload = server.upload();
  if (upload.status == UPLOAD_FILE_START) {
    uploadW = constrain(server.hasArg("w") ? server.arg("w").toInt() : track.coverSize, 16, MAX_COVER_DIM);
    uploadH = constrain(server.hasArg("h") ? server.arg("h").toInt() : uploadW, 16, MAX_COVER_DIM);
    uploadRow = uploadCol = 0; uploadHasHiByte = false; coverUploadActive = true; lastHttpActivityMs = millis();
  } else if (upload.status == UPLOAD_FILE_WRITE && coverUploadActive) {
    for (size_t i = 0; i < upload.currentSize && uploadRow < uploadH; i++) {
      if (!uploadHasHiByte) { uploadHiByte = upload.buf[i]; uploadHasHiByte = true; }
      else {
        coverBuf[uploadRow * uploadW + uploadCol] = ((uint16_t)uploadHiByte << 8) | upload.buf[i];
        uploadHasHiByte = false;
        if (++uploadCol >= uploadW) { uploadCol = 0; uploadRow++; }
      }
    }
  } else if (upload.status == UPLOAD_FILE_END) {
    coverUploadActive = false;
    if (uploadRow >= uploadH) {
      storedCoverW = uploadW; storedCoverH = uploadH; hasCoverData = true;
      storedCoverHash = server.hasArg("hash") ? server.arg("hash") : track.coverHash;
      if (currentScreen == SCR_MUSIC) {
        if (track.mode == MODE_SPIN || track.mode == MODE_ART) { needSpinFrame = true; needRingRedraw = true; }
        else if (track.mode == MODE_FULL) needCoverRedraw = true;
      } else if (currentScreen == SCR_GAME) needCoverRedraw = true;
    }
  } else if (upload.status == UPLOAD_FILE_ABORTED) coverUploadActive = false;
}
void handleCoverComplete() { sendCorsHeaders(); server.send(200, "application/json", "{\"ok\":true}"); }

// ======================== Wi-Fi Comercial (EEPROM + Fallback + Captive Portal), Setup & Loop ========================
const DhWifiFallback WIFI_FALLBACKS[] = {
  { WIFI_SSID_1, WIFI_PASSWORD_1 }, { WIFI_SSID_1, WIFI_PASSWORD_1B }, { WIFI_SSID_2, WIFI_PASSWORD_2 }
};

void bootUiProgressRound(const String& l1, const String& l2, int pct) {
  drawBootStatus(l1, l2, pct);
}

void renderWifiPortalScreenRound(const String& statusMsg = "") {
  tft.fillScreen(COL_BG);
  int dummy = -1;
  drawArcIncremental(113, 118, 360, dummy, COL_CYAN, COL_BAR_BG, true);
  drawRoundCenteredLine("CONFIGURAR WI-FI", 0, 44, COL_CYAN, 1);
  drawRoundCenteredLine("1. Conecte na rede:", 0, 72, COL_MUTED, 1);
  tft.fillRoundRect(34, 88, 172, 26, 8, COL_CARD);
  tft.drawRoundRect(34, 88, 172, 26, 8, COL_CYAN);
  drawRoundCenteredLine(dhWifiApName, 0, 97, COL_TEXT, 1);
  drawRoundCenteredLine("2. Acesse no celular:", 0, 128, COL_MUTED, 1);
  drawRoundCenteredLine("http://192.168.4.1", 0, 146, COL_SPOTIFY, 1);
  String st = statusMsg.length() > 0 ? statusMsg : String("Aguardando...");
  drawRoundCenteredLine(st, 0, 176, (statusMsg.length() > 0) ? COL_ACCENT : COL_TIME, 1);
}

bool connectWiFi() {
  bootFrameDrawn = false;
  drawBootStatus("Buscando Wi-Fi...", "DeskHub Circle v1.1", 15);
  if (dhWifiConnectSavedOrFallback(WIFI_FALLBACKS, 3, bootUiProgressRound, MDNS_HOSTNAME)) {
    return true;
  }
  dhWifiStartPortal("DeskHub-Circle-Setup");
  renderWifiPortalScreenRound();
  return false;
}

void registerAllHttpRoutesRound() {
  server.on("/ping", HTTP_GET, handlePing);
  server.on("/ping", HTTP_OPTIONS, handleOptions);
  server.on("/view", HTTP_POST, handleViewCommand);
  server.on("/view", HTTP_GET, handleViewCommand);
  server.on("/view", HTTP_OPTIONS, handleOptions);
  server.on("/track", HTTP_POST, handleTrack);
  server.on("/track", HTTP_OPTIONS, handleOptions);
  server.on("/cover", HTTP_POST, handleCoverComplete, handleCoverUpload);
  server.on("/cover", HTTP_OPTIONS, handleOptions);
  server.on("/notify", HTTP_POST, handleNotify);
  server.on("/notify", HTTP_OPTIONS, handleOptions);
  server.on("/activity", HTTP_POST, handleActivity);
  server.on("/activity", HTTP_OPTIONS, handleOptions);
  server.on("/sysstats", HTTP_POST, handleSysStats);
  server.on("/sysstats", HTTP_OPTIONS, handleOptions);
  server.on("/cat", HTTP_POST, handleCatCommand);
  server.on("/cat", HTTP_GET, handleCatCommand);
  server.on("/cat", HTTP_OPTIONS, handleOptions);
  server.on("/volume", HTTP_POST, handleVolume);
  server.on("/volume", HTTP_OPTIONS, handleOptions);
  server.on("/pomodoro", HTTP_POST, handlePomodoroCmd);
  server.on("/pomodoro", HTTP_GET, handlePomodoroCmd);
  server.on("/pomodoro", HTTP_OPTIONS, handleOptions);
  dhWifiRegisterRoutes(server);
}

void setup() {
  Serial.begin(115200);
  delay(100);
  randomSeed(micros() ^ ESP.getCycleCount());
  dhWifiInitEeprom();
  initSpinMask();

  tft.begin(27000000);
  tft.setRotation(DISPLAY_ROTATION);
  tft.setTextWrap(false);
  tft.fillScreen(COL_BG);

  registerAllHttpRoutesRound();
  bool wifiOk = connectWiFi();
  server.begin();

  if (wifiOk) {
    drawBootStatus("Online!", WiFi.localIP().toString(), 85);
    syncNtpClock();
    fetchLocationByIp();
    fetchWeatherNow();
    drawBootStatus("Pronto!", WiFi.localIP().toString(), 100);
    delay(800);
    enterClockScreen();
  }
}

void loop() {
  server.handleClient();
  if (dhWifiPortalActive) dhDnsServer.processNextRequest();
  else MDNS.update();

  if (dhWifiPendingConnect && millis() >= dhWifiActionAtMs) {
    dhWifiPendingConnect = false;
    bootFrameDrawn = false;
    bool ok = dhWifiTryConnectSingle(dhWifiPendingSsid.c_str(), dhWifiPendingPass.c_str(), 12000, bootUiProgressRound, 25);
    if (ok) {
      dhWifiStopPortal();
      if (MDNS.begin(MDNS_HOSTNAME)) MDNS.addService("http", "tcp", 80);
      drawBootStatus("Wi-Fi OK!", WiFi.localIP().toString(), 90);
      syncNtpClock();
      fetchLocationByIp();
      fetchWeatherNow();
      drawBootStatus("Novo IP:", WiFi.localIP().toString(), 100);
      delay(2200);
      enterClockScreen();
    } else if (dhWifiPortalActive) {
      renderWifiPortalScreenRound("Falha: confira senha");
    } else {
      dhWifiStartPortal("DeskHub-Circle-Setup");
      renderWifiPortalScreenRound("Falha ao conectar");
    }
    return;
  }

  if (dhWifiPendingPortal && millis() >= dhWifiActionAtMs) {
    dhWifiPendingPortal = false;
    dhWifiStartPortal("DeskHub-Circle-Setup");
    renderWifiPortalScreenRound("Portal ativado!");
    return;
  }

  if (dhWifiPortalActive) {
    if (dhWifiShouldAutoRetryFromPortal(WIFI_FALLBACKS, 3)) {
      bootFrameDrawn = false;
      if (dhWifiConnectSavedOrFallback(WIFI_FALLBACKS, 3, bootUiProgressRound, MDNS_HOSTNAME, 1)) {
        dhWifiStopPortal();
        syncNtpClock();
        fetchWeatherNow();
        enterClockScreen();
      } else {
        renderWifiPortalScreenRound();
      }
    }
    return;
  }

  if (dhWifiNeedsHardReconnect()) {
    if (connectWiFi()) enterClockScreen();
    return;
  }

  unsigned long now = millis();
  if (pomo.running && (now - pomo.lastTickMs >= 1000)) {
    pomo.lastTickMs = now;
    if (pomo.remSec > 0) {
      pomo.remSec--;
      if (currentScreen == SCR_POMODORO) { drawPomoRingRound(false); drawPomoDigitsRound(); }
    } else {
      pomo.running = false;
      notify.app = "pc"; notify.appName = "Pomodoro";
      notify.title = pomo.isBreak ? "Pausa encerrada!" : "Foco concluido!";
      notify.body = pomo.isBreak ? "Voltar ao foco." : "Descanse 5 min!";
      notify.durationMs = 6000; notify.startedMs = now; notify.active = true; needNotifyDraw = true;
    }
  }

  ActiveScreen desired = computeDesiredScreen(now);
  if (desired != currentScreen) {
    currentScreen = desired;
    switch (desired) {
      case SCR_VOLUME:   needVolDraw = false; renderVolumeHudRound(true); return;
      case SCR_NOTIFY:   needNotifyDraw = false; renderNotifyOverlay(); return;
      case SCR_POMODORO: needPomoRedraw = false; renderPomodoroScreenRound(); return;
      case SCR_CLOCK:    enterClockScreen(); return;
      case SCR_SYS:      needSysRedraw = false; renderSysMonitorScreen(true); return;
      case SCR_MUSIC:
        titleScrollOffset = artistScrollOffset = 0;
        titlePauseUntilMs = artistPauseUntilMs = now + 1800;
        needModeReset = true; break;
      case SCR_DISCORD:
        titleScrollOffset = artistScrollOffset = 0;
        titlePauseUntilMs = artistPauseUntilMs = now + 1800;
        needDiscordReset = true; break;
      case SCR_GAME:
        titleScrollOffset = artistScrollOffset = 0;
        titlePauseUntilMs = artistPauseUntilMs = now + 1800;
        needGameReset = true; break;
    }
  }

  if (currentScreen == SCR_VOLUME) {
    if (needVolDraw) { needVolDraw = false; renderVolumeHudRound(false); }
    return;
  }

  if (currentScreen == SCR_POMODORO) {
    if (needPomoRedraw) { needPomoRedraw = false; renderPomodoroScreenRound(); }
    return;
  }

  if (currentScreen == SCR_NOTIFY) {
    if (needNotifyDraw) { needNotifyDraw = false; renderNotifyOverlay(); }
    else updateNotifyCountdownRing();
    return;
  }

  if (currentScreen == SCR_SYS) {
    if (needSysRedraw) { needSysRedraw = false; renderSysMonitorScreen(false); }
    return;
  }

  if (currentScreen == SCR_DISCORD) {
    if (needDiscordReset) { needDiscordReset = false; renderDiscordScreen(); return; }
    updateDiscordVoiceWave(false);
    if (now - discord.lastTickMs >= 1000) { discord.lastTickMs = now; discord.elapsed++; drawDiscordTimerOnly(); }
    return;
  }

  if (currentScreen == SCR_GAME) {
    if (needGameReset) { needGameReset = false; needCoverRedraw = false; renderGameScreen(); return; }
    if (needCoverRedraw) { needCoverRedraw = false; drawScaledCoverCentered(96, 116, COL_STEAM, true); }
    if (now - game.lastTickMs >= 1000) { game.lastTickMs = now; game.elapsed++; drawGameMetricsOnly(false); }
    return;
  }

  if (currentScreen == SCR_CLOCK) {
    drawClockDigits(false);
    if (weatherDirty) drawDateAndWeatherBar();
    updateCatAnimation();
    unsigned long interval = weather.hasWeather ? WEATHER_REFRESH_MS : WEATHER_RETRY_MS;
    if (now - weather.lastFetchMs >= interval) { fetchWeatherNow(); drawDateAndWeatherBar(); }
    return;
  }

  // ---- SCR_MUSIC (Circular) ----
  DisplayMode m = (track.mode == MODE_SYS) ? MODE_SPIN : track.mode;
  if (needModeReset) {
    needModeReset = needHeaderRedraw = needTitleRedraw = needArtistRedraw = false;
    needCoverRedraw = needLyricsRedraw = needSpinFrame = needRingRedraw = false;
    switch (m) {
      case MODE_SPIN:
      case MODE_ART:    renderSpinLayout(); break;
      case MODE_VINYL:  renderVinylLayout(); break;
      case MODE_FULL:   renderFullLayout(); break;
      case MODE_EQ:     renderEqLayout(); break;
      case MODE_LYRICS: renderLyricsLayout(); break;
      default: break;
    }
    return;
  }

  bool tickedSec = false;
  if (track.active && track.playing && (now - lastTickMs >= 1000)) {
    lastTickMs = now;
    if (track.duration > 0 && track.position < track.duration) { track.position++; tickedSec = true; }
  }

  switch (m) {
    case MODE_SPIN:
    case MODE_ART:
      if (needRingRedraw || tickedSec) { needRingRedraw = false; drawMusicOuterRing(false); }
      if (needSpinFrame || (track.playing && hasMusicCoverReady() && (now - lastSpinMs >= 100))) {
        if (track.playing) { spinAngleRad += 0.085f; if (spinAngleRad >= 6.283185f) spinAngleRad -= 6.283185f; }
        lastSpinMs = now; needSpinFrame = false; renderSpinFrame();
      }
      break;
    case MODE_VINYL:
      if (needRingRedraw || tickedSec) { needRingRedraw = false; drawMusicOuterRing(false); }
      if (needSpinFrame || (track.playing && (now - lastSpinMs >= 75))) {
        if (track.playing) { spinAngleRad += 0.09f; if (spinAngleRad >= 6.283185f) spinAngleRad -= 6.283185f; }
        lastSpinMs = now; needSpinFrame = false; renderGraphicVinylFrame();
      }
      break;
    case MODE_FULL:
      if (needHeaderRedraw || tickedSec) { needHeaderRedraw = false; drawFullRoundTime(); }
      if (needCoverRedraw)  { needCoverRedraw = false;  drawScaledCoverCentered(96, 114, COL_FRAME, false); }
      if (needTitleRedraw)  { needTitleRedraw = false;  drawRoundCenteredLine(track.title, titleScrollOffset, 162, COL_TEXT, 1); }
      if (needArtistRedraw) { needArtistRedraw = false; drawRoundCenteredLine(track.artist, artistScrollOffset, 178, COL_MUTED, 1); }
      if (now - lastScrollMs >= 250) {
        lastScrollMs = now;
        if ((int)track.title.length() > 24 && now >= titlePauseUntilMs) {
          titleScrollOffset++; if (titleScrollOffset >= (int)track.title.length() + 7) { titleScrollOffset = 0; titlePauseUntilMs = now + 1800; }
          drawRoundCenteredLine(track.title, titleScrollOffset, 162, COL_TEXT, 1);
        }
        if ((int)track.artist.length() > 24 && now >= artistPauseUntilMs) {
          artistScrollOffset++; if (artistScrollOffset >= (int)track.artist.length() + 7) { artistScrollOffset = 0; artistPauseUntilMs = now + 1800; }
          drawRoundCenteredLine(track.artist, artistScrollOffset, 178, COL_MUTED, 1);
        }
      }
      break;
    case MODE_EQ:
      if (needHeaderRedraw || tickedSec) { needHeaderRedraw = false; drawFullRoundTime(); }
      if (needTitleRedraw)  { needTitleRedraw = false;  drawRoundCenteredLine(track.title, titleScrollOffset, 44, COL_TEXT, 2); }
      if (needArtistRedraw) { needArtistRedraw = false; drawRoundCenteredLine(track.artist, artistScrollOffset, 68, COL_MUTED, 1); }
      updateEqAnimation();
      break;
    case MODE_LYRICS:
      if (needHeaderRedraw || tickedSec) { needHeaderRedraw = false; drawFullRoundTime(); }
      if (needLyricsRedraw) { needLyricsRedraw = false; drawLyricsBodyOnly(); }
      break;
    default: break;
  }
}
