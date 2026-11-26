#include <Arduino.h>
#include "RFIDR200.h"

// Beetle ESP32-C6: tjek pinout på dit board
constexpr int RX_PIN = 17;   // Beetle RX <- R200 TX
constexpr int TX_PIN = 16;   // Beetle TX -> R200 RX

RFIDR200 reader(Serial1, 115200);

uint8_t buf[128];
uint8_t epc[12];
bool haveEpc = false;

void printHex(const uint8_t *d, size_t n) {
  for (size_t i = 0; i < n; i++) Serial.printf("%02X ", d[i]);
  Serial.println();
}

void drain() {
  delay(20);
  while (Serial1.available()) Serial1.read();
}

// Venter på ét svar fra modulet og printer det som hex
bool waitReply(uint32_t timeoutMs = 1500) {
  memset(buf, 0, sizeof(buf));
  if (!reader.getResponse(buf, sizeof(buf), timeoutMs)) {
    Serial.println("  (timeout - intet svar)");
    return false;
  }
  size_t n = 7 + ((buf[3] << 8) | buf[4]);
  Serial.print("  svar: ");
  printHex(buf, n);
  if (buf[2] == 0xFF) {
    Serial.print("  FEJLKODE: 0x");
    Serial.println(buf[5], HEX);
  }
  return true;
}

// Succes = svarramme (type 0x01), ikke 0xFF, og sidste parameter-byte = 0x00
bool replyOk() {
  if (buf[1] != 0x01 || buf[2] == 0xFF) return false;
  uint16_t pl = (buf[3] << 8) | buf[4];
  return pl > 0 && buf[5 + pl - 1] == 0x00;
}

bool readEpc() {
  drain();
  reader.initiateSinglePolling();
  if (!waitReply()) return false;
  if (buf[1] != 0x02 || buf[2] != 0x22) return false;   // 0x02 = tag fundet
  uint8_t rssi;
  reader.parseTagResponse(buf, rssi, epc);
  haveEpc = true;
  // RSSI er en signed byte i dBm (punkt 3 og 24 i user protocol: 0xBA = -70 dBm)
  Serial.printf("  RSSI: %d dBm\n", (int8_t)rssi);
  Serial.print("  EPC:  ");
  printHex(epc, 12);
  drain();
  return true;
}

// Vælg det aktuelle tag, så read/write/kill kun rammer det
bool selectTag() {
  if (!haveEpc) {
    Serial.println("Kør 'e' først, så EPC er kendt");
    return false;
  }
  drain();
  reader.setSelectMode(0x02);
  if (!waitReply()) return false;
  reader.selectEpc(epc);
  if (!waitReply()) return false;
  return replyOk();
}

void writeWords(uint8_t bank, uint16_t addr, const uint8_t *data, uint16_t words) {
  if (!selectTag()) return;
  drain();
  reader.writeTagData(0x00000000, bank, addr, words, (uint8_t *)data);
  waitReply(2000);
  Serial.println(replyOk() ? "  WRITE OK" : "  WRITE FEJLET");
}


// Tabeller fra punkt 21/22 i user protocol (Mixer- og IF AMP-gain i dB)
const uint8_t MIXER_DB[] = {0, 3, 6, 9, 12, 15, 16};          // kode 0x00-0x06
const uint8_t IF_DB[]    = {12, 18, 21, 24, 27, 30, 36, 40};  // kode 0x00-0x07

uint8_t currentRegion = 0;

// Regionskoder: punkt 12/13 i user protocol
const char *regionName(uint8_t r) {
  switch (r) {
    case 0x01: return "Kina 900 MHz";
    case 0x02: return "US";
    case 0x03: return "EU";
    case 0x04: return "Kina 800 MHz";
    case 0x06: return "Korea";
    default:   return "ukendt";
  }
}

// Kanalindeks -> frekvens i kHz: formler i punkt 15.2 i user protocol
long channelToKHz(uint8_t region, uint8_t idx) {
  switch (region) {
    case 0x01: return 920125L + idx * 250L;   // Kina 900: 920.125 + n*0.25
    case 0x04: return 840125L + idx * 250L;   // Kina 800: 840.125 + n*0.25
    case 0x02: return 902250L + idx * 500L;   // US: 902.25 + n*0.5
    case 0x03: return 865100L + idx * 200L;   // EU: 865.1 + n*0.2
    case 0x06: return 917100L + idx * 200L;   // Korea: 917.1 + n*0.2
    default:   return -1;
  }
}

