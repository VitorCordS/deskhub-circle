# DeskHub v3.0C — Circular Edition (Visor Redondo 1.28" IPS 240×240 GC9A01)

Versão totalmente desenhada sob medida para o **Display Redondo 1.28" 240×240 IPS (`IC: GC9A01`)** rodando no **mesmo ESP8266 NodeMCU V3**!

---

## Pinagem — NodeMCU V3 + Display Redondo 1.28" GC9A01 (7 fios — Plug & Play!)

Usa exatamente os mesmos pinos SPI da tela 1.8" (só sem pino `LED` separado, pois o backlight já vem alimentado pelo `VCC`):

| Pino no Display Redondo `GC9A01` | Pino no NodeMCU V3 (ESP8266) | Função |
| :--- | :--- | :--- |
| `VCC` | **`3V3`** | Alimentação 3.3V |
| `GND` | **`GND`** | Terra |
| `SCL` | **`D5`** (GPIO14) | SPI Clock |
| `SDA` | **`D7`** (GPIO13) | SPI MOSI |
| `DC` | **`D2`** (GPIO4) | Data/Command |
| `CS` | **`D8`** (GPIO15) | Chip Select |
| `RST` | **`D1`** (GPIO5) | Reset |

> **Dica de rotação:** ajuste `#define DISPLAY_ROTATION` (`0`, `1`, `2` ou `3`) no topo do `deskhub_v3c.ino` dependendo de qual lado os 7 pinos ficarem no seu suporte de mesa!

---

## Interface 100% Circular (Zero Cantos Cortados!)

* **Boot Circular:** anel de progresso preenchendo toda a borda redonda (`DESKHUB ROUND v3.0C`).
* **Prioridade 1 — Música (Padrão: Disco Girando Tela Cheia!):**
  * `spin` *(padrão!)*: **Capa circular `Ø216 px`** preenchendo quase o vidro inteiro + **anel circular de progresso** colado na borda (parece um toca-discos / smartwatch real!).
  * `vinyl`: **LP gráfico `Ø193 px`** girando + anel externo.
  * `full`: Card circular com logo no topo, capa `114×114` centralizada, título/artista na corda segura do círculo e anel externo.
  * `eq`: Equalizador de 16 bandas dentro da abertura circular.
  * `lyrics`: Letras sincronizadas centralizadas dentro do círculo.
* **Prioridade 2 — Discord:** Anel roxo na borda + emblema Clyde + ondas de voz animadas + canal, servidor e cronômetro verde.
* **Prioridade 3 — Jogo (Steam + 30+ Jogos PC):** **Arco azul de uso da GPU na borda externa** + capa `116×116` + tempo jogando + **Temp GPU °C**.
* **Monitor de PC (Estilo Painel Automotivo / Smartwatch — Zero Flicker!):**
  * **3 arcos concêntricos** contornando o visor: Externo = **CPU %** (ciano), Meio = **GPU %** (verde), Interno = **RAM %** (roxo), com a **Temperatura da GPU gigante no centro**!
* **Standby Smartwatch:** Mostrador com **60 marcações de relógio** + **arco vermelho de segundos** correndo pela borda + `HH:MM` gigante + dia EN + clima + **gato pixel-art** limitado à corda segura interna (`x = 46..194`) para nunca ser cortado pela curva do vidro!
* **Notificações Pop-up (~5s):** Anel regressivo em volta de toda a borda na cor do app (Discord, Steam, WhatsApp, Windows).