// getWorkArea: punkt 13 i user protocol
bool readRegion() {
  drain();
  memset(buf, 0, sizeof(buf));
  reader.getWorkArea(buf, sizeof(buf));
  if (buf[0] != 0xAA || buf[2] != 0x08) {
    Serial.println("  (intet gyldigt svar på get work area)");
    return false;
  }
  currentRegion = buf[5];
  Serial.printf("  Region: 0x%02X (%s)\n", currentRegion, regionName(currentRegion));
  return true;
}

// getWorkingChannel: punkt 15 i user protocol
void readChannel() {
  if (!readRegion()) return;
  drain();
  memset(buf, 0, sizeof(buf));
  reader.getWorkingChannel(buf, sizeof(buf));
  if (buf[0] != 0xAA || buf[2] != 0xAA) {
    Serial.println("  (intet gyldigt svar på get working channel)");
    return;
  }
  uint8_t idx = buf[5];
  long khz = channelToKHz(currentRegion, idx);
  Serial.printf("  Kanal: %u  ->  %ld.%03ld MHz\n", idx, khz / 1000, khz % 1000);
  if (khz > 0) {
    double lambda = 299792458.0 / (khz * 1000.0);
    Serial.printf("  Bølgelængde: %.4f m\n", lambda);
  }
}

// getDemodulator: punkt 21 i user protocol
void readDemod() {
  drain();
  memset(buf, 0, sizeof(buf));
  reader.getDemodulator(buf, sizeof(buf));
  if (buf[0] != 0xAA || buf[2] != 0xF1) {
    Serial.println("  (intet gyldigt svar på get demodulator)");
    return;
  }
  uint8_t m = buf[5], i = buf[6];
  uint16_t t = (buf[7] << 8) | buf[8];
  Serial.printf("  Mixer_G: 0x%02X (%d dB)\n", m, m < sizeof(MIXER_DB) ? MIXER_DB[m] : -1);
  Serial.printf("  IF_G:    0x%02X (%d dB)\n", i, i < sizeof(IF_DB) ? IF_DB[i] : -1);
  Serial.printf("  Thrd:    0x%04X (%u)\n", t, t);
}


// ---------- scan <n>: gentagne single polls med statistik ----------
// Bruger singlePolling: punkt 3 i user protocol (0x22).
// Frekvens: punkt 13 + 15, effekt: punkt 18.
constexpr int MAX_SCAN = 500;   // maks antal polls pr. scan
constexpr int MAX_TAGS = 8;     // maks antal forskellige EPC'er pr. scan

struct TagStats {
  uint8_t epc[12];
  int8_t rssi[MAX_SCAN];
  int count;
};
TagStats tags[MAX_TAGS];
int tagCount = 0;

int findOrAddTag(const uint8_t *e) {
  for (int i = 0; i < tagCount; i++)
    if (memcmp(tags[i].epc, e, 12) == 0) return i;
  if (tagCount >= MAX_TAGS) return -1;
  memcpy(tags[tagCount].epc, e, 12);
  tags[tagCount].count = 0;
  return tagCount++;
}

// Frekvens i kHz eller -1 (punkt 13 + 15 i user protocol)
long queryFreqKHz() {
  drain();
  memset(buf, 0, sizeof(buf));
  reader.getWorkArea(buf, sizeof(buf));
  if (buf[2] != 0x08) return -1;
  uint8_t region = buf[5];
  drain();
  memset(buf, 0, sizeof(buf));
  reader.getWorkingChannel(buf, sizeof(buf));
  if (buf[2] != 0xAA) return -1;
  return channelToKHz(region, buf[5]);
}

// Effekt i 1/100 dBm eller -1 (punkt 18 i user protocol)
long queryPowerCenti() {
  drain();
  reader.getTransmitPower();
  memset(buf, 0, sizeof(buf));
  if (!reader.getResponse(buf, sizeof(buf), 1000) || buf[2] != 0xB7) return -1;
  return (buf[5] << 8) | buf[6];
}

void sortInt8(int8_t *a, int n) {
  for (int i = 1; i < n; i++) {
    int8_t k = a[i]; int j = i - 1;
    while (j >= 0 && a[j] > k) { a[j + 1] = a[j]; j--; }
    a[j + 1] = k;
  }
}

void runScan(int n) {
  long khz = queryFreqKHz();
  long pow = queryPowerCenti();
  tagCount = 0;

  Serial.printf("Scanner %d polls...\n", n);
  for (int p = 0; p < n; p++) {
    drain();
    reader.initiateSinglePolling();
    // Et poll kan give ét svar pr. tag i feltet, derefter stilhed
    uint32_t start = millis();
    while (millis() - start < 150) {
      memset(buf, 0, sizeof(buf));
      if (!reader.getResponse(buf, sizeof(buf), 60)) break;
      if (buf[1] == 0x02 && buf[2] == 0x22) {      // notifikation: tag fundet
        uint8_t r, e[12];
        reader.parseTagResponse(buf, r, e);
        int t = findOrAddTag(e);
        if (t >= 0 && tags[t].count < MAX_SCAN) tags[t].rssi[tags[t].count++] = (int8_t)r;
      }
      // fejlramme 0x15 (intet tag) ignoreres; tæller som en mistet læsning
    }
    if ((p + 1) % 50 == 0) Serial.printf("  %d/%d\n", p + 1, n);
  }

  Serial.println();
  Serial.printf("Frekvens: %ld.%03ld MHz   Effekt: %ld.%02ld dBm   Polls: %d\n",
                khz / 1000, khz % 1000, pow / 100, pow % 100, n);

  if (tagCount == 0) {
    Serial.println("Ingen tags fundet (læserate 0 %)");
    Serial.printf("CSV;%ld.%03ld;%ld.%02ld;-;0;%d;0.0;-;-;-;-\n",
                  khz / 1000, khz % 1000, pow / 100, pow % 100, n);
    return;
  }

  for (int t = 0; t < tagCount; t++) {
    TagStats &g = tags[t];
    int8_t v[MAX_SCAN];
    memcpy(v, g.rssi, g.count);
    sortInt8(v, g.count);
    long sum = 0;
    for (int i = 0; i < g.count; i++) sum += v[i];
    float mean = (float)sum / g.count;
    float median = (g.count % 2) ? v[g.count / 2]
                                 : (v[g.count / 2 - 1] + v[g.count / 2]) / 2.0f;
    float rate = 100.0f * g.count / n;

    Serial.print("EPC: ");
    printHex(g.epc, 12);
    Serial.printf("  Læsninger: %d/%d (%.1f %%)\n", g.count, n, rate);
    Serial.printf("  RSSI min: %d  maks: %d  median: %.1f  gennemsnit: %.2f dBm\n",
                  v[0], v[g.count - 1], median, mean);

    // CSV;frekvens_MHz;effekt_dBm;EPC;hits;polls;læserate_%;min;maks;median;gennemsnit
    Serial.printf("CSV;%ld.%03ld;%ld.%02ld;", khz / 1000, khz % 1000, pow / 100, pow % 100);
    for (int i = 0; i < 12; i++) Serial.printf("%02X", g.epc[i]);
    Serial.printf(";%d;%d;%.1f;%d;%d;%.1f;%.2f\n",
                  g.count, n, rate, v[0], v[g.count - 1], median, mean);
  }
}

void printHelp() {
  Serial.println("Kommandoer:");
  Serial.println("  e               læs EPC (single poll)");
  Serial.println("  scan <n>        poll n gange: læserate + RSSI min/maks/median/gennemsnit");
  Serial.println("  r | w           læs / skriv User-bank");
  Serial.println("  p <8 hex>       skriv kill-password");
  Serial.println("  kill <8 hex>    dræb tag (PERMANENT)");
  Serial.println("  pow | pow <n>   vis / sæt sendeeffekt (n i 1/100 dBm)");
  Serial.println("  region          vis region");
  Serial.println("  ch | ch <n>     vis / sæt kanal (slår hop fra)");
  Serial.println("  hop on          slå frekvenshop til igen");
  Serial.println("  demod           vis demodulator (mixer, IF, threshold)");
  Serial.println("  demod <m> <i> <t>  sæt demodulator, fx demod 3 6 0x1B0");
}

void handleLine(String s) {
  s.trim();
  if (s == "e") {
    readEpc();
  } else if (s == "r") {                       // læs 2 ord (4 bytes) fra User-banken
    if (!selectTag()) return;
    drain();
    memset(buf, 0, sizeof(buf));
    reader.readTagData(0, 0x03, 0, 2, buf);
    size_t n = 7 + ((buf[3] << 8) | buf[4]);
    Serial.print("  svar: ");
    printHex(buf, n);
    if (buf[2] == 0x39) {
      Serial.print("  data: ");
      printHex(&buf[20], 4);
    } else {
      Serial.print("  FEJLKODE: 0x");
      Serial.println(buf[5], HEX);
    }
  } else if (s == "w") {                       // skriv 12 34 56 78 til User-banken
    const uint8_t data[4] = {0x12, 0x34, 0x56, 0x78};
    writeWords(0x03, 0, data, 2);
  } else if (s.startsWith("p ")) {             // p 12345678 = skriv kill-password (Reserved, ord 0-1)
    uint32_t pw = strtoul(s.substring(2).c_str(), nullptr, 16);
    uint8_t d[4] = {(uint8_t)(pw >> 24), (uint8_t)(pw >> 16), (uint8_t)(pw >> 8), (uint8_t)pw};
    writeWords(0x00, 0, d, 2);
  } else if (s.startsWith("kill ")) {          // kill 12345678 - PERMANENT!
    uint32_t pw = strtoul(s.substring(5).c_str(), nullptr, 16);
    if (pw == 0) {
      Serial.println("Kill-password må ikke være 0 (tagget ignorerer kill)");
      return;
    }
    if (!selectTag()) return;
    drain();
    reader.killTag(pw);
    waitReply(3000);
    Serial.println(replyOk() ? "  KILL OK - tagget er dødt" : "  KILL FEJLET");
  } else if (s == "pow") {                    // vis aktuel sendeeffekt
    drain();
    reader.getTransmitPower();
    if (waitReply() && buf[2] == 0xB7) {
      uint16_t v = (buf[5] << 8) | buf[6];
      Serial.printf("  Sendeeffekt: %u.%02u dBm\n", v / 100, v % 100);
    }
  } else if (s.startsWith("pow ")) {          // pow 2000 = 20 dBm (enhed: 1/100 dBm)
    long v = s.substring(4).toInt();
    if (v < 0 || v > 3000) {
      Serial.println("Brug fx pow 1500 (= 15 dBm). Tilladt her: 0-3000");
      return;
    }
    drain();
    reader.setTransmitPower((uint16_t)v);
    waitReply();
    Serial.println(replyOk() ? "  Effekt sat - tjek med 'pow'" : "  Effekt IKKE sat");
  } else if (s.startsWith("scan")) {          // scan <n>: punkt 3 (+13, 15, 18) i user protocol
    long n = s.length() > 4 ? s.substring(4).toInt() : 100;
    if (n < 1 || n > MAX_SCAN) {
      Serial.printf("Brug: scan <1-%d>, fx scan 100\n", MAX_SCAN);
      return;
    }
    runScan((int)n);
  } else if (s == "region") {                 // getWorkArea: punkt 13 i user protocol
    readRegion();
  } else if (s == "ch") {                     // getWorkingChannel: punkt 15 i user protocol
    readChannel();
  } else if (s.startsWith("ch ")) {          // setWorkingChannel: punkt 14 + hopping fra: punkt 16
    long n = s.substring(3).toInt();
    if (n < 0 || n > 255) {
      Serial.println("Brug fx ch 6 (EU: 865.1 + n*0.2 MHz)");
      return;
    }
    drain();
    reader.setAutomaticFrequencyHopping(false); // punkt 16: fast kanal kræver hopping fra
    waitReply();
    reader.setWorkingChannel((uint8_t)n);       // punkt 14
    waitReply();
    Serial.println(replyOk() ? "  Kanal sat - tjek med 'ch'" : "  Kanal IKKE sat");
  } else if (s == "hop on") {                 // setAutomaticFrequencyHopping: punkt 16
    drain();
    reader.setAutomaticFrequencyHopping(true);
    waitReply();
    Serial.println(replyOk() ? "  Frekvenshop slået til" : "  FEJL");
  } else if (s == "demod") {                  // getDemodulator: punkt 21 i user protocol
    readDemod();
  } else if (s.startsWith("demod ")) {       // setDemodulator: punkt 22 i user protocol
    // demod <mixer 0-6> <if 0-7> <thrd>, fx: demod 3 6 0x1B0
    char *end;
    const char *p = s.c_str() + 6;
    unsigned long m = strtoul(p, &end, 0);   p = end;
    unsigned long i = strtoul(p, &end, 0);   p = end;
    unsigned long t = strtoul(p, &end, 0);
    if (end == p || m > 6 || i > 7 || t > 0xFFFF) {
      Serial.println("Brug: demod <mixer 0-6> <if 0-7> <thrd>, fx demod 3 6 0x1B0");
      return;
    }
    drain();
    reader.setDemodulator((uint8_t)m, (uint8_t)i, (uint16_t)t);
    waitReply();
    Serial.println(replyOk() ? "  Demodulator sat - tjek med 'demod'" : "  Demodulator IKKE sat");
  } else {
    printHelp();
  }
}

void setup() {
  Serial.begin(115200);
  delay(1500);
  reader.begin(RX_PIN, TX_PIN);
  delay(200);
  reader.setWorkArea(0x03);        // setWorkArea: punkt 12 i user protocol. 0x03 = EU
  waitReply();
  reader.setTransmitPower(1500);   // setTransmitPower: punkt 19 i user protocol. 15 dBm. Write kræver mere effekt end read.
  waitReply();
  Serial.println("Klar.");
  printHelp();
}

void loop() {
  if (Serial.available()) handleLine(Serial.readStringUntil('\n'));
}
